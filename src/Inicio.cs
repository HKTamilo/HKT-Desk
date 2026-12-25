using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WF = System.Windows.Forms;

namespace HKTDesk
{
    /// Reemplaza el menú Inicio por un panel propio. Escucha la tecla Windows y el clic en el botón Inicio.
    /// No guarda ni mira qué se escribe: de las demás teclas solo importa si se usaron junto con Windows.
    /// Con un juego o un video en pantalla completa se retira del todo y queda el Inicio de Windows.
    public static class Inicio
    {
        [StructLayout(LayoutKind.Sequential)] struct Punto { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct Tecla { public int Vk, Scan, Flags, Hora; public IntPtr Extra; }
        [StructLayout(LayoutKind.Sequential)] struct Raton { public Punto P; public int Dato, Flags, Hora; public IntPtr Extra; }
        [StructLayout(LayoutKind.Sequential)] struct Rect4 { public int L, T, R, B; }
        delegate IntPtr Gancho(int n, IntPtr w, IntPtr l);
        [DllImport("user32")] static extern IntPtr SetWindowsHookEx(int id, Gancho g, IntPtr m, uint hilo);
        [DllImport("user32")] static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport("user32")] static extern IntPtr CallNextHookEx(IntPtr h, int n, IntPtr w, IntPtr l);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string n);
        [DllImport("user32")] static extern void keybd_event(byte vk, byte scan, uint f, IntPtr extra);
        [DllImport("user32")] static extern IntPtr WindowFromPoint(Punto p);
        [DllImport("user32")] static extern IntPtr GetAncestor(IntPtr h, uint q);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string t);
        [DllImport("user32")] static extern bool GetWindowRect(IntPtr h, out Rect4 r);

        delegate void Aviso(IntPtr g, uint ev, IntPtr h, int o, int c, uint t, uint hora);
        [DllImport("user32")] static extern IntPtr SetWinEventHook(uint a, uint b, IntPtr m, Aviso f, uint p, uint t, uint modo);
        [DllImport("user32")] static extern bool UnhookWinEvent(IntPtr g);
        [DllImport("user32")] static extern IntPtr GetForegroundWindow();

        static readonly IntPtr Marca = new IntPtr(0x484B54); // reconoce las teclas que manda HKT Desk
        static Dispatcher hilo;
        static IntPtr gTeclado, gRaton;
        static Aviso alCambiar;
        static Gancho teclado, raton; // en campos para que no los recoja el GC
        static PanelInicio panel;
        static bool win, sola, tragado;
        static volatile Rect4[] barras = new Rect4[0], botones = new Rect4[0];
        static int buscando, vista;

        public static void Activar(bool si)
        {
            if (si == (hilo != null)) return;
            if (!si)
            {
                hilo.BeginInvokeShutdown(DispatcherPriority.Send); hilo = null;
                panel.Close(); panel = null;
                return;
            }
            panel = new PanelInicio();
            var listo = new ManualResetEvent(false);
            // Hilo propio: Windows espera la respuesta de los ganchos en cada tecla.
            var t = new Thread(() =>
            {
                hilo = Dispatcher.CurrentDispatcher;
                teclado = Teclado; raton = AlRaton;
                Revisar();
                alCambiar = delegate { Revisar(); };
                IntPtr g = SetWinEventHook(3, 3, IntPtr.Zero, alCambiar, 0, 0, 0); // cambio de ventana al frente
                // Un juego puede pasar a pantalla completa sin cambiar de ventana.
                var reloj = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                reloj.Tick += delegate { Revisar(); };
                reloj.Start();
                BuscarBotones();
                listo.Set();
                Dispatcher.Run();
                reloj.Stop();
                UnhookWinEvent(g);
                Soltar();
            }) { IsBackground = true, Name = "Inicio", Priority = ThreadPriority.AboveNormal };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            listo.WaitOne();
        }

        static void Revisar()
        {
            bool libre = !PantallaCompleta();
            if (libre && gTeclado == IntPtr.Zero)
            {
                win = sola = tragado = false;
                IntPtr m = GetModuleHandle(null);
                gTeclado = SetWindowsHookEx(13, teclado, m, 0); gRaton = SetWindowsHookEx(14, raton, m, 0);
            }
            else if (!libre) Soltar();
        }

        static void Soltar()
        {
            if (gTeclado != IntPtr.Zero) UnhookWindowsHookEx(gTeclado);
            if (gRaton != IntPtr.Zero) UnhookWindowsHookEx(gRaton);
            gTeclado = gRaton = IntPtr.Zero;
        }

        static string Clase(IntPtr h)
        {
            var s = new StringBuilder(64);
            GetClassName(h, s, 64);
            return s.ToString();
        }

        static bool PantallaCompleta()
        {
            IntPtr h = GetForegroundWindow();
            Rect4 r;
            if (h == IntPtr.Zero || !GetWindowRect(h, out r)) return false;
            // El escritorio y las vistas del propio Windows también cubren el monitor.
            if (new[] { "Progman", "WorkerW", "XamlExplorerHostIslandWindow", "Windows.UI.Core.CoreWindow" }.Contains(Clase(h))) return false;
            var m = WF.Screen.FromHandle(h).Bounds;
            return r.L <= m.Left && r.T <= m.Top && r.R >= m.Right && r.B >= m.Bottom;
        }

        static void Alternar()
        {
            var p = panel;
            if (p != null) p.Dispatcher.BeginInvoke(new Action(p.Alternar), DispatcherPriority.Send);
        }

        static void Pulsar(byte vk, bool baja) { keybd_event(vk, 0, baja ? 0u : 2u, Marca); }

        public static void Ver() { if (panel != null && !panel.Abierto) panel.Alternar(); }

        /// Una tecla sin función: hace que Windows no abra su Inicio, y nos deja pasar al frente.
        public static void Muda() { Pulsar(0xE8, true); Pulsar(0xE8, false); }

        public static void AbrirOriginal()
        {
            Pulsar(0x11, true); Pulsar(0x1B, true); Pulsar(0x1B, false); Pulsar(0x11, false);
        }

        static IntPtr Teclado(int n, IntPtr w, IntPtr l)
        {
            if (n >= 0)
            {
                var t = (Tecla)Marshal.PtrToStructure(l, typeof(Tecla));
                bool baja = w.ToInt32() == 0x100 || w.ToInt32() == 0x104;
                if (t.Extra != Marca)
                {
                    if (t.Vk == 0x5B || t.Vk == 0x5C)
                    {
                        if (baja && !win) { win = sola = true; Dispatcher.CurrentDispatcher.BeginInvoke(new Action(Muda), DispatcherPriority.Send); }
                        else if (!baja) { if (win && sola) Alternar(); win = false; }
                    }
                    else if (baja) sola = false; // es un atajo, como Win + E
                }
            }
            return CallNextHookEx(IntPtr.Zero, n, w, l);
        }

        static bool Dentro(Rect4[] l, Punto p) { return l.Any(r => p.X >= r.L && p.X < r.R && p.Y >= r.T && p.Y < r.B); }

        static IntPtr AlRaton(int n, IntPtr w, IntPtr l)
        {
            if (n >= 0)
            {
                int m = w.ToInt32();
                var p = (Punto)Marshal.PtrToStructure(l, typeof(Punto));
                if (m == 0x200)
                {
                    // El botón se mueve cuando se abren programas: se vuelve a ubicar al acercarse.
                    if (Environment.TickCount - vista > 1000 && Dentro(barras, p)) BuscarBotones();
                }
                else if (m == 0x201)
                {
                    sola = false;
                    if (Dentro(botones, p) && EsBarra(p)) { tragado = true; Alternar(); return new IntPtr(1); }
                }
                else if (m == 0x202 && tragado) { tragado = false; return new IntPtr(1); }
                else sola = false;
            }
            return CallNextHookEx(IntPtr.Zero, n, w, l);
        }

        static bool EsBarra(Punto p)
        {
            string c = Clase(GetAncestor(WindowFromPoint(p), 2));
            return c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd";
        }

        static void BuscarBotones()
        {
            vista = Environment.TickCount;
            if (Interlocked.Exchange(ref buscando, 1) == 1) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    var bs = new List<Rect4>(); var ini = new List<Rect4>();
                    foreach (var c in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
                        for (IntPtr b = IntPtr.Zero; (b = FindWindowEx(IntPtr.Zero, b, c, null)) != IntPtr.Zero;)
                        {
                            Rect4 r;
                            if (GetWindowRect(b, out r)) bs.Add(r);
                            var e = AutomationElement.FromHandle(b).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "StartButton"));
                            if (e == null) continue;
                            var q = e.Current.BoundingRectangle;
                            if (!q.IsEmpty) ini.Add(new Rect4 { L = (int)q.Left, T = (int)q.Top, R = (int)q.Right, B = (int)q.Bottom });
                        }
                    barras = bs.ToArray(); botones = ini.ToArray();
                }
                catch (Exception) { } // Explorer reiniciándose: se intenta de nuevo al volver a la barra
                finally { buscando = 0; }
            });
        }
    }

    class PanelInicio : Window
    {
        class App { public string Nombre, Clave, Id, Imagen; public int Lado, Huella; public BitmapSource Icono; public bool Extra; }

        const double Aire = 44;
        double ancho, alto, celdaAncho, celdaAlto;
        int columnas;
        static Ajustes A { get { return Datos.A; } }
        public bool Abierto { get { return abierto; } }

        [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, IntPtr p);
        [DllImport("user32")] static extern bool AttachThreadInput(uint a, uint b, bool si);
        [DllImport("kernel32")] static extern uint GetCurrentThreadId();
        [DllImport("user32")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32")] static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32")] static extern bool LockWorkStation();

        readonly TextBox buscar = new TextBox();
        readonly TextBlock pista = new TextBlock { Text = "Buscar, calcular o > para comandos", IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, FontSize = 17, Margin = new Thickness(2, 0, 0, 0) };
        readonly StackPanel lista = new StackPanel();
        readonly ScrollViewer rollo;
        readonly ImageBrush detras = new ImageBrush { Stretch = Stretch.Fill };
        readonly Border tinte = new Border();
        readonly Border filo = new Border { BorderThickness = new Thickness(1), IsHitTestVisible = false };
        readonly Border caja = new Border { CornerRadius = new CornerRadius(14), Height = 44, Padding = new Thickness(14, 0, 14, 0) };
        readonly ScaleTransform escala = new ScaleTransform(1, 1);
        readonly Grid raiz;
        readonly Border sombra = new Border { Background = Brushes.Black, Effect = new DropShadowEffect { BlurRadius = 40, ShadowDepth = 10, Direction = 270, Opacity = 0.45 } };
        readonly Border vidrio = new Border();
        readonly Button energia;
        readonly double k = WF.Screen.PrimaryScreen.Bounds.Width / SystemParameters.PrimaryScreenWidth;

        List<App> apps = new List<App>();
        readonly List<Button> celdas = new List<Button>();
        int elegida = -1;
        bool abierto, cargando;
        DateTime cargadas;
        IntPtr h;

        public PanelInicio()
        {
            Title = "HKT Desk · Inicio";
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false; ShowActivated = false; Topmost = true; UseLayoutRounding = true;
            Left = Top = -9000;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            Resources = (ResourceDictionary)XamlReader.Parse(Xaml);

            buscar.Style = (Style)Resources["Buscador"];
            AutomationProperties.SetName(buscar, "Buscar aplicaciones");
            var lupa = new TextBlock { Text = "\uE721", FontFamily = Glifos, FontSize = 16, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 11, 0), Opacity = 0.6 };
            var campo = new Grid(); campo.Children.Add(pista); campo.Children.Add(buscar);
            var dentro = new DockPanel(); dentro.Children.Add(lupa); dentro.Children.Add(campo);
            caja.Child = dentro;

            energia = new Button { Content = "\uE7E8", Style = (Style)Resources["Redondo"], FontFamily = Glifos, FontSize = 17, Width = 44, Height = 44, Margin = new Thickness(10, 0, 0, 0), Focusable = false };
            AutomationProperties.SetName(energia, "Energía y opciones");
            energia.Click += delegate { Opciones(); };
            var arriba = new DockPanel { Margin = new Thickness(24, 24, 24, 12) };
            DockPanel.SetDock(energia, Dock.Right); arriba.Children.Add(energia); arriba.Children.Add(caja);

            rollo = new ScrollViewer { Content = lista, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false, Padding = new Thickness(22, 0, 22, 0), Margin = new Thickness(0, 0, 0, 14) };
            var cuerpo = new DockPanel();
            DockPanel.SetDock(arriba, Dock.Top); cuerpo.Children.Add(arriba); cuerpo.Children.Add(rollo);

            raiz = new Grid { Margin = new Thickness(Aire), RenderTransform = escala, RenderTransformOrigin = new Point(0.5, 0.5) };
            vidrio.Background = detras;
            raiz.Children.Add(sombra); raiz.Children.Add(vidrio);
            tinte.Child = cuerpo; raiz.Children.Add(tinte); raiz.Children.Add(filo);
            Content = raiz;

            buscar.TextChanged += delegate { pista.Visibility = buscar.Text == "" ? Visibility.Visible : Visibility.Hidden; Pintar(); };
            PreviewKeyDown += AlTeclear;
            Deactivated += delegate { Cerrar(); };
            Medir(WF.Screen.PrimaryScreen.WorkingArea);
            h = new WindowInteropHelper(this).EnsureHandle();
            SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x80); // fuera de Alt+Tab
            Cargar(true);
        }

        static readonly FontFamily Glifos = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");

        // ---------- aplicaciones ----------
        static string Plano(string s)
        {
            var b = new StringBuilder();
            foreach (char c in s.Normalize(NormalizationForm.FormD))
                if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) b.Append(char.ToLowerInvariant(c));
            return b.ToString();
        }

        /// Manuales, enlaces y desinstaladores: se encuentran al buscar, pero no llenan la cuadrícula.
        static bool EsExtra(string nombre, string id)
        {
            string n = Plano(nombre), i = id.ToLowerInvariant();
            return i.StartsWith("http") || new[] { ".url", ".chm", ".txt", ".html", ".htm", ".pdf", ".rtf" }.Any(i.EndsWith)
                || new[] { "uninstall", "desinstalar", "readme", "release notes" }.Any(n.Contains);
        }

        /// todo: vuelve a pedir cada icono, por si una aplicación se actualizó y lo cambió.
        void Cargar(bool todo = false)
        {
            if (cargando) return;
            cargando = true;
            int lado = (int)Math.Ceiling(A.InicioIcono * 2 * k);
            var propias = new Dictionary<string, string>(A.InicioImagenes);
            var previas = apps;
            var t = new Thread(() =>
            {
                Action<List<Catalogo.Ficha>> poner = f => { if (f != null) { var l = Vestidas(f, previas, propias, lado); previas = l; Dispatcher.BeginInvoke(new Action(() => Poner(l))); } };
                bool bien = false;
                try
                {
                    var guardado = Catalogo.Leer(lado);
                    bool visto = guardado != null;
                    poner(guardado);
                    if (visto && todo) Thread.Sleep(4000); // recién abierto: que Windows termine de partir
                    int r = Catalogo.Actualizar(lado, todo, () =>
                    {
                        if (visto) return;
                        var nombres = Catalogo.Leer(lado);
                        visto = nombres != null;
                        poner(nombres);
                    });
                    if (r == 2) poner(Catalogo.Reunir(lado, guardado ?? new List<Catalogo.Ficha>(), null)); // sin proceso aparte, aquí mismo
                    else if (r == 1) poner(Catalogo.Leer(lado));
                    bien = true;
                }
                catch (Exception) { } // se queda la lista anterior y se reintenta al abrir
                Dispatcher.BeginInvoke(new Action(() => { cargando = false; if (bien) cargadas = DateTime.Now; }));
            }) { IsBackground = true, Name = "Aplicaciones" };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        void Poner(List<App> l)
        {
            bool igual = l.Count == apps.Count && l.Zip(apps, (a, b) => a.Id == b.Id && a.Nombre == b.Nombre && a.Icono == b.Icono).All(x => x);
            apps = l;
            if (!igual && abierto) Pintar();
        }

        static List<App> Vestidas(List<Catalogo.Ficha> fichas, List<App> previas, Dictionary<string, string> propias, int lado)
        {
            var antes = previas.GroupBy(x => x.Id + "|" + x.Nombre).ToDictionary(x => x.Key, x => x.First());
            var l = new List<App>();
            foreach (var f in fichas)
            {
                var x = new App { Nombre = f.Nombre, Clave = Plano(f.Nombre), Id = f.Id, Extra = EsExtra(f.Nombre, f.Id), Lado = lado, Huella = Huella(f.Png) };
                propias.TryGetValue(x.Id, out x.Imagen);
                App v;
                if (antes.TryGetValue(x.Id + "|" + x.Nombre, out v) && v.Icono != null && v.Lado == lado && v.Imagen == x.Imagen && v.Huella == x.Huella) x.Icono = v.Icono;
                else x.Icono = Catalogo.Achicar(DeArchivo(x.Imagen), lado) ?? DePng(f.Png);
                l.Add(x);
            }
            return l;
        }

        static int Huella(byte[] b) { unchecked { int h = (int)2166136261; foreach (byte x in b) h = (h ^ x) * 16777619; return h; } }

        static BitmapSource DePng(byte[] b)
        {
            if (b.Length == 0) return null;
            using (var m = new System.IO.MemoryStream(b))
            {
                var i = BitmapDecoder.Create(m, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
                // Sin guardar el PNG ni sus datos: solo los puntos.
                var c = new FormatConvertedBitmap(i, PixelFormats.Pbgra32, null, 0);
                int paso = c.PixelWidth * 4;
                var px = new byte[paso * c.PixelHeight];
                c.CopyPixels(px, paso, 0);
                var r = BitmapSource.Create(c.PixelWidth, c.PixelHeight, 96, 96, PixelFormats.Pbgra32, null, px, paso);
                r.Freeze();
                return r;
            }
        }

        static BitmapSource DeArchivo(string f)
        {
            if (f == null) return null;
            try
            {
                using (var m = System.IO.File.OpenRead(f))
                    return BitmapDecoder.Create(m, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames.OrderByDescending(x => x.PixelWidth).First();
            }
            catch (Exception) { return null; } // borrada o dañada: vuelve el icono de la aplicación
        }

        void Pintar()
        {
            lista.Children.Clear(); celdas.Clear(); elegida = -1;
            string q = Plano(buscar.Text.Trim());
            if (q == "")
            {
                var usos = A.InicioUsos;
                var fijas = A.InicioFijas.Select(i => apps.FirstOrDefault(x => x.Id == i)).Where(x => x != null).ToList();
                var mas = A.InicioSinUsadas ? new List<App>() : apps.Where(x => usos.ContainsKey(x.Id) && !fijas.Contains(x) && !A.InicioOcultas.Contains(x.Id)).OrderByDescending(x => usos[x.Id]).Take(columnas).ToList();
                if (fijas.Count > 0) { Titulo("Fijas"); Grupo(fijas); }
                if (mas.Count > 0) { Titulo("Más usadas"); Grupo(mas); }
                if (fijas.Count + mas.Count > 0) Titulo("Todas");
                Grupo(apps.Where(x => !x.Extra && !A.InicioOcultas.Contains(x.Id)));
            }
            else
            {
                var r = apps.Where(x => x.Clave.Contains(q))
                    .OrderBy(x => x.Extra).ThenBy(x => x.Clave.StartsWith(q) ? 0 : x.Clave.Contains(" " + q) ? 1 : 2).ThenBy(x => x.Clave).Take(columnas * 6).ToList();
                string texto = buscar.Text.Trim();
                bool orden = texto.StartsWith(">");
                if (orden) { q = q.Substring(1).Trim(); r.Clear(); }
                string cuenta = orden ? null : Calculo.Resolver(texto);
                if (cuenta != null)
                    Linea("\uE8EF", "= " + cuenta, "Copiar", 20, b => { Clipboard.SetDataObject(cuenta, true); Cerrar(); });
                Grupo(r);
                if (orden)
                    foreach (var o in Ordenes.Where(x => (x.Nombre + " " + x.Claves).Split(' ').Any(p => Plano(p).StartsWith(q)) || Plano(x.Nombre).Contains(q)))
                    {
                        var una = o;
                        bool seguro = !una.Delicada;
                        Linea(una.Glifo, una.Nombre, null, 14, b =>
                        {
                            // Lo que cierra tus programas pide una segunda pulsación.
                            if (!seguro) { seguro = true; ((TextBlock)((DockPanel)b.Content).Children[1]).Text = "Pulsa otra vez para " + char.ToLower(una.Nombre[0]) + una.Nombre.Substring(1); return; }
                            Cerrar(); una.Hacer();
                        });
                    }
                else
                {
                    if (q.Length > 1)
                        foreach (var a in AjustesWindows.Where(x => (x[0] + " " + x[1]).Split(' ').Any(p => Plano(p).StartsWith(q)) || Plano(x[0]).Contains(q)).Take(3))
                        {
                            string uri = a[2];
                            Linea("\uE713", a[0], "Configuración", 14, b => Lanzar(uri));
                        }
                    Linea("\uE721", "Buscar “" + texto + "” en archivos", null, 14, b => Lanzar("search-ms:query=" + Uri.EscapeDataString(texto)));
                }
                Elegir(0);
            }
            rollo.ScrollToTop();
        }

        class Orden { public string Nombre, Claves, Glifo; public bool Delicada; public Action Hacer; }

        static readonly Orden[] Ordenes =
        {
            new Orden { Nombre = "Tema oscuro", Claves = "noche negro", Glifo = "\uE708", Hacer = () => Tema(false) },
            new Orden { Nombre = "Tema claro", Claves = "dia blanco", Glifo = "\uE706", Hacer = () => Tema(true) },
            new Orden { Nombre = "Colores del fondo", Claves = "paleta wallpaper", Glifo = "\uE790", Hacer = () => Principal.Actual.ColoresDelFondo() },
            new Orden { Nombre = "Abrir HKT Desk", Claves = "ajustes personalizar", Glifo = "\uE771", Hacer = () => Principal.Actual.Mostrar() },
            new Orden { Nombre = "Bloquear", Claves = "", Glifo = "\uE72E", Hacer = () => LockWorkStation() },
            new Orden { Nombre = "Suspender", Claves = "dormir", Glifo = "\uE708", Hacer = () => WF.Application.SetSuspendState(WF.PowerState.Suspend, false, false) },
            new Orden { Nombre = "Cerrar sesión", Claves = "salir", Glifo = "\uF3B1", Delicada = true, Hacer = () => Apagado("/l") },
            new Orden { Nombre = "Reiniciar", Claves = "", Glifo = "\uE777", Delicada = true, Hacer = () => Apagado("/r /t 0") },
            new Orden { Nombre = "Apagar", Claves = "", Glifo = "\uE7E8", Delicada = true, Hacer = () => Apagado("/s /t 0") }
        };

        static void Tema(bool claro)
        {
            Datos.A.TemaAuto = false; // si no, la hora lo desharía
            Datos.Guardar();
            ThreadPool.QueueUserWorkItem(delegate { Sistema.Tema("SystemUsesLightTheme", claro); Sistema.Tema("AppsUseLightTheme", claro); });
        }

        static readonly string[][] AjustesWindows = new[]
        {
            "Bluetooth y dispositivos|mouse audifonos parear|bluetooth", "Wi-Fi|wifi internet red|network-wifi", "Red e Internet|ethernet conexion|network-status", "VPN||network-vpn",
            "Pantalla|resolucion monitor brillo escala hz|display", "Luz nocturna|noche|nightlight", "Sonido|audio parlante microfono volumen|sound", "Notificaciones|avisos|notifications",
            "Asistencia de concentración|no molestar|quiethours", "Energía y batería|bateria suspension|powersleep", "Almacenamiento|disco espacio|storagesense", "Multitarea|ventanas acoplar|multitasking",
            "Información del sistema|pc version windows ram|about", "Fondo de escritorio|wallpaper personalizar|personalization-background", "Colores|tema acento|colors", "Pantalla de bloqueo||lockscreen",
            "Barra de tareas||taskbar", "Aplicaciones instaladas|desinstalar programas|appsfeatures", "Aplicaciones predeterminadas|navegador|defaultapps", "Aplicaciones de inicio|arranque|startupapps",
            "Cuentas|usuario perfil|yourinfo", "Opciones de inicio de sesión|pin clave contraseña huella|signinoptions", "Fecha y hora|reloj zona|dateandtime", "Idioma y región|teclado|regionlanguage",
            "Modo de juego|gaming juegos|gaming-gamemode", "Mouse|raton puntero cursor|mousetouchpad", "Impresoras|escaner imprimir|printers", "Windows Update|actualizar actualizaciones|windowsupdate",
            "Privacidad y seguridad|permisos|privacy", "Cámara|webcam|privacy-webcam", "Micrófono|voz|privacy-microphone", "Seguridad de Windows|antivirus defender|windowsdefender"
        }.Select(x => { var p = x.Split('|'); p[2] = "ms-settings:" + p[2]; return p; }).ToArray();

        /// Resultado de una línea: glifo, texto y, a la derecha, qué es.
        void Linea(string glifo, string texto, string nota, double tam, Action<Button> f)
        {
            var d = new DockPanel();
            d.Children.Add(new TextBlock { Text = glifo, FontFamily = Glifos, FontSize = 16, Width = 32, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75 });
            var t = new TextBlock { Text = texto, FontSize = tam, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            d.Children.Add(t);
            if (nota != null)
            {
                var n = new TextBlock { Text = nota, FontSize = 12.5, Opacity = 0.6, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(n, Dock.Right);
                d.Children.Insert(1, n);
            }
            var b = new Button { Style = (Style)Resources["Linea"], Content = d, Focusable = false };
            AutomationProperties.SetName(b, texto);
            b.Click += delegate { f(b); };
            lista.Children.Add(b); celdas.Add(b);
        }

        void Titulo(string s)
        {
            lista.Children.Add(new TextBlock { Text = s, FontSize = 13, FontWeight = FontWeights.SemiBold, Opacity = 0.6, Margin = new Thickness(12, 8, 0, 4) });
        }

        void Grupo(IEnumerable<App> l)
        {
            int t = A.InicioIcono;
            var w = new WrapPanel { ItemWidth = celdaAncho, ItemHeight = celdaAlto };
            foreach (var x in l)
            {
                var una = x;
                var s = new StackPanel();
                var img = new Image { Source = x.Icono, Width = t, Height = t, Margin = new Thickness(0, 10, 0, 7), RenderTransformOrigin = new Point(0.5, 0.9), RenderTransform = new ScaleTransform(1, 1) };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                s.Children.Add(img);
                if (!A.InicioSinNombres) s.Children.Add(new TextBlock { Text = x.Nombre, FontSize = 12, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, LineHeight = 15, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, MaxHeight = 30, Margin = new Thickness(5, 0, 5, 0) });
                var b = new Button { Style = (Style)Resources["App"], Content = s, Focusable = false, ToolTip = x.Nombre };
                AutomationProperties.SetName(b, x.Nombre);
                b.Click += delegate { Abrir(una); };
                b.PreviewMouseRightButtonUp += (o, e) => { e.Handled = true; OpcionesDe(una, b); };
                b.MouseEnter += delegate { Crecer(img, 1.13); };
                b.MouseLeave += delegate { Crecer(img, 1); };
                w.Children.Add(b); celdas.Add(b);
            }
            lista.Children.Add(w);
        }

        static void Crecer(Image i, double a)
        {
            if (!Widget.Animar) return;
            var d = new DoubleAnimation(a, TimeSpan.FromMilliseconds(a > 1 ? 220 : 260)) { EasingFunction = a > 1 ? (IEasingFunction)new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.6 } : new CubicEase { EasingMode = EasingMode.EaseOut } };
            i.RenderTransform.BeginAnimation(ScaleTransform.ScaleXProperty, d);
            i.RenderTransform.BeginAnimation(ScaleTransform.ScaleYProperty, d);
        }

        void Elegir(int i)
        {
            if (elegida >= 0 && elegida < celdas.Count) celdas[elegida].Tag = null;
            elegida = celdas.Count == 0 ? -1 : Math.Max(0, Math.Min(celdas.Count - 1, i));
            if (elegida < 0) return;
            celdas[elegida].Tag = "si";
            celdas[elegida].BringIntoView();
        }

        /// La celda más cercana arriba o abajo, también al pasar de un grupo a otro.
        void Subir(int paso)
        {
            if (elegida < 0) { Elegir(0); return; }
            var c = celdas[elegida].TranslatePoint(new Point(celdas[elegida].ActualWidth / 2, 0), lista);
            var o = celdas.Select((b, i) => new { i, p = b.TranslatePoint(new Point(b.ActualWidth / 2, 0), lista) }).Where(x => (x.p.Y - c.Y) * paso > 5)
                .OrderBy(x => Math.Abs(x.p.Y - c.Y)).ThenBy(x => Math.Abs(x.p.X - c.X)).FirstOrDefault();
            if (o != null) Elegir(o.i);
        }

        void AlTeclear(object s, KeyEventArgs e)
        {
            e.Handled = true;
            if (e.Key == Key.Escape) { if (buscar.Text != "") buscar.Clear(); else Cerrar(); }
            else if (e.Key == Key.Enter) { if (elegida >= 0) celdas[elegida].RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
            else if (e.Key == Key.Down) Subir(1);
            else if (e.Key == Key.Up) Subir(-1);
            else if (e.Key == Key.Tab) Elegir(elegida + ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? -1 : 1));
            else if (elegida >= 0 && e.Key == Key.Right && buscar.CaretIndex == buscar.Text.Length) Elegir(elegida + 1);
            else if (elegida > 0 && e.Key == Key.Left && buscar.CaretIndex == buscar.Text.Length) Elegir(elegida - 1);
            else e.Handled = false;
        }

        void Abrir(App x)
        {
            int n;
            Datos.A.InicioUsos.TryGetValue(x.Id, out n);
            Datos.A.InicioUsos[x.Id] = n + 1;
            Datos.Guardar();
            Lanzar(x.Id.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? x.Id : @"shell:AppsFolder\" + x.Id);
        }

        void Lanzar(string que)
        {
            try { Process.Start(new ProcessStartInfo(que) { UseShellExecute = true }); }
            catch (System.ComponentModel.Win32Exception) { } // cancelado en el aviso de permisos, o Windows ya mostró el error
            Cerrar();
        }

        ContextMenu Menu(UIElement junto, bool cierra, out Action<string, Action> op)
        {
            var m = new ContextMenu { Style = (Style)Resources["Menu"], PlacementTarget = junto, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, Background = Fondo(true), Foreground = Foreground };
            op = (t, f) =>
            {
                var i = new MenuItem { Header = t, Style = (Style)Resources["Opcion"] };
                i.Click += delegate { if (cierra) Cerrar(); f(); };
                m.Items.Add(i);
            };
            return m;
        }

        /// Clic derecho en una aplicación.
        void OpcionesDe(App x, Button b)
        {
            Action<string, Action> op;
            var m = Menu(b, false, out op);
            Action<Action> cambiar = f => { f(); Datos.Guardar(); double y = rollo.VerticalOffset; Pintar(); rollo.ScrollToVerticalOffset(y); };
            if (A.InicioFijas.Contains(x.Id)) op("Quitar de Fijas", () => cambiar(() => A.InicioFijas.Remove(x.Id)));
            else op("Fijar arriba", () => cambiar(() => { A.InicioOcultas.Remove(x.Id); A.InicioFijas.Add(x.Id); }));
            if (A.InicioOcultas.Contains(x.Id)) op("Volver a mostrar", () => cambiar(() => A.InicioOcultas.Remove(x.Id)));
            else op("Ocultar", () => cambiar(() => { A.InicioFijas.Remove(x.Id); A.InicioOcultas.Add(x.Id); }));
            op("Cambiar icono…", () => CambiarIcono(x));
            if (A.InicioImagenes.ContainsKey(x.Id)) op("Volver al icono original", () => { A.InicioImagenes.Remove(x.Id); Datos.Guardar(); Cargar(); });
            m.IsOpen = true;
        }

        void CambiarIcono(App x)
        {
            Cerrar();
            var d = new Microsoft.Win32.OpenFileDialog { Title = "Icono para " + x.Nombre, Filter = "Imágenes|*.png;*.ico;*.jpg;*.jpeg;*.bmp" };
            if (d.ShowDialog() != true) return;
            string dir = System.IO.Path.Combine(Datos.Carpeta, "iconos");
            System.IO.Directory.CreateDirectory(dir);
            string copia = System.IO.Path.Combine(dir, Guid.NewGuid().ToString("N") + System.IO.Path.GetExtension(d.FileName));
            System.IO.File.Copy(d.FileName, copia);
            A.InicioImagenes[x.Id] = copia;
            Datos.Guardar();
            Mostrar();
            Cargar();
        }

        void Opciones()
        {
            Action<string, Action> op;
            var m = Menu(energia, true, out op);
            op("Configuración", () => Lanzar("ms-settings:"));
            op("Inicio de Windows", Inicio.AbrirOriginal);
            m.Items.Add(new Separator { Style = (Style)Resources["Raya"] });
            op("Bloquear", () => LockWorkStation());
            op("Suspender", () => WF.Application.SetSuspendState(WF.PowerState.Suspend, false, false));
            op("Cerrar sesión", () => Apagado("/l"));
            op("Reiniciar", () => Apagado("/r /t 0"));
            op("Apagar", () => Apagado("/s /t 0"));
            m.IsOpen = true;
        }

        static void Apagado(string args)
        {
            Process.Start(new ProcessStartInfo("shutdown.exe", args) { UseShellExecute = false, CreateNoWindow = true });
        }

        // ---------- abrir y cerrar ----------
        static bool Claro
        {
            get
            {
                if (A.InicioTema == "claro") return true;
                if (A.InicioTema == "oscuro") return false;
                if (A.InicioTema != "color") return Reg.Entero(Reg.Tema, "SystemUsesLightTheme", 1) == 1;
                var c = Widget.Rgb(A.InicioColor); // letras oscuras sobre colores claros
                return c.R * 0.299 + c.G * 0.587 + c.B * 0.114 > 150;
            }
        }

        static Brush Fondo(bool solido)
        {
            var c = A.InicioTema == "color" ? Widget.Rgb(A.InicioColor) : Claro ? Color.FromRgb(0xF6, 0xF6, 0xF8) : Color.FromRgb(0x1E, 0x1E, 0x22);
            c.A = solido ? (byte)0xF6 : (byte)(A.InicioOpacidad * 255 / 100);
            return new SolidColorBrush(c);
        }

        void Vestir()
        {
            bool claro = Claro;
            Foreground = claro ? new SolidColorBrush(Color.FromRgb(0x1D, 0x1D, 0x1F)) : Brushes.White;
            buscar.Foreground = buscar.CaretBrush = Foreground;
            pista.Foreground = new SolidColorBrush(claro ? Color.FromArgb(0x9C, 0, 0, 0) : Color.FromArgb(0xA8, 255, 255, 255));
            tinte.Background = Fondo(false);
            Resources["Suave"] = new SolidColorBrush(claro ? Color.FromArgb(0x16, 0, 0, 0) : Color.FromArgb(0x1E, 255, 255, 255));
            Resources["Marcado"] = new SolidColorBrush(claro ? Color.FromArgb(0x24, 0, 0, 0) : Color.FromArgb(0x34, 255, 255, 255));
            caja.Background = (Brush)Resources["Suave"];
            filo.BorderBrush = new SolidColorBrush(claro ? Color.FromArgb(0x90, 255, 255, 255) : Color.FromArgb(0x38, 255, 255, 255));
        }

        void Medir(System.Drawing.Rectangle a)
        {
            celdaAncho = A.InicioIcono + 48; celdaAlto = A.InicioIcono + (A.InicioSinNombres ? 24 : 60);
            // Nunca más grande que la pantalla.
            columnas = Math.Max(3, Math.Min(A.InicioColumnas, (int)((a.Width / k - 80) / celdaAncho)));
            int filas = Math.Max(2, Math.Min(A.InicioFilas, (int)((a.Height / k - 140) / celdaAlto)));
            ancho = columnas * celdaAncho + 44; alto = filas * celdaAlto + 118;
            Width = ancho + 2 * Aire; Height = alto + 2 * Aire;
            sombra.CornerRadius = vidrio.CornerRadius = tinte.CornerRadius = filo.CornerRadius = new CornerRadius(A.InicioRadio);
        }

        public void Alternar() { if (abierto) Cerrar(); else Mostrar(); }

        void Mostrar()
        {
            abierto = true;
            if ((DateTime.Now - cargadas).TotalSeconds > 60 || apps.Any(x => x.Lado != 0 && x.Lado != (int)Math.Ceiling(A.InicioIcono * 2 * k))) Cargar();
            var a = WF.Screen.FromPoint(WF.Cursor.Position).WorkingArea;
            Medir(a);
            Left = Math.Round((a.Left + a.Width / 2.0) / k - Width / 2);
            Top = Math.Round(A.InicioAbajo ? a.Bottom / k - 12 + Aire - Height : (a.Top + a.Height / 2.0) / k - Height / 2);
            raiz.RenderTransformOrigin = new Point(0.5, A.InicioAbajo ? 1 : 0.5);
            detras.ImageSource = Borroso((int)((Left + Aire) * k), (int)((Top + Aire) * k), (int)(ancho * k), (int)(alto * k));
            Vestir();
            if (buscar.Text != "") buscar.Clear(); else Pintar();
            Mover(1, 1.0, 0.94, 230);
            Show();
            AlFrente();
            buscar.Focus();
        }

        /// Windows solo cede el frente a quien recibió la última entrada, y la tecla la recibió otro programa.
        void AlFrente()
        {
            for (int i = 0; i < 3 && GetForegroundWindow() != h; i++)
            {
                Inicio.Muda();
                uint otro = GetWindowThreadProcessId(GetForegroundWindow(), IntPtr.Zero), yo = GetCurrentThreadId();
                bool unido = i > 0 && otro != 0 && otro != yo && AttachThreadInput(yo, otro, true);
                SetForegroundWindow(h);
                if (unido) AttachThreadInput(yo, otro, false);
            }
            Activate();
        }

        void Cerrar()
        {
            if (!abierto) return;
            abierto = false;
            Mover(0, 0.97, null, 130);
        }

        void Mover(double opacidad, double tam, double? desde, int ms)
        {
            if (!Widget.Animar) ms = 1;
            var d = TimeSpan.FromMilliseconds(ms);
            var f = new CubicEase { EasingMode = EasingMode.EaseOut };
            var o = new DoubleAnimation(opacidad, d) { EasingFunction = f };
            if (desde != null) o.From = 0;
            else o.Completed += delegate { if (!abierto) Hide(); };
            var t = new DoubleAnimation(tam, d) { EasingFunction = f, From = desde };
            BeginAnimation(OpacityProperty, o);
            escala.BeginAnimation(ScaleTransform.ScaleXProperty, t);
            escala.BeginAnimation(ScaleTransform.ScaleYProperty, t);
        }

        /// Foto de lo que hay detrás, reducida, difuminada y con más color, como el vidrio de macOS. No se guarda.
        static BitmapSource Borroso(int x, int y, int w, int alto)
        {
            int n = w / 8, m = alto / 8;
            var px = new byte[n * m * 4];
            try
            {
                using (var b = new System.Drawing.Bitmap(w, alto, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
                using (var c = new System.Drawing.Bitmap(n, m, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
                {
                    using (var g = System.Drawing.Graphics.FromImage(b)) g.CopyFromScreen(x, y, 0, 0, b.Size);
                    using (var g = System.Drawing.Graphics.FromImage(c)) { g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear; g.DrawImage(b, 0, 0, n, m); }
                    var d = c.LockBits(new System.Drawing.Rectangle(0, 0, n, m), System.Drawing.Imaging.ImageLockMode.ReadOnly, c.PixelFormat);
                    Marshal.Copy(d.Scan0, px, 0, px.Length);
                    c.UnlockBits(d);
                }
            }
            catch (System.ComponentModel.Win32Exception) { } // sin acceso a la pantalla: queda oscuro
            for (int v = 0; v < 3; v++) { px = Suavizar(px, n, m, 1, 0, 6); px = Suavizar(px, n, m, 0, 1, 6); }
            for (int i = 0; i < px.Length; i += 4)
            {
                double gris = px[i] * 0.114 + px[i + 1] * 0.587 + px[i + 2] * 0.299;
                for (int c = 0; c < 3; c++) px[i + c] = (byte)Math.Max(0, Math.Min(255, gris + (px[i + c] - gris) * 1.5));
            }
            var r = BitmapSource.Create(n, m, 96, 96, PixelFormats.Bgr32, null, px, n * 4);
            r.Freeze();
            return r;
        }

        static byte[] Suavizar(byte[] a, int n, int m, int dx, int dy, int radio)
        {
            var r = new byte[a.Length];
            for (int y = 0; y < m; y++)
                for (int x = 0; x < n; x++)
                    for (int c = 0; c < 3; c++)
                    {
                        int s = 0;
                        for (int j = -radio; j <= radio; j++)
                            s += a[(Math.Max(0, Math.Min(m - 1, y + j * dy)) * n + Math.Max(0, Math.Min(n - 1, x + j * dx))) * 4 + c];
                        r[(y * n + x) * 4 + c] = (byte)(s / (2 * radio + 1));
                    }
            return r;
        }

        const string Xaml = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <SolidColorBrush x:Key='Suave' Color='#1EFFFFFF'/>
  <SolidColorBrush x:Key='Marcado' Color='#34FFFFFF'/>
  <Style x:Key='Buscador' TargetType='TextBox'>
    <Setter Property='FontSize' Value='17'/><Setter Property='VerticalAlignment' Value='Center'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='TextBox'><ScrollViewer x:Name='PART_ContentHost' Background='Transparent'/></ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='App' TargetType='Button'>
    <Setter Property='Foreground' Value='{Binding Foreground, RelativeSource={RelativeSource AncestorType=Window}}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
      <Border x:Name='b' Background='Transparent' CornerRadius='16' Margin='2'><ContentPresenter/></Border>
      <ControlTemplate.Triggers>
        <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource Suave}'/></Trigger>
        <Trigger Property='Tag' Value='si'><Setter TargetName='b' Property='Background' Value='{DynamicResource Marcado}'/></Trigger>
        <Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.6'/></Trigger>
      </ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='Linea' TargetType='Button'>
    <Setter Property='Foreground' Value='{Binding Foreground, RelativeSource={RelativeSource AncestorType=Window}}'/><Setter Property='FontSize' Value='13.5'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
      <Border x:Name='b' Background='Transparent' CornerRadius='10' Padding='12,9'><ContentPresenter/></Border>
      <ControlTemplate.Triggers>
        <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource Suave}'/></Trigger>
        <Trigger Property='Tag' Value='si'><Setter TargetName='b' Property='Background' Value='{DynamicResource Marcado}'/></Trigger>
      </ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='Redondo' TargetType='Button'>
    <Setter Property='Foreground' Value='{Binding Foreground, RelativeSource={RelativeSource AncestorType=Window}}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
      <Border x:Name='b' Background='{DynamicResource Suave}' CornerRadius='14'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
      <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource Marcado}'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='Menu' TargetType='ContextMenu'>
    <Setter Property='HasDropShadow' Value='False'/><Setter Property='FontSize' Value='13.5'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ContextMenu'>
      <Border Background='{TemplateBinding Background}' CornerRadius='12' Padding='6' Margin='0,6,0,0' BorderBrush='#30808080' BorderThickness='1' MinWidth='190'><ItemsPresenter/></Border>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='Opcion' TargetType='MenuItem'>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='MenuItem'>
      <Border x:Name='b' Background='Transparent' CornerRadius='7' Padding='11,7'><ContentPresenter ContentSource='Header'/></Border>
      <ControlTemplate.Triggers><Trigger Property='IsHighlighted' Value='True'><Setter TargetName='b' Property='Background' Value='#30808080'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='Raya' TargetType='Separator'>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Separator'><Rectangle Height='1' Fill='#30808080' Margin='10,5'/></ControlTemplate></Setter.Value></Setter>
  </Style>
</ResourceDictionary>";
    }
}
