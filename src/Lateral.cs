using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace HKTDesk
{
    /// Panel propio a la izquierda de cada carpeta: accesos, atajos y widgets. Es una ventana nuestra pegada encima del hueco que deja la lista.
    partial class Lateral : Window
    {
        [StructLayout(LayoutKind.Sequential)] struct Rect4 { public int L, T, R, B; }
        [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32")] static extern bool IsWindow(IntPtr h);
        [DllImport("user32")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32")] static extern bool IsZoomed(IntPtr h);
        [DllImport("user32")] static extern bool GetClientRect(IntPtr h, out Rect4 r);
        [DllImport("user32")] static extern bool GetWindowRect(IntPtr h, out Rect4 r);
        [DllImport("user32")] static extern uint GetDpiForWindow(IntPtr h);
        [DllImport("user32")] static extern IntPtr GetWindow(IntPtr h, uint c);
        [DllImport("user32")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32")] static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32")] static extern bool SetWindowPos(IntPtr h, IntPtr tras, int x, int y, int w, int alto, uint f);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string t);
        [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int n);
        [DllImport("shell32")] static extern int SHGetKnownFolderPath(ref Guid id, uint f, IntPtr t, out IntPtr ruta);

        const double Medida = 212;
        public const string EsteEquipo = "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}";
        static readonly FontFamily Glifos = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        static readonly CultureInfo Cl = new CultureInfo("es-CL");
        static readonly Dictionary<IntPtr, Lateral> abiertos = new Dictionary<IntPtr, Lateral>();
        static DispatcherTimer reloj;

        readonly IntPtr carpeta;
        IntPtr mia;
        string puesto = "", actual = "";
        bool claro;
        readonly Dictionary<string, Border> filas = new Dictionary<string, Border>(StringComparer.OrdinalIgnoreCase);
        TextBlock hora, fecha, baja, sube;
        readonly TextBlock[] usos = new TextBlock[2];
        readonly Border[] barras = new Border[2];
        StackPanel discos;
        string discosPuestos = "";

        public static string Descargas()
        {
            var id = new Guid("374DE290-123F-4565-9164-39C4925E467B");
            IntPtr p;
            if (SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out p) != 0) return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            try { return Marshal.PtrToStringUni(p); } finally { Marshal.FreeCoTaskMem(p); }
        }

        /// Ancho que ocupa, en píxeles. En una ventana angosta no se muestra para no aplastar los archivos.
        public static int Ancho(IntPtr h)
        {
            Rect4 r;
            if (!Datos.A.ExploradorLateral || !GetClientRect(h, out r)) return 0;
            double e = GetDpiForWindow(h) / 96.0;
            return r.R < 620 * e ? 0 : (int)(Medida * e);
        }

        Lateral(IntPtr h)
        {
            carpeta = h;
            Title = "HKT Desk · Panel";
            WindowStyle = WindowStyle.None; AllowsTransparency = true; ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false; ShowActivated = false; Focusable = false; Background = Brushes.Transparent;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            UseLayoutRounding = true;
            Left = Top = -9000; Width = Medida; Height = 10;
            Armar();
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            mia = new WindowInteropHelper(this).Handle;
            SetWindowLong(mia, -20, GetWindowLong(mia, -20) | 0x80 | 0x08000000); // sin Alt+Tab y sin quitarle el foco a la carpeta
        }

        // ---------- aspecto ----------
        Brush Tinta(byte o) { return new SolidColorBrush(claro ? Color.FromArgb(o, 0, 0, 0) : Color.FromArgb(o, 255, 255, 255)); }
        TextBlock Texto(string s, double tam, byte o) { return new TextBlock { Text = s, FontSize = tam, Foreground = Tinta(o), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }; }
        TextBlock Glifo(string s, double tam) { return new TextBlock { Text = s, FontFamily = Glifos, FontSize = tam, Foreground = Tinta(0xE6), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center }; }

        Border Tocable(UIElement dentro, string nombre, Action f)
        {
            var b = new Border { Child = dentro, CornerRadius = new CornerRadius(8), Background = Brushes.Transparent, Cursor = Cursors.Hand };
            AutomationProperties.SetName(b, nombre);
            b.MouseEnter += delegate { if (!(b.Tag is bool)) b.Background = Tinta(0x16); };
            b.MouseLeave += delegate { b.Opacity = 1; if (!(b.Tag is bool)) b.Background = Brushes.Transparent; };
            b.MouseLeftButtonDown += delegate { b.Opacity = 0.6; };
            b.MouseLeftButtonUp += delegate
            {
                b.Opacity = 1;
                try { f(); }
                catch (Exception) { System.Media.SystemSounds.Beep.Play(); } // permiso rechazado o programa que falta: no vale una caída
            };
            return b;
        }

        Border Tarjeta(UIElement dentro)
        {
            return new Border { Child = dentro, CornerRadius = new CornerRadius(12), Background = Tinta(claro ? (byte)0x0C : (byte)0x14), Padding = new Thickness(12, 9, 12, 10), Margin = new Thickness(0, 8, 0, 0) };
        }

        void Fila(Panel p, string glifo, string nombre, string ruta)
        {
            var d = new DockPanel { Margin = new Thickness(9, 7, 8, 7) };
            var g = Glifo(glifo, 15); g.Width = 20; g.Margin = new Thickness(0, 0, 10, 0);
            d.Children.Add(g); d.Children.Add(Texto(nombre, 13, 0xF2));
            var b = Tocable(d, nombre, () => Abrir(ruta));
            b.Margin = new Thickness(0, 0, 0, 1);
            if (!ruta.StartsWith("::")) b.ToolTip = ruta;
            filas[ruta] = b;
            p.Children.Add(b);
        }

        void Armar()
        {
            var a = Datos.A;
            claro = !Explorador.Oscuro;
            Color fondo = claro ? Color.FromRgb(0xF3, 0xF3, 0xF3) : Color.FromRgb(0x19, 0x19, 0x19);
            if (Explorador.ConCristal) fondo = Color.FromArgb(1, 0, 0, 0); // casi nada: deja ver el vidrio y recibe los clics
            else if (a.ExploradorFondo == 3 && !claro) fondo = Widget.Rgb(Explorador.Legible(a.ExploradorColor));

            var arriba = new StackPanel();
            Fila(arriba, "\uE7F4", "Escritorio", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            Fila(arriba, "\uE8A5", "Documentos", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            Fila(arriba, "\uE896", "Descargas", Descargas());
            Fila(arriba, "\uE977", "Este equipo", EsteEquipo);
            var di = new DockPanel { Margin = new Thickness(9, 7, 8, 7) };
            var gi = Glifo("\uE90F", 15); gi.Width = 20; gi.Margin = new Thickness(0, 0, 10, 0);
            di.Children.Add(gi); di.Children.Add(Texto("Modo informático", 13, 0xF2));
            filaInformatico = Tocable(di, "Modo informático", () => Informatico(!informatico));
            filaInformatico.Margin = new Thickness(0, 0, 0, 1);
            arriba.Children.Add(filaInformatico);
            foreach (var r in a.LateralCarpetas) Fila(arriba, "\uE8B7", System.IO.Path.GetFileName(r.TrimEnd('\\')) == "" ? r : System.IO.Path.GetFileName(r.TrimEnd('\\')), r);

            var abajo = new StackPanel();
            if (a.LateralAtajos)
            {
                var g = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new Thickness(0, 8, 0, 0) };
                Atajo(g, "\uE8F4", "Carpeta nueva", NuevaCarpeta);
                Atajo(g, "\uE756", "Abrir la terminal aquí", Terminal);
                if (Code() != null) Atajo(g, "\uE943", "Abrir en VS Code", AbrirCode);
                Atajo(g, "\uE8C8", "Copiar la ruta de esta carpeta", Copiar);
                Atajo(g, "\uE9D9", "Administrador de tareas", () => Lanzar("taskmgr.exe", null));
                abajo.Children.Add(g);
            }
            if (a.LateralHora)
            {
                var s = new StackPanel();
                hora = Texto("", 30, 0xFF); hora.FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"); hora.FontWeight = FontWeights.SemiBold;
                fecha = Texto("", 12, 0xB4);
                s.Children.Add(hora); s.Children.Add(fecha);
                abajo.Children.Add(Tarjeta(s));
            }
            if (a.LateralRed)
            {
                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition());
                g.Children.Add(Dato("\uE74B", "Bajada", out baja));
                var dos = Dato("\uE74A", "Subida", out sube); Grid.SetColumn(dos, 1); g.Children.Add(dos);
                abajo.Children.Add(Tarjeta(g));
            }
            if (a.LateralEquipo)
            {
                var s = new StackPanel();
                string[] n = { "Procesador", "Memoria" };
                for (int i = 0; i < 2; i++)
                {
                    var d = new DockPanel { Margin = new Thickness(0, i == 0 ? 0 : 7, 0, 4) };
                    usos[i] = Texto("", 12, 0xF2); DockPanel.SetDock(usos[i], Dock.Right);
                    d.Children.Add(usos[i]); d.Children.Add(Texto(n[i], 12, 0xB4));
                    s.Children.Add(d);
                    var riel = new Grid { Height = 4 };
                    riel.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = Tinta(0x22) });
                    barras[i] = new Border { CornerRadius = new CornerRadius(2), Width = 0, HorizontalAlignment = HorizontalAlignment.Left };
                    riel.Children.Add(barras[i]);
                    s.Children.Add(riel);
                }
                abajo.Children.Add(Tarjeta(s));
            }

            if (a.LateralDiscos) { discos = new StackPanel(); discosPuestos = ""; abajo.Children.Add(Tarjeta(discos)); }

            // Si la ventana es baja, se van escondiendo los widgets de más abajo; las carpetas quedan siempre.
            var todo = new Grid { Margin = new Thickness(10, 8, 8, 12) };
            todo.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); todo.RowDefinitions.Add(new RowDefinition());
            todo.Children.Add(arriba);
            var caja = new Entran(abajo); Grid.SetRow(caja, 1); todo.Children.Add(caja);
            // El modo informático tapa la lista de archivos: va opaco para que no se transparente lo de abajo.
            var solido = claro ? Color.FromRgb(0xF9, 0xF9, 0xF9) : Widget.Rgb(Explorador.ConCristal ? Explorador.Legible(a.ExploradorTinte) : a.ExploradorFondo == 3 ? Explorador.Legible(a.ExploradorColor) : "191919");
            pagina = new Border { Background = new SolidColorBrush(solido), CornerRadius = new CornerRadius(10, 0, 7, 0), Visibility = Visibility.Collapsed };
            var partes = new Grid();
            partes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Medida) });
            partes.ColumnDefinitions.Add(new ColumnDefinition());
            var lado = new Border { Background = new SolidColorBrush(fondo), CornerRadius = new CornerRadius(0, 0, 0, 7), Child = todo };
            Grid.SetColumn(pagina, 1);
            partes.Children.Add(lado); partes.Children.Add(pagina);
            Content = partes;
            Escribir();
        }

        /// Muestra solo los que caben enteros.
        class Entran : Decorator
        {
            readonly StackPanel p;
            public Entran(StackPanel x) { p = x; Child = x; ClipToBounds = true; }
            protected override Size MeasureOverride(Size s)
            {
                p.Measure(new Size(s.Width, double.PositiveInfinity));
                return new Size(s.Width, double.IsInfinity(s.Height) ? p.DesiredSize.Height : s.Height);
            }
            protected override Size ArrangeOverride(Size s)
            {
                double y = 0;
                bool cabe = true;
                foreach (UIElement x in p.Children)
                {
                    y += x.DesiredSize.Height;
                    cabe &= y <= s.Height;
                    x.Opacity = cabe ? 1 : 0; x.IsHitTestVisible = cabe;
                }
                p.Arrange(new Rect(0, Math.Max(0, s.Height - p.DesiredSize.Height), s.Width, p.DesiredSize.Height));
                return s;
            }
        }

        StackPanel Dato(string glifo, string nombre, out TextBlock valor)
        {
            var s = new StackPanel();
            var c = new StackPanel { Orientation = Orientation.Horizontal };
            var g = Glifo(glifo, 10); g.Margin = new Thickness(0, 1, 5, 0);
            c.Children.Add(g); c.Children.Add(Texto(nombre, 12, 0xB4));
            valor = Texto("", 14, 0xFF); valor.FontWeight = FontWeights.SemiBold;
            s.Children.Add(c); s.Children.Add(valor);
            return s;
        }

        void Atajo(Panel p, string glifo, string nombre, Action f)
        {
            var g = Glifo(glifo, 16);
            var b = Tocable(new Border { Child = g, Height = 38, CornerRadius = new CornerRadius(8), Background = Tinta(claro ? (byte)0x0C : (byte)0x14) }, nombre, () =>
            {
                f();
                if (f != Copiar) return;
                g.Text = "\uE73E"; // visto bueno
                var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.2) };
                t.Tick += delegate { t.Stop(); g.Text = glifo; };
                t.Start();
            });
            b.ToolTip = nombre; b.Margin = new Thickness(0, 0, 4, 0);
            p.Children.Add(b);
        }

        // ---------- acciones ----------
        void Abrir(string ruta)
        {
            if (!ruta.StartsWith("::") && !Directory.Exists(ruta)) { System.Media.SystemSounds.Beep.Play(); return; }
            Informatico(false);
            Explorador.EnPestana(carpeta, w => w.Navigate2(ruta.StartsWith("::") ? "shell:" + ruta : ruta));
        }

        static void Lanzar(string programa, string donde)
        {
            var i = new ProcessStartInfo(programa) { UseShellExecute = true };
            if (donde != null) { i.WorkingDirectory = donde; if (programa == "wt.exe") i.Arguments = "-d ."; }
            Process.Start(i);
        }

        void Terminal()
        {
            string d = Directory.Exists(actual) ? actual : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            try { Lanzar("wt.exe", d); }
            catch (System.ComponentModel.Win32Exception) { Lanzar("powershell.exe", d); } // sin Terminal de Windows
        }

        static string Code()
        {
            foreach (var d in new[] { Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) + @"\Programs", Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) })
            {
                string r = d + @"\Microsoft VS Code\Code.exe";
                if (File.Exists(r)) return r;
            }
            return null;
        }

        void AbrirCode()
        {
            if (!Directory.Exists(actual)) return;
            string d = actual.EndsWith("\\") ? actual + "." : actual; // C:\ dejaría abierta la comilla
            Process.Start(new ProcessStartInfo(Code(), "\"" + d + "\"") { UseShellExecute = false });
        }

        void Copiar()
        {
            if (actual == "" || actual.StartsWith("::")) return;
            try { Clipboard.SetText(actual); } catch (COMException) { } // otra aplicación tiene el portapapeles
        }

        void NuevaCarpeta()
        {
            string d = actual;
            if (!Directory.Exists(d)) return;
            string n = "Carpeta nueva";
            for (int i = 2; Directory.Exists(System.IO.Path.Combine(d, n)) || File.Exists(System.IO.Path.Combine(d, n)); i++) n = "Carpeta nueva (" + i + ")";
            try { Directory.CreateDirectory(System.IO.Path.Combine(d, n)); }
            catch (UnauthorizedAccessException) { System.Media.SystemSounds.Beep.Play(); return; }
            catch (IOException) { System.Media.SystemSounds.Beep.Play(); return; }
            Explorador.EnPestana(carpeta, w =>
            {
                for (int i = 0; i < 15; i++) // la lista tarda un poco en enterarse
                {
                    Thread.Sleep(120);
                    dynamic x = w.Document.Folder.ParseName(n);
                    if (x == null) continue;
                    if (i < 2) continue;
                    w.Document.SelectItem(x, 3 | 4 | 8 | 16); // elegida, a la vista y lista para ponerle nombre
                    return;
                }
            });
        }

        // ---------- seguir a la carpeta ----------
        public static void Seguir(IntPtr h)
        {
            if (!Datos.A.ExploradorLateral) return;
            if (!IsWindow(h)) { Cerrar(h); return; }
            Lateral c;
            if (!abiertos.TryGetValue(h, out c)) { c = new Lateral(h); abiertos[h] = c; c.Show(); }
            IntPtr lista = FindWindowEx(h, IntPtr.Zero, "ShellTabWindowClass", null);
            Rect4 v, l;
            int oculta, ancho = Ancho(h);
            DwmGetWindowAttribute(h, 14, out oculta, 4);
            GetWindowRect(h, out v);
            bool ver = IsWindowVisible(h) && !IsIconic(h) && oculta == 0 && ancho > 0 && lista != IntPtr.Zero;
            GetWindowRect(lista, out l);
            ver &= l.B - l.T > 80;
            int total = ancho + (c.informatico ? l.R - l.L : 0);
            string estado = !ver ? "no" : l.L + "," + l.T + "," + l.B + "," + total;
            IntPtr antes = GetWindow(h, 3);
            if (estado != c.puesto || (ver && antes != c.mia))
            {
                if (!ver) SetWindowPos(c.mia, IntPtr.Zero, 0, 0, 0, 0, 0x97);
                else SetWindowPos(c.mia, antes == c.mia ? IntPtr.Zero : antes, l.L - ancho, l.T, total, l.B - l.T, 0x250u | (antes == c.mia ? 4u : 0u));
                c.puesto = estado;
            }
            if (reloj != null) return;
            reloj = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            int vuelta = 0;
            reloj.Tick += delegate
            {
                bool medir = ++vuelta % 4 == 0;
                foreach (var x in new List<IntPtr>(abiertos.Keys)) Seguir(x);
                if (medir && abiertos.Values.Any(x => x.puesto != "no")) Medidor.Medir(Dispatcher.CurrentDispatcher, () => { foreach (var x in abiertos.Values) x.Escribir(); });
            };
            reloj.Start();
        }

        /// Marca en el panel la carpeta en la que estás.
        public static void Donde(IntPtr h, string ruta)
        {
            Lateral c;
            if (!abiertos.TryGetValue(h, out c)) return;
            if (c.actual != ruta && c.actual != "") { c.actual = ruta; c.Informatico(false); } // navegaste por la dirección o el buscador
            c.actual = ruta;
            foreach (var f in c.filas)
            {
                bool es = !c.informatico && string.Equals(f.Key, ruta, StringComparison.OrdinalIgnoreCase);
                f.Value.Tag = es ? (object)true : null;
                f.Value.Background = es ? c.Tinta(0x26) : Brushes.Transparent;
            }
        }

        public static void Cerrar(IntPtr h)
        {
            Lateral c;
            if (!abiertos.TryGetValue(h, out c)) return;
            abiertos.Remove(h);
            if (c.busqueda != null) c.busqueda.Parar();
            Medidor.VerProcesos = abiertos.Values.Any(x => x.informatico);
            c.Close();
            if (abiertos.Count == 0 && reloj != null) { reloj.Stop(); reloj = null; }
        }

        void Escribir()
        {
            var t = DateTime.Now;
            if (hora != null)
            {
                hora.Text = t.ToString("H:mm", Cl);
                string f = t.ToString("dddd d 'de' MMMM", Cl);
                fecha.Text = char.ToUpper(f[0]) + f.Substring(1);
            }
            if (baja != null) { baja.Text = Velocidad(Medidor.Baja); sube.Text = Velocidad(Medidor.Sube); }
            EscribirInformatico();
            EscribirDiscos();
            if (usos[0] == null) return;
            double[] v = { Medidor.Cpu, Medidor.Ram };
            for (int i = 0; i < 2; i++)
            {
                usos[i].Text = Math.Round(v[i]) + " %";
                barras[i].Width = Math.Max(4, (Medida - 42) * Math.Min(100, v[i]) / 100);
                barras[i].Background = Nivel(v[i]);
            }
        }

        static readonly Brush Rojo = Fijo("FF6B5E"), Amarillo = Fijo("FFB340"), Azul = Fijo("4C9DFF");
        static Brush Fijo(string c) { var b = new SolidColorBrush(Widget.Rgb(c)); b.Freeze(); return b; }
        static Brush Nivel(double v) { return v >= 90 ? Rojo : v >= 75 ? Amarillo : Azul; }

        void EscribirDiscos()
        {
            if (discos == null) return;
            var d = Medidor.Discos;
            string clave = string.Join("|", d.Select(x => x.Nombre + x.Libre + x.Total));
            if (clave == discosPuestos) return;
            discosPuestos = clave;
            discos.Children.Clear();
            foreach (var x in d)
            {
                string raiz = x.Raiz;
                var s = new StackPanel { Margin = new Thickness(4, 3, 4, 5) };
                var f = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
                var libre = Texto(Math.Round(x.Libre / 1073741824.0) + " GB libres", 12, 0xF2); DockPanel.SetDock(libre, Dock.Right);
                f.Children.Add(libre); f.Children.Add(Texto(x.Nombre, 12, 0xB4));
                double uso = 100.0 * (x.Total - x.Libre) / x.Total;
                var riel = new Grid { Height = 4 };
                riel.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = Tinta(0x22) });
                riel.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = Nivel(uso), HorizontalAlignment = HorizontalAlignment.Left, Width = Math.Max(4, (Medida - 50) * uso / 100) });
                s.Children.Add(f); s.Children.Add(riel);
                var b = Tocable(s, x.Nombre, () => Abrir(raiz));
                b.Margin = new Thickness(-4, 0, -4, 0);
                b.ToolTip = Math.Round((x.Total - x.Libre) / 1073741824.0) + " de " + Math.Round(x.Total / 1073741824.0) + " GB en uso";
                discos.Children.Add(b);
            }
        }

        static string Velocidad(double b)
        {
            return b < 1000 ? "0 KB/s" : b < 1e6 ? Math.Round(b / 1000) + " KB/s" : (b / 1e6).ToString("0.0", Cl) + " MB/s";
        }
    }

    /// Uso del equipo y de la red, una sola lectura para todas las carpetas abiertas.
    static class Medidor
    {
        [StructLayout(LayoutKind.Sequential)] struct Memoria { public uint Tam, Uso; public ulong Total, Libre, a, b, c, d, e; }
        [DllImport("kernel32")] static extern bool GetSystemTimes(out long libre, out long nucleo, out long usuario);
        [DllImport("kernel32")] static extern bool GlobalMemoryStatusEx(ref Memoria m);

        public class Disco { public string Raiz, Nombre; public long Libre, Total; }
        public static double Cpu, Ram, Baja, Sube;
        public static string Ip = "";
        public static volatile bool VerProcesos;
        public static Disco[] Discos = new Disco[0];
        public static KeyValuePair<string, long>[] Procesos = new KeyValuePair<string, long>[0];
        static int vuelta;

        public static ulong MemoriaTotal() { var m = new Memoria { Tam = 64 }; GlobalMemoryStatusEx(ref m); return m.Total; }
        public static string[] Fijos() { return DriveInfo.GetDrives().Where(x => x.DriveType == DriveType.Fixed && x.IsReady).Select(x => x.Name).ToArray(); }

        static void LeerProcesos()
        {
            var suma = new Dictionary<string, long>();
            foreach (var p in Process.GetProcesses())
                using (p)
                {
                    if (p.Id == 0 || p.ProcessName == "Memory Compression") continue;
                    long ya;
                    suma.TryGetValue(p.ProcessName, out ya);
                    suma[p.ProcessName] = ya + p.WorkingSet64;
                }
            Procesos = suma.OrderByDescending(x => x.Value).Take(6).ToArray();
        }

        static long l0, t0, r0 = -1, e0;
        static DateTime cuando, redesDe;
        static NetworkInterface[] redes = new NetworkInterface[0];
        static int ocupado;

        public static void Medir(Dispatcher hilo, Action listo)
        {
            if (Interlocked.Exchange(ref ocupado, 1) == 1) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { Leer(); }
                catch (NetworkInformationException) { redesDe = DateTime.MinValue; r0 = -1; } // cambió la conexión
                catch (Exception) { } // un medidor en blanco es mejor que una caída
                finally { Interlocked.Exchange(ref ocupado, 0); }
                hilo.BeginInvoke(listo);
            });
        }

        static void Leer()
        {
            long l, n, u;
            GetSystemTimes(out l, out n, out u);
            long t = n + u;
            if (t0 > 0 && t > t0) Cpu = Math.Max(0, 100.0 * (1 - (double)(l - l0) / (t - t0)));
            l0 = l; t0 = t;
            var m = new Memoria { Tam = 64 };
            GlobalMemoryStatusEx(ref m);
            Ram = m.Uso;
            var ya = DateTime.Now;
            if ((ya - redesDe).TotalSeconds > 15)
            {
                redesDe = ya;
                redes = NetworkInterface.GetAllNetworkInterfaces().Where(x => x.OperationalStatus == OperationalStatus.Up && x.NetworkInterfaceType != NetworkInterfaceType.Loopback && x.GetIPProperties().GatewayAddresses.Any(y => !y.Address.Equals(IPAddress.Any))).ToArray();
                Ip = redes.SelectMany(x => x.GetIPProperties().UnicastAddresses).Where(x => x.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork).Select(x => x.Address.ToString()).FirstOrDefault() ?? "";
                var ds = new List<Disco>();
                foreach (var d in DriveInfo.GetDrives())
                    try { if ((d.DriveType == DriveType.Fixed || d.DriveType == DriveType.Removable) && d.IsReady && d.TotalSize > 0) ds.Add(new Disco { Raiz = d.Name, Nombre = (d.DriveType == DriveType.Fixed ? "Disco " : "USB ") + d.Name.Substring(0, 2), Libre = d.TotalFreeSpace, Total = d.TotalSize }); }
                    catch (IOException) { } // se desconectó recién
                    catch (UnauthorizedAccessException) { }
                Discos = ds.ToArray();
            }
            if (!VerProcesos) vuelta = 0;
            else if (vuelta++ % 3 == 0) LeerProcesos();
            long r = 0, e = 0;
            foreach (var x in redes) { var q = x.GetIPStatistics(); r += q.BytesReceived; e += q.BytesSent; }
            double s = (ya - cuando).TotalSeconds;
            if (r0 >= 0 && s > 0 && s < 5) { Baja = Math.Max(0, r - r0) / s; Sube = Math.Max(0, e - e0) / s; }
            r0 = r; e0 = e; cuando = ya;
        }
    }
}
