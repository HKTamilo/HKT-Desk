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
        class App { public string Nombre, Clave, Id; public BitmapSource Icono; public bool Extra; }

        const double Ancho = 744, Alto = 572, Aire = 44;
        const int Columnas = 7;

        [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, IntPtr p);
        [DllImport("user32")] static extern bool AttachThreadInput(uint a, uint b, bool si);
        [DllImport("kernel32")] static extern uint GetCurrentThreadId();
        [DllImport("user32")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32")] static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32")] static extern bool LockWorkStation();

        readonly TextBox buscar = new TextBox();
        readonly TextBlock pista = new TextBlock { Text = "Buscar", IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, FontSize = 17, Margin = new Thickness(2, 0, 0, 0) };
        readonly StackPanel lista = new StackPanel();
        readonly ScrollViewer rollo;
        readonly ImageBrush detras = new ImageBrush { Stretch = Stretch.Fill };
        readonly Border tinte = new Border { CornerRadius = new CornerRadius(26) };
        readonly Border filo = new Border { CornerRadius = new CornerRadius(26), BorderThickness = new Thickness(1), IsHitTestVisible = false };
        readonly Border caja = new Border { CornerRadius = new CornerRadius(14), Height = 44, Padding = new Thickness(14, 0, 14, 0) };
        readonly ScaleTransform escala = new ScaleTransform(1, 1);
        readonly Grid raiz;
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
            Width = Ancho + 2 * Aire; Height = Alto + 2 * Aire; Left = Top = -9000;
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
            raiz.Children.Add(new Border { CornerRadius = new CornerRadius(26), Background = Brushes.Black, Effect = new DropShadowEffect { BlurRadius = 40, ShadowDepth = 10, Direction = 270, Opacity = 0.45 } });
            raiz.Children.Add(new Border { CornerRadius = new CornerRadius(26), Background = detras });
            tinte.Child = cuerpo; raiz.Children.Add(tinte); raiz.Children.Add(filo);
            Content = raiz;

            buscar.TextChanged += delegate { pista.Visibility = buscar.Text == "" ? Visibility.Visible : Visibility.Hidden; Pintar(); };
            PreviewKeyDown += AlTeclear;
            Deactivated += delegate { Cerrar(); };
            h = new WindowInteropHelper(this).EnsureHandle();
            SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x80); // fuera de Alt+Tab
            Cargar();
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

        void Cargar()
        {
            if (cargando) return;
            cargando = true;
            var t = new Thread(() =>
            {
                var l = new List<App>();
                try
                {
                    dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                    foreach (dynamic i in sh.NameSpace("shell:AppsFolder").Items())
                    {
                        string n = i.Name, id = i.Path;
                        l.Add(new App { Nombre = n, Clave = Plano(n), Id = id, Extra = EsExtra(n, id) });
                    }
                    var previas = apps;
                    l = l.OrderBy(x => x.Nombre, StringComparer.CurrentCultureIgnoreCase).ToList();
                    var antes = previas.GroupBy(x => x.Id + "|" + x.Nombre).ToDictionary(x => x.Key, x => x.First());
                    var nombres = l;
                    if (antes.Count == 0) Dispatcher.BeginInvoke(new Action(() => { apps = nombres; if (abierto) Pintar(); })); // los iconos tardan unos segundos la primera vez
                    foreach (var x in l)
                    {
                        App v;
                        x.Icono = antes.TryGetValue(x.Id + "|" + x.Nombre, out v) && v.Icono != null ? v.Icono : Iconos.DeApp(x.Id, 96);
                    }
                }
                catch (Exception) { l = null; } // se queda la lista anterior y se reintenta al abrir
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    cargando = false;
                    if (l == null) return;
                    cargadas = DateTime.Now;
                    bool igual = l.Count == apps.Count && l.Zip(apps, (a, b) => a.Id == b.Id && a.Nombre == b.Nombre).All(x => x);
                    if (igual && l != apps) return;
                    apps = l;
                    Pintar();
                }));
            }) { IsBackground = true };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        void Pintar()
        {
            lista.Children.Clear(); celdas.Clear(); elegida = -1;
            string q = Plano(buscar.Text.Trim());
            if (q == "")
            {
                var usos = Datos.A.InicioUsos;
                var mas = apps.Where(x => usos.ContainsKey(x.Id)).OrderByDescending(x => usos[x.Id]).Take(Columnas).ToList();
                if (mas.Count > 0) { Titulo("Más usadas"); Grupo(mas); Titulo("Todas"); }
                Grupo(apps.Where(x => !x.Extra));
            }
            else
            {
                var r = apps.Where(x => x.Clave.Contains(q))
                    .OrderBy(x => x.Extra).ThenBy(x => x.Clave.StartsWith(q) ? 0 : x.Clave.Contains(" " + q) ? 1 : 2).ThenBy(x => x.Clave).Take(Columnas * 6).ToList();
                Grupo(r);
                string texto = buscar.Text.Trim();
                var b = new Button { Style = (Style)Resources["Linea"], Content = "Buscar “" + texto + "” en archivos", Focusable = false, Margin = new Thickness(0, 8, 0, 8) };
                b.Click += delegate { Lanzar("search-ms:query=" + Uri.EscapeDataString(texto)); };
                lista.Children.Add(b); celdas.Add(b);
                Elegir(0);
            }
            rollo.ScrollToTop();
        }

        void Titulo(string s)
        {
            lista.Children.Add(new TextBlock { Text = s, FontSize = 13, FontWeight = FontWeights.SemiBold, Opacity = 0.6, Margin = new Thickness(12, 8, 0, 4) });
        }

        void Grupo(IEnumerable<App> l)
        {
            var w = new WrapPanel { ItemWidth = 100, ItemHeight = 112 };
            foreach (var x in l)
            {
                var una = x;
                var s = new StackPanel();
                var img = new Image { Source = x.Icono, Width = 52, Height = 52, Margin = new Thickness(0, 10, 0, 7), RenderTransformOrigin = new Point(0.5, 0.9), RenderTransform = new ScaleTransform(1, 1) };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                s.Children.Add(img);
                s.Children.Add(new TextBlock { Text = x.Nombre, FontSize = 12, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, LineHeight = 15, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, MaxHeight = 30, Margin = new Thickness(5, 0, 5, 0) });
                var b = new Button { Style = (Style)Resources["App"], Content = s, Focusable = false, ToolTip = x.Nombre };
                AutomationProperties.SetName(b, x.Nombre);
                b.Click += delegate { Abrir(una); };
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

        void Opciones()
        {
            var m = new ContextMenu { Style = (Style)Resources["Menu"], PlacementTarget = energia, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, Background = Fondo(true), Foreground = Foreground };
            Action<string, Action> op = (t, f) =>
            {
                var i = new MenuItem { Header = t, Style = (Style)Resources["Opcion"] };
                i.Click += delegate { Cerrar(); f(); };
                m.Items.Add(i);
            };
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
        static bool Claro { get { return Reg.Entero(Reg.Tema, "SystemUsesLightTheme", 1) == 1; } }

        static Brush Fondo(bool solido)
        {
            var c = Claro ? Color.FromRgb(0xF6, 0xF6, 0xF8) : Color.FromRgb(0x1E, 0x1E, 0x22);
            c.A = solido ? (byte)0xF6 : Claro ? (byte)0xA8 : (byte)0x94;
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

        public void Alternar() { if (abierto) Cerrar(); else Mostrar(); }

        void Mostrar()
        {
            abierto = true;
            if ((DateTime.Now - cargadas).TotalSeconds > 60) Cargar();
            var a = WF.Screen.FromPoint(WF.Cursor.Position).WorkingArea;
            Left = (a.Left + a.Width / 2.0) / k - Width / 2;
            Top = (a.Top + a.Height / 2.0) / k - Height / 2;
            detras.ImageSource = Borroso((int)((Left + Aire) * k), (int)((Top + Aire) * k), (int)(Ancho * k), (int)(Alto * k));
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
