using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using WF = System.Windows.Forms;

namespace HKTDesk
{
    /// La ventana de ajustes: barra lateral de vidrio, grupos de opciones y controles.
    partial class Principal
    {
        [StructLayout(LayoutKind.Sequential)] struct Bordes { public int L, R, T, B; }
        [DllImport("dwmapi")] static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref Bordes m);

        class Seccion { public int Id; public string Nombre, Glifo, Color; }

        // El orden es el de la barra lateral; el Id es el de la página.
        static readonly Seccion[] Secciones =
        {
            new Seccion { Id = 0, Nombre = "Estilos", Glifo = "\uE790", Color = "AF52DE" },
            new Seccion { Id = 7, Nombre = "Perfiles", Glifo = "\uE8F1", Color = "5856D6" },
            null,
            new Seccion { Id = 1, Nombre = "Barra de tareas", Glifo = "\uE90E", Color = "007AFF" },
            new Seccion { Id = 8, Nombre = "Inicio", Glifo = "\uE71D", Color = "28A745" },
            new Seccion { Id = 4, Nombre = "Ventanas", Glifo = "\uE737", Color = "1D9BD1" },
            new Seccion { Id = 10, Nombre = "Explorador", Glifo = "\uEC50", Color = "E0A100" },
            new Seccion { Id = 6, Nombre = "Widgets", Glifo = "\uECA5", Color = "FF2D55" },
            null,
            new Seccion { Id = 2, Nombre = "Tema y color", Glifo = "\uE793", Color = "48484A" },
            new Seccion { Id = 5, Nombre = "Fondo", Glifo = "\uEB9F", Color = "2C9FB5" },
            new Seccion { Id = 3, Nombre = "Iconos", Glifo = "\uE8A9", Color = "F08A00" },
            null,
            new Seccion { Id = 9, Nombre = "General", Glifo = "\uE713", Color = "8E8E93" }
        };

        static readonly FontFamily Glifos = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");

        Grid raiz;              // todo; encima van el aviso y los diálogos
        ListBox menu, hallazgos;
        ContentControl pagina;
        ScrollViewer rollo;
        TextBlock cabecera, aviso;
        Border pildora;
        TextBox buscador;
        int actual;
        bool claro, armando;
        readonly DispatcherTimer finAviso = new DispatcherTimer();

        Brush Pincel(string clave) { return (Brush)Resources[clave]; }

        internal static bool? TemaFijo; // para las capturas del README
        static bool WindowsClaro { get { return TemaFijo ?? (Reg.Entero(Reg.Tema, "AppsUseLightTheme", 1) == 1); } }

        /// Construye la ventana con los colores del tema. Se repite al pasar de claro a oscuro.
        void Armar()
        {
            armando = true; hojaAbierta = false;
            claro = WindowsClaro;
            Resources = (ResourceDictionary)XamlReader.Parse(Estilos.Para(claro, Widget.Animar));
            Foreground = Pincel("Texto");
            raiz = new Grid { Background = Brushes.Transparent };
            raiz.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(232) });
            raiz.ColumnDefinitions.Add(new ColumnDefinition());

            var lado = new DockPanel { Margin = new Thickness(10, 0, 10, 10) };
            var arriba = new StackPanel();
            DockPanel.SetDock(arriba, Dock.Top);
            arriba.Children.Add(Rotulo());
            buscador = new TextBox { Style = (Style)Resources["Buscador"], Tag = "Buscar", Margin = new Thickness(0, 0, 0, 10) };
            AutomationProperties.SetName(buscador, "Buscar una opción");
            WindowChrome.SetIsHitTestVisibleInChrome(buscador, true);
            buscador.TextChanged += delegate { Buscar(); };
            buscador.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape && buscador.Text != "") { buscador.Text = ""; e.Handled = true; }
                else if (e.Key == Key.Down && hallazgos.Items.Count > 0) { ((ListBoxItem)hallazgos.Items[0]).Focus(); e.Handled = true; }
                else if (e.Key == Key.Enter && hallazgos.Items.Count > 0) { hallazgos.SelectedIndex = 0; e.Handled = true; }
            };
            arriba.Children.Add(buscador);
            lado.Children.Add(arriba);

            menu = new ListBox();
            foreach (var s in Secciones)
            {
                if (s == null) { menu.Items.Add(new ListBoxItem { Height = 12, IsEnabled = false, Focusable = false, Template = new ControlTemplate(typeof(ListBoxItem)) }); continue; }
                var fila = new StackPanel { Orientation = Orientation.Horizontal };
                fila.Children.Add(Ficha(s.Glifo, s.Color, 22));
                fila.Children.Add(new TextBlock { Text = s.Nombre, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, 0, 0) });
                var i = new ListBoxItem { Content = fila, Tag = s.Id };
                AutomationProperties.SetName(i, s.Nombre);
                menu.Items.Add(i);
            }
            menu.SelectionChanged += delegate { var i = menu.SelectedItem as ListBoxItem; if (i != null && !armando && (int)i.Tag != actual) Ir((int)i.Tag); };
            hallazgos = new ListBox { Visibility = Visibility.Collapsed };
            hallazgos.SelectionChanged += delegate { var i = hallazgos.SelectedItem as ListBoxItem; if (i != null && i.Tag is Hallazgo) Llevar((Hallazgo)i.Tag); };
            var pila = new Grid();
            pila.Children.Add(menu); pila.Children.Add(hallazgos);
            lado.Children.Add(pila);
            raiz.Children.Add(new Border { Child = lado, Background = Pincel("Lateral"), BorderBrush = Pincel("Separador"), BorderThickness = new Thickness(0, 0, 1, 0) });

            var cuerpo = new Grid { Background = Pincel("Fondo") };
            cuerpo.RowDefinitions.Add(new RowDefinition { Height = new GridLength(52) });
            cuerpo.RowDefinitions.Add(new RowDefinition());
            cabecera = new TextBlock { FontSize = 16, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(28, 0, 0, 0) };
            cuerpo.Children.Add(cabecera);
            pagina = new ContentControl { Focusable = false, Margin = new Thickness(28, 4, 20, 56) };
            rollo = new ScrollViewer { Content = pagina, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
            Grid.SetRow(rollo, 1);
            cuerpo.Children.Add(rollo);
            // El contenido se desvanece bajo el título en vez de cortarse con una línea.
            var velo = new Border { Height = 14, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false, Margin = new Thickness(0, 0, 14, 0), Opacity = 0 };
            var f = ((SolidColorBrush)Pincel("Fondo")).Color;
            velo.Background = new LinearGradientBrush(f, Color.FromArgb(0, f.R, f.G, f.B), 90);
            Grid.SetRow(velo, 1);
            rollo.ScrollChanged += delegate { velo.Opacity = Math.Min(1, rollo.VerticalOffset / 12); };
            cuerpo.Children.Add(velo);
            Grid.SetColumn(cuerpo, 1);
            raiz.Children.Add(cuerpo);

            var control = Control();
            Grid.SetColumn(control, 1);
            raiz.Children.Add(control);

            aviso = new TextBlock { FontSize = 13, TextWrapping = TextWrapping.Wrap, MaxWidth = 460 };
            pildora = new Border
            {
                Child = aviso, Background = Pincel("Flotante"), BorderBrush = Pincel("Separador"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(17), Padding = new Thickness(16, 8, 16, 9),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(20, 0, 20, 18), Opacity = 0, IsHitTestVisible = false,
                Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 5, Direction = 270, Opacity = claro ? 0.18 : 0.5 }
            };
            Grid.SetColumn(pildora, 1);
            raiz.Children.Add(pildora);
            Content = raiz;
            Encajar();
            armando = false;
        }

        void Vestir()
        {
            if (claro != WindowsClaro) { Armar(); Fondo(); Ir(actual); }
        }

        /// Vidrio de Windows detrás de la barra lateral.
        void Fondo()
        {
            IntPtr h = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(h).CompositionTarget.BackgroundColor = Colors.Transparent;
            int oscuro = claro ? 0 : 1, redonda = 2, acrilico = 3, sin = -1;
            DwmSetWindowAttribute(h, 20, ref oscuro, 4);
            DwmSetWindowAttribute(h, 33, ref redonda, 4);
            DwmSetWindowAttribute(h, 35, ref sin, 4);
            var m = new Bordes { L = -1, R = -1, T = -1, B = -1 };
            DwmExtendFrameIntoClientArea(h, ref m);
            // En versiones de Windows 11 sin este fondo, la barra lateral queda lisa.
            if (DwmSetWindowAttribute(h, 38, ref acrilico, 4) != 0) Background = Pincel("Fondo");
        }

        /// Maximizada, Windows deja la ventana unos píxeles fuera de la pantalla.
        void Encajar()
        {
            if (raiz != null) raiz.Margin = new Thickness(WindowState == WindowState.Maximized ? 8 : 0);
            if (ampliar == null) return;
            ampliar.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
            AutomationProperties.SetName(ampliar, WindowState == WindowState.Maximized ? "Restaurar" : "Maximizar");
        }

        UIElement Rotulo()
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal, Height = 46, Margin = new Thickness(9, 0, 0, 0) };
            p.Children.Add(Logo(18, new Thickness(0)));
            p.Children.Add(new TextBlock { Text = "HKT Desk", FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, 0, 1) });
            return p;
        }

        /// Minimizar, maximizar y cerrar, con el tamaño y el lugar de Windows 11.
        UIElement Control()
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
            Func<string, string, string, Action, Button> b = (nombre, glifo, estilo, f) =>
            {
                var x = new Button { Style = (Style)Resources[estilo], Content = glifo };
                AutomationProperties.SetName(x, nombre);
                WindowChrome.SetIsHitTestVisibleInChrome(x, true);
                x.Click += delegate { f(); };
                p.Children.Add(x);
                return x;
            };
            b("Minimizar", "\uE921", "Control", () => WindowState = WindowState.Minimized).ToolTip = "Minimizar";
            ampliar = b("Maximizar", "\uE922", "Control", Ampliar);
            b("Cerrar", "\uE8BB", "ControlCerrar", Close).ToolTip = "Cerrar";
            return p;
        }

        Button ampliar;
        void Ampliar() { WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; }

        [StructLayout(LayoutKind.Sequential)] struct Seguimiento { public int Tam, Que; public IntPtr H; public int Espera; }
        [DllImport("user32")] static extern bool TrackMouseEvent(ref Seguimiento s);

        /// Le dice a Windows cuál es el botón de maximizar. Así, al pasar el mouse, ofrece los diseños para acomodar ventanas.
        IntPtr Botones(IntPtr h, int m, IntPtr w, IntPtr l, ref bool listo)
        {
            const int Maximo = 9; // HTMAXBUTTON
            if (ampliar == null) return IntPtr.Zero;
            if (m == 0x84) // WM_NCHITTEST
            {
                if (!ampliar.IsEnabled || !ampliar.IsVisible) return IntPtr.Zero;
                int xy = unchecked((int)l.ToInt64());
                var p = ampliar.PointFromScreen(new Point((short)(xy & 0xFFFF), (short)(xy >> 16)));
                double borde = WindowState == WindowState.Maximized ? -8 : 6; // arriba queda sitio para cambiar el tamaño
                if (p.X < 0 || p.X >= ampliar.ActualWidth || p.Y < borde || p.Y >= ampliar.ActualHeight) return IntPtr.Zero;
                listo = true;
                return new IntPtr(Maximo);
            }
            if (m == 0xA0) // WM_NCMOUSEMOVE
            {
                bool si = w.ToInt32() == Maximo;
                if (si && ampliar.Tag == null)
                {
                    var s = new Seguimiento { Tam = Marshal.SizeOf(typeof(Seguimiento)), Que = 0x12, H = h }; // avisar al salir
                    TrackMouseEvent(ref s);
                    ampliar.Tag = "sobre";
                }
                else if (!si) ampliar.Tag = null;
            }
            else if (m == 0x2A2 || m == 0x200) ampliar.Tag = null;
            else if (m == 0xA1 && w.ToInt32() == Maximo) { ampliar.Tag = "abajo"; listo = true; }
            else if (m == 0xA2 && w.ToInt32() == Maximo)
            {
                bool si = (string)ampliar.Tag == "abajo";
                ampliar.Tag = null; listo = true;
                if (si) Ampliar();
            }
            return IntPtr.Zero;
        }

        static Border Ficha(string glifo, string color, double lado)
        {
            var c = Widget.Rgb(color);
            Func<double, Color> k = x => Color.FromRgb((byte)Math.Min(255, c.R * x + (x > 1 ? 14 : 0)), (byte)Math.Min(255, c.G * x + (x > 1 ? 14 : 0)), (byte)Math.Min(255, c.B * x + (x > 1 ? 14 : 0)));
            return new Border
            {
                Width = lado, Height = lado, CornerRadius = new CornerRadius(lado * 0.26), Background = new LinearGradientBrush(k(1.1), k(0.92), 90),
                Child = new TextBlock { Text = glifo, FontFamily = Glifos, FontSize = lado * 0.6, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            };
        }

        // ---------- buscador de opciones ----------
        class Hallazgo { public int Id; public string Nombre, Texto; }
        List<Hallazgo> indice;
        int indexando = -1;
        string destacar;
        FrameworkElement destacada;

        /// Recorre las páginas una vez y anota sus opciones.
        void Indexar()
        {
            indice = new List<Hallazgo>();
            foreach (var s in Secciones.Where(x => x != null))
            {
                indice.Add(new Hallazgo { Id = s.Id, Nombre = null, Texto = Llano(s.Nombre) });
                indexando = s.Id;
                try { Crear(s.Id); } finally { indexando = -1; }
            }
        }

        static string Llano(string s)
        {
            return new string(s.Normalize(System.Text.NormalizationForm.FormD).Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray()).ToLowerInvariant();
        }

        void Buscar()
        {
            string q = Llano(buscador.Text.Trim());
            bool si = q != "";
            menu.Visibility = si ? Visibility.Collapsed : Visibility.Visible;
            hallazgos.Visibility = si ? Visibility.Visible : Visibility.Collapsed;
            hallazgos.Items.Clear();
            if (!si) { indice = null; return; } // las opciones cambian según lo elegido
            if (indice == null) Indexar();
            foreach (var x in indice.Where(x => x.Texto.Contains(q)).OrderBy(x => x.Texto.StartsWith(q) ? 0 : 1).Take(9))
            {
                var s = Secciones.First(y => y != null && y.Id == x.Id);
                var t = new StackPanel { Margin = new Thickness(9, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                t.Children.Add(new TextBlock { Text = x.Nombre ?? s.Nombre, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 154 });
                if (x.Nombre != null) t.Children.Add(new TextBlock { Text = s.Nombre, FontSize = 11, Opacity = 0.65 });
                var f = new StackPanel { Orientation = Orientation.Horizontal };
                f.Children.Add(Ficha(s.Glifo, s.Color, 22)); f.Children.Add(t);
                var i = new ListBoxItem { Content = f, Tag = x };
                AutomationProperties.SetName(i, (x.Nombre ?? s.Nombre) + ", en " + s.Nombre);
                hallazgos.Items.Add(i);
            }
            if (hallazgos.Items.Count == 0) hallazgos.Items.Add(new ListBoxItem { Content = "Sin resultados", IsEnabled = false, Opacity = 0.6 });
        }

        void Llevar(Hallazgo x)
        {
            destacar = x.Nombre; destacada = null;
            Ir(x.Id);
            var e = destacada;
            destacar = null; destacada = null;
            if (e == null) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                e.BringIntoView();
                var c = ((SolidColorBrush)Pincel("Acento")).Color; c.A = 0x40;
                var b = new SolidColorBrush(c);
                ((Border)e).Background = b;
                b.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(Color.FromArgb(0, c.R, c.G, c.B), TimeSpan.FromMilliseconds(900)) { BeginTime = TimeSpan.FromMilliseconds(600) });
            }), DispatcherPriority.Loaded);
        }

        // ---------- piezas ----------
        StackPanel Pagina(string bajada)
        {
            var p = new StackPanel { Width = 620, HorizontalAlignment = HorizontalAlignment.Left };
            if (bajada != null) p.Children.Add(new TextBlock { Text = bajada, Foreground = Pincel("Tenue"), FontSize = 13, LineHeight = 18, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 0, 0, 16) });
            return p;
        }

        /// Empieza un grupo nuevo, con título si hace falta.
        void Grupo(Panel p, string titulo)
        {
            if (titulo != null) p.Children.Add(new TextBlock { Text = titulo, FontWeight = FontWeights.SemiBold, FontSize = 13, Margin = new Thickness(2, 4, 0, 7) });
            p.Children.Add(new Border { Style = (Style)Resources["Grupo"], Child = new StackPanel() });
        }

        Border Agregar(Panel p, string nombre, UIElement contenido)
        {
            var g = p.Children.Count > 0 ? p.Children[p.Children.Count - 1] as Border : null;
            if (g == null || !(g.Child is StackPanel) || g.Style != Resources["Grupo"]) { Grupo(p, null); g = (Border)p.Children[p.Children.Count - 1]; }
            var filas = (StackPanel)g.Child;
            if (filas.Children.Count > 0) filas.Children.Add(new Border { Height = 1, Background = Pincel("Separador"), Margin = new Thickness(14, 0, 14, 0), SnapsToDevicePixels = true });
            var f = new Border { Child = contenido, Padding = new Thickness(14, 8, 14, 8), CornerRadius = new CornerRadius(10) };
            filas.Children.Add(f);
            if (nombre != null && indexando >= 0) indice.Add(new Hallazgo { Id = indexando, Nombre = nombre, Texto = Llano(nombre) });
            if (nombre != null && nombre == destacar && destacada == null) destacada = f;
            return f;
        }

        void Fila(Panel p, string nombre, string detalle, UIElement control)
        {
            var g = new Grid { MinHeight = 28 };
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 20, 0) };
            t.Children.Add(new TextBlock { Text = nombre });
            if (detalle != null) t.Children.Add(new TextBlock { Text = detalle, FontSize = 12, LineHeight = 16, Foreground = Pincel("Tenue"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 1) });
            g.Children.Add(t);
            if (control != null)
            {
                Grid.SetColumn(control, 1);
                g.Children.Add(control);
                AutomationProperties.SetName(control, nombre);
            }
            Agregar(p, nombre, g);
        }

        Button Boton(string s, Action f)
        {
            var b = new Button { Content = s, VerticalAlignment = VerticalAlignment.Center };
            b.Click += delegate { f(); };
            return b;
        }

        CheckBox Interruptor(bool v, Action<bool> f)
        {
            var c = new CheckBox { IsChecked = v, VerticalAlignment = VerticalAlignment.Center };
            c.Checked += delegate { f(true); };
            c.Unchecked += delegate { f(false); };
            return c;
        }

        /// Con pocas opciones cortas muestra todas a la vista; con más, un menú.
        FrameworkElement Lista(string[] op, int sel, Action<int> f)
        {
            if (op.Length <= 3 && op.Sum(x => x.Length) <= 30) return Segmentos(op, sel, f);
            var c = new ComboBox { MinWidth = 150, VerticalAlignment = VerticalAlignment.Center };
            foreach (var o in op) c.Items.Add(o);
            c.SelectedIndex = sel;
            c.SelectionChanged += delegate { f(c.SelectedIndex); };
            return c;
        }

        FrameworkElement Segmentos(string[] op, int sel, Action<int> f)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal };
            string grupo = Guid.NewGuid().ToString("N");
            for (int k = 0; k < op.Length; k++)
            {
                int i = k;
                var r = new RadioButton { Content = op[k], GroupName = grupo, IsChecked = k == sel, Style = (Style)Resources["Segmento"] };
                r.Checked += delegate { f(i); };
                p.Children.Add(r);
            }
            return new Border { Child = p, Background = Pincel("Riel"), CornerRadius = new CornerRadius(7), Padding = new Thickness(2), VerticalAlignment = VerticalAlignment.Center };
        }

        UIElement Deslizador(double min, double max, double v, string unidad, Action<int> f)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var t = new TextBlock { Width = 54, TextAlignment = TextAlignment.Right, Text = (int)v + unidad, Foreground = Pincel("Tenue"), VerticalAlignment = VerticalAlignment.Center };
            var s = new Slider { Minimum = min, Maximum = max, Value = v, Width = 210, IsSnapToTickEnabled = true, TickFrequency = 1, IsMoveToPointEnabled = true, VerticalAlignment = VerticalAlignment.Center };
            s.ValueChanged += delegate { t.Text = (int)s.Value + unidad; f((int)s.Value); };
            p.Children.Add(s); p.Children.Add(t);
            return p;
        }

        static readonly string[] Paleta = { "0F1115", "FFFFFF", "007AFF", "00A3A3", "34C759", "FFB300", "E4572E", "FF2D55", "AF52DE" };

        UIElement Colores(string actual, bool conDefecto, Action<string> f, string[] paleta = null)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var muestras = new List<Button>();
            Action<string> marcar = c => { foreach (var b in muestras) b.BorderBrush = (string)b.Tag == c ? Pincel("Acento") : Brushes.Transparent; };
            var hex = new TextBox { Text = actual, Width = 76, MaxLength = 7, Margin = new Thickness(8, 0, 0, 0) };
            AutomationProperties.SetName(hex, "Código del color");
            Action<string> elegir = c => { hex.Text = c; marcar(c); f(c); };
            foreach (var c in paleta ?? Paleta)
            {
                string color = c;
                var b = new Button { Style = (Style)Resources["Muestra"], Background = new SolidColorBrush(Widget.Rgb(c)), Tag = c, ToolTip = "#" + c };
                AutomationProperties.SetName(b, "Color " + c);
                b.Click += delegate { elegir(color); };
                muestras.Add(b); p.Children.Add(b);
            }
            hex.KeyDown += (s, e) =>
            {
                if (e.Key != Key.Enter) return;
                string t = hex.Text.Trim().TrimStart('#').ToUpperInvariant();
                if (t.Length == 6 && t.All(Uri.IsHexDigit)) elegir(t); else Aviso("Escribe el color con 6 dígitos, por ejemplo 1E90FF.", true);
            };
            p.Children.Add(hex);
            var otro = Boton("Más…", () =>
            {
                using (var d = new WF.ColorDialog { FullOpen = true })
                    if (d.ShowDialog() == WF.DialogResult.OK) elegir((d.Color.ToArgb() & 0xFFFFFF).ToString("X6"));
            });
            otro.Margin = new Thickness(6, 0, 0, 0);
            p.Children.Add(otro);
            if (conDefecto)
            {
                var q = Boton("Quitar", () => elegir(""));
                q.Margin = new Thickness(6, 0, 0, 0);
                p.Children.Add(q);
            }
            marcar(actual);
            return p;
        }

        // Un selector de color no cabe al lado del texto: va debajo.
        void FilaColor(Panel p, string nombre, string actual, bool conDefecto, Action<string> f, string[] paleta = null)
        {
            var s = new StackPanel { Margin = new Thickness(0, 2, 0, 2) };
            s.Children.Add(new TextBlock { Text = nombre, Margin = new Thickness(0, 0, 0, 7) });
            s.Children.Add(Colores(actual, conDefecto, f, paleta));
            Agregar(p, nombre, s);
        }

        // ---------- navegación ----------
        UIElement Crear(int i)
        {
            Func<UIElement>[] f = { PaginaEstilos, PaginaBarra, PaginaTema, PaginaIconos, PaginaVentanas, PaginaFondo, PaginaWidgets, PaginaPerfiles, PaginaInicio, PaginaGeneral, PaginaExplorador };
            return f[i]();
        }

        int ultima = -1;
        void Ir(int i)
        {
            actual = i;
            pagina.Content = Crear(i);
            cabecera.Text = Secciones.First(s => s != null && s.Id == i).Nombre;
            menu.SelectedItem = menu.Items.Cast<ListBoxItem>().First(x => x.Tag is int && (int)x.Tag == i);
            if (i == ultima) return;
            ultima = i;
            rollo.ScrollToTop();
            if (!Widget.Animar) return;
            var t = new TranslateTransform();
            pagina.RenderTransform = t;
            pagina.BeginAnimation(OpacityProperty, Widget.Curva(0, 1, 180));
            t.BeginAnimation(TranslateTransform.YProperty, Widget.Curva(8, 0, 240));
        }

        // ---------- avisos y diálogos ----------
        public void Aviso(string s, bool error)
        {
            if (string.IsNullOrEmpty(s) || indexando >= 0) return;
            aviso.Text = s;
            aviso.Foreground = Pincel(error ? "Error" : "Texto");
            int ms = Widget.Animar ? 200 : 1;
            var t = new TranslateTransform();
            bool visible = pildora.Opacity > 0.5;
            pildora.RenderTransform = t;
            pildora.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(ms)));
            if (!visible && Widget.Animar) t.BeginAnimation(TranslateTransform.YProperty, Widget.Curva(14, 0, 260));
            finAviso.Stop();
            finAviso.Interval = TimeSpan.FromSeconds(error ? 8 : 3);
            finAviso.Start();
        }

        /// Hoja de confirmación dentro de la ventana, solo para lo que no se deshace fácil.
        void Preguntar(string titulo, string texto, string accion, Action f) { Hoja(titulo, texto, accion, null, null, null, f); }

        bool hojaAbierta;

        /// Diálogo sobre la ventana. Con campos, revisar devuelve qué falta corregir, o null si está bien.
        void Hoja(string titulo, string texto, string accion, UIElement[] campos, TextBox primero, Func<string> revisar, Action f)
        {
            if (hojaAbierta) return;
            hojaAbierta = true;
            var velo = new Grid { Background = new SolidColorBrush(Color.FromArgb(claro ? (byte)0x40 : (byte)0x80, 0, 0, 0)) };
            Grid.SetColumnSpan(velo, 2);
            pildora.BeginAnimation(OpacityProperty, null);
            var fondo = raiz.Children.Cast<UIElement>().ToList();
            Action cerrar = () => { hojaAbierta = false; raiz.Children.Remove(velo); foreach (var x in fondo) x.IsEnabled = true; };
            var s = new StackPanel { Width = 260 };
            s.Children.Add(Logo(56, new Thickness(0, 0, 0, 12)));
            s.Children.Add(new TextBlock { Text = titulo, FontWeight = FontWeights.SemiBold, FontSize = 14.5, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap });
            s.Children.Add(new TextBlock { Text = texto, FontSize = 12.5, LineHeight = 17, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 16) });
            var error = new TextBlock { FontSize = 12, Foreground = Pincel("Error"), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10), Visibility = Visibility.Collapsed };
            if (campos != null) foreach (var x in campos) s.Children.Add(x);
            s.Children.Add(error);
            var g = new UniformGrid { Columns = 2 };
            var no = Boton("Cancelar", cerrar); no.IsCancel = true; no.Margin = new Thickness(0, 0, 4, 0); no.Padding = new Thickness(8, 7, 8, 8);
            var si = Boton(accion, () =>
            {
                string e = revisar == null ? null : revisar();
                if (e != null) { error.Text = e; error.Visibility = Visibility.Visible; return; }
                cerrar(); f();
            });
            si.IsDefault = campos != null; si.Style = (Style)Resources["Principal"]; si.Margin = new Thickness(4, 0, 0, 0); si.Padding = new Thickness(8, 7, 8, 8);
            g.Children.Add(no); g.Children.Add(si);
            s.Children.Add(g);
            var hoja = new Border
            {
                Child = s, Background = Pincel("Flotante"), BorderBrush = Pincel("Separador"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Padding = new Thickness(20),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, RenderTransformOrigin = new Point(0.5, 0.5),
                Effect = new DropShadowEffect { BlurRadius = 40, ShadowDepth = 12, Direction = 270, Opacity = 0.4 }
            };
            velo.Children.Add(hoja);
            KeyboardNavigation.SetTabNavigation(velo, KeyboardNavigationMode.Cycle);
            foreach (var x in fondo) x.IsEnabled = false;
            raiz.Children.Add(velo);
            if (Widget.Animar)
            {
                var z = new ScaleTransform();
                hoja.RenderTransform = z;
                velo.BeginAnimation(OpacityProperty, Widget.Curva(0, 1, 140));
                z.BeginAnimation(ScaleTransform.ScaleXProperty, Widget.Curva(0.94, 1, 220)); z.BeginAnimation(ScaleTransform.ScaleYProperty, Widget.Curva(0.94, 1, 220));
            }
            Dispatcher.BeginInvoke(new Action(() => { if (primero == null) no.Focus(); else { primero.Focus(); primero.SelectAll(); } }), DispatcherPriority.Input);
        }

        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string n);
        [DllImport("kernel32")] static extern IntPtr FindResource(IntPtr m, IntPtr n, IntPtr tipo);
        [DllImport("kernel32")] static extern IntPtr LoadResource(IntPtr m, IntPtr r);
        [DllImport("kernel32")] static extern IntPtr LockResource(IntPtr r);
        [DllImport("kernel32")] static extern int SizeofResource(IntPtr m, IntPtr r);

        [DllImport("user32")] static extern int LookupIconIdFromDirectoryEx(IntPtr grupo, bool icono, int w, int h, uint f);

        /// El dibujo de 256 del icono que ya lleva el programa, así no va dos veces en el archivo.
        static System.IO.Stream Grande()
        {
            IntPtr m = GetModuleHandle(null), g = FindResource(m, new IntPtr(32512), new IntPtr(14));
            IntPtr r = g == IntPtr.Zero ? g : FindResource(m, new IntPtr(LookupIconIdFromDirectoryEx(LockResource(LoadResource(m, g)), true, 256, 256, 0)), new IntPtr(3));
            if (r == IntPtr.Zero) throw new InvalidOperationException("Falta el icono del programa.");
            var b = new byte[SizeofResource(m, r)];
            Marshal.Copy(LockResource(LoadResource(m, r)), b, 0, b.Length);
            return new System.IO.MemoryStream(b);
        }

        static ImageSource iconoApp;
        internal static ImageSource IconoApp()
        {
            if (iconoApp != null) return iconoApp;
            using (var s = Grande())
            {
                var f = BitmapDecoder.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
                if (f.CanFreeze) f.Freeze(); // también lo usa el hilo que carga el Inicio
                return iconoApp = f;
            }
        }

        static Image Logo(double lado, Thickness margen)
        {
            var i = new Image { Source = IconoApp(), Width = lado, Height = lado, Margin = margen };
            RenderOptions.SetBitmapScalingMode(i, BitmapScalingMode.HighQuality);
            return i;
        }

        UIElement PaginaGeneral()
        {
            var p = Pagina(null);
            var s = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 22) };
            s.Children.Add(Logo(96, new Thickness(0)));
            s.Children.Add(new TextBlock { Text = "HKT Desk", FontSize = 24, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) });
            s.Children.Add(new TextBlock { Text = "Versión " + Assembly.GetExecutingAssembly().GetName().Version.ToString(3), Foreground = Pincel("Tenue"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0) });
            p.Children.Add(s);
            Fila(p, "Abrir con Windows", "Hace falta para que los widgets, el Inicio y los efectos estén siempre.", Interruptor(Sistema.IniciaConWindows, v => Hacer("inicio", () => { Sistema.IniciaConWindows = v; return v ? "HKT Desk se abrirá con Windows" : "HKT Desk ya no se abrirá con Windows"; })));
            Fila(p, "Novedades y código", "En GitHub.", Boton("Abrir", () => System.Diagnostics.Process.Start("https://github.com/HKTamilo/HKT-Desk/releases")));
            Fila(p, "Salir de HKT Desk", "Se cierran los widgets y los efectos. Tus ajustes se guardan.", Boton("Salir", Salir));
            Grupo(p, "Volver atrás");
            Fila(p, "Reiniciar Explorer", "Úsalo si la barra queda rara. Cierra las carpetas que tengas abiertas.", Boton("Reiniciar…", ReiniciarExplorer));
            Fila(p, "Restaurar Windows", "Deshace todos los cambios hechos con HKT Desk.", Boton("Restaurar…", Restaurar));
            return p;
        }
    }

    static class Estilos
    {
        /// Los nombres entre llaves dobles se cambian por el color claro u oscuro.
        static readonly string[,] Colores =
        {
            { "Fondo", "#F5F5F7", "#1E1E20" }, { "Lateral", "#DCECECF1", "#A8262629" }, { "Panel", "#FFFFFF", "#2A2A2D" }, { "Flotante", "#FBFBFD", "#323236" },
            { "Texto", "#1D1D1F", "#F5F5F7" }, { "Tenue", "#66666B", "#A1A1A8" }, { "Separador", "#1A000000", "#1FFFFFFF" }, { "Borde", "#14000000", "#12FFFFFF" },
            { "BotonFondo", "#FFFFFF", "#4A4A4F" }, { "BotonEncima", "#F0F0F3", "#57575D" }, { "BotonBorde", "#26000000", "#14FFFFFF" }, { "Riel", "#14000000", "#1FFFFFFF" }, { "SegmentoFondo", "#FFFFFF", "#66666D" },
            { "Campo", "#FFFFFF", "#1A1A1C" }, { "Apagado", "#D5D5DA", "#54545A" }, { "Encima", "#0F000000", "#14FFFFFF" }, { "Acento", "#0071EB", "#0A84FF" }, { "Error", "#C41E12", "#FF8A80" }, { "Barra", "#4D000000", "#59FFFFFF" }
        };

        public static string Para(bool claro, bool animar)
        {
            string x = Xaml, recursos = "";
            for (int i = 0; i < Colores.GetLength(0); i++) recursos += "<SolidColorBrush x:Key='" + Colores[i, 0] + "' Color='" + Colores[i, claro ? 1 : 2] + "'/>";
            return x.Replace("<!--colores-->", recursos).Replace("{{ms}}", animar ? "0:0:0.18" : "0:0:0");
        }

        const string Xaml = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <!--colores-->
  <Style x:Key='Foco'><Setter Property='Control.Template'><Setter.Value><ControlTemplate><Rectangle Stroke='{StaticResource Acento}' StrokeThickness='2.5' Opacity='0.7' RadiusX='8' RadiusY='8' Margin='-3'/></ControlTemplate></Setter.Value></Setter></Style>
  <Style x:Key='Grupo' TargetType='Border'>
    <Setter Property='Background' Value='{StaticResource Panel}'/><Setter Property='BorderBrush' Value='{StaticResource Borde}'/><Setter Property='BorderThickness' Value='1'/>
    <Setter Property='CornerRadius' Value='11'/><Setter Property='Padding' Value='0,2'/><Setter Property='Margin' Value='0,0,0,18'/>
  </Style>
  <Style TargetType='Button'>
    <Setter Property='Foreground' Value='{StaticResource Texto}'/><Setter Property='Background' Value='{StaticResource BotonFondo}'/><Setter Property='BorderBrush' Value='{StaticResource BotonBorde}'/>
    <Setter Property='FontSize' Value='13'/><Setter Property='Padding' Value='12,4,12,5'/><Setter Property='FocusVisualStyle' Value='{StaticResource Foco}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
      <Border x:Name='b' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1' CornerRadius='7' Padding='{TemplateBinding Padding}'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
      <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{StaticResource BotonEncima}'/></Trigger>
      <Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.65'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='Principal' TargetType='Button'>
    <Setter Property='Foreground' Value='White'/><Setter Property='FontSize' Value='13'/><Setter Property='FocusVisualStyle' Value='{StaticResource Foco}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
      <Border x:Name='b' Background='{StaticResource Acento}' CornerRadius='7' Padding='{TemplateBinding Padding}'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
      <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.9'/></Trigger><Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.65'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='Control' TargetType='Button'>
    <Setter Property='Width' Value='46'/><Setter Property='Height' Value='32'/><Setter Property='Foreground' Value='{StaticResource Texto}'/><Setter Property='FontFamily' Value='Segoe Fluent Icons, Segoe MDL2 Assets'/><Setter Property='FontSize' Value='10'/><Setter Property='Focusable' Value='False'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
      <Border x:Name='b' Background='Transparent'><ContentPresenter x:Name='c' HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
      <ControlTemplate.Triggers><DataTrigger Binding='{Binding IsActive,RelativeSource={RelativeSource AncestorType=Window}}' Value='False'><Setter TargetName='c' Property='Opacity' Value='0.45'/></DataTrigger>
      <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='#1A808080'/><Setter TargetName='c' Property='Opacity' Value='1'/></Trigger>
      <Trigger Property='Tag' Value='sobre'><Setter TargetName='b' Property='Background' Value='#1A808080'/><Setter TargetName='c' Property='Opacity' Value='1'/></Trigger>
      <Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Background' Value='#33808080'/><Setter TargetName='c' Property='Opacity' Value='1'/></Trigger>
      <Trigger Property='Tag' Value='abajo'><Setter TargetName='b' Property='Background' Value='#33808080'/><Setter TargetName='c' Property='Opacity' Value='1'/></Trigger>
</ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='ControlCerrar' TargetType='Button'>
    <Setter Property='Width' Value='46'/><Setter Property='Height' Value='32'/><Setter Property='Foreground' Value='{StaticResource Texto}'/><Setter Property='FontFamily' Value='Segoe Fluent Icons, Segoe MDL2 Assets'/><Setter Property='FontSize' Value='10'/><Setter Property='Focusable' Value='False'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
      <Border x:Name='b' Background='Transparent'><ContentPresenter x:Name='c' HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
      <ControlTemplate.Triggers><DataTrigger Binding='{Binding IsActive,RelativeSource={RelativeSource AncestorType=Window}}' Value='False'><Setter TargetName='c' Property='Opacity' Value='0.45'/></DataTrigger>
      <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='#C42B1C'/><Setter TargetName='c' Property='Opacity' Value='1'/><Setter Property='Foreground' Value='White'/></Trigger>
      <Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Background' Value='#C83C2F'/><Setter TargetName='c' Property='Opacity' Value='1'/><Setter Property='Foreground' Value='White'/></Trigger>
</ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='Tarjeta' TargetType='Button'>
    <Setter Property='Foreground' Value='{StaticResource Texto}'/><Setter Property='BorderBrush' Value='Transparent'/><Setter Property='FocusVisualStyle' Value='{StaticResource Foco}'/><Setter Property='HorizontalContentAlignment' Value='Left'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
      <Border x:Name='b' Background='{StaticResource Panel}' BorderBrush='{StaticResource Borde}' BorderThickness='1' CornerRadius='14' RenderTransformOrigin='0.5,0.5'>
        <Border BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='2.5' CornerRadius='13' Padding='8.5'><ContentPresenter/></Border></Border>
      <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{StaticResource Flotante}'/></Trigger>
      <Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='RenderTransform'><Setter.Value><ScaleTransform ScaleX='0.98' ScaleY='0.98'/></Setter.Value></Setter></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='Muestra' TargetType='Button'>
    <Setter Property='Width' Value='28'/><Setter Property='Height' Value='28'/><Setter Property='Margin' Value='0,0,3,0'/>
    <Setter Property='BorderBrush' Value='Transparent'/><Setter Property='FocusVisualStyle' Value='{StaticResource Foco}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
      <Border BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='2' CornerRadius='14' Padding='2' Background='Transparent'>
        <Border Background='{TemplateBinding Background}' BorderBrush='#66808080' BorderThickness='1' CornerRadius='10'/></Border>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='Segmento' TargetType='RadioButton'>
    <Setter Property='Foreground' Value='{StaticResource Texto}'/><Setter Property='FontSize' Value='13'/><Setter Property='FocusVisualStyle' Value='{StaticResource Foco}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='RadioButton'>
      <Grid Background='Transparent'><Border x:Name='b' CornerRadius='5.5' Background='{StaticResource SegmentoFondo}' Opacity='0'><Border.Effect><DropShadowEffect BlurRadius='4' ShadowDepth='1' Direction='270' Opacity='0.22'/></Border.Effect></Border>
        <ContentPresenter Margin='12,3,12,4' HorizontalAlignment='Center' VerticalAlignment='Center'/></Grid>
      <ControlTemplate.Triggers><Trigger Property='IsChecked' Value='True'><Setter TargetName='b' Property='Opacity' Value='1'/></Trigger><Trigger Property='IsPressed' Value='True'><Setter Property='Opacity' Value='0.65'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='CheckBox'>
    <Setter Property='Foreground' Value='{StaticResource Texto}'/><Setter Property='FocusVisualStyle' Value='{StaticResource Foco}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='CheckBox'>
      <Grid Width='40' Height='24' Background='Transparent'>
        <VisualStateManager.VisualStateGroups><VisualStateGroup x:Name='CheckStates'>
          <VisualStateGroup.Transitions><VisualTransition GeneratedDuration='{{ms}}'><VisualTransition.GeneratedEasingFunction><CubicEase EasingMode='EaseOut'/></VisualTransition.GeneratedEasingFunction></VisualTransition></VisualStateGroup.Transitions>
          <VisualState x:Name='Unchecked'/><VisualState x:Name='Indeterminate'/>
          <VisualState x:Name='Checked'><Storyboard><DoubleAnimation Storyboard.TargetName='a' Storyboard.TargetProperty='Opacity' To='1' Duration='0'/><DoubleAnimation Storyboard.TargetName='t' Storyboard.TargetProperty='X' To='16' Duration='0'/></Storyboard></VisualState>
        </VisualStateGroup></VisualStateManager.VisualStateGroups>
        <Border CornerRadius='12' Background='{StaticResource Apagado}'/><Border x:Name='a' CornerRadius='12' Background='{StaticResource Acento}' Opacity='0'/>
        <Ellipse x:Name='o' Width='20' Height='20' Fill='White' HorizontalAlignment='Left' Margin='2,0'><Ellipse.RenderTransform><TranslateTransform x:Name='t'/></Ellipse.RenderTransform><Ellipse.Effect><DropShadowEffect BlurRadius='4' ShadowDepth='1' Direction='270' Opacity='0.25'/></Ellipse.Effect></Ellipse>
      </Grid>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='TextBox'>
    <Setter Property='Foreground' Value='{StaticResource Texto}'/><Setter Property='CaretBrush' Value='{StaticResource Texto}'/><Setter Property='SelectionBrush' Value='{StaticResource Acento}'/><Setter Property='FontSize' Value='13'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='TextBox'>
      <Border x:Name='b' Background='{StaticResource Campo}' BorderBrush='{StaticResource BotonBorde}' BorderThickness='1' CornerRadius='6' Padding='5,4'><ScrollViewer x:Name='PART_ContentHost' VerticalAlignment='Center' Focusable='False'/></Border>
      <ControlTemplate.Triggers><Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='{StaticResource Acento}'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='Buscador' TargetType='TextBox'>
    <Setter Property='Foreground' Value='{StaticResource Texto}'/><Setter Property='CaretBrush' Value='{StaticResource Texto}'/><Setter Property='FontSize' Value='13'/><Setter Property='Height' Value='30'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='TextBox'>
      <Border x:Name='b' Background='{StaticResource Encima}' BorderBrush='{StaticResource Separador}' BorderThickness='1' CornerRadius='8'>
        <DockPanel><TextBlock Text='&#xE721;' FontFamily='Segoe Fluent Icons, Segoe MDL2 Assets' FontSize='12' Foreground='{StaticResource Tenue}' Margin='9,1,6,0' VerticalAlignment='Center'/>
        <Grid><TextBlock x:Name='v' Text='{Binding Tag,RelativeSource={RelativeSource TemplatedParent}}' Foreground='{StaticResource Tenue}' VerticalAlignment='Center' Margin='2,0,0,1' Visibility='Collapsed'/><ScrollViewer x:Name='PART_ContentHost' VerticalAlignment='Center' Focusable='False'/></Grid></DockPanel></Border>
      <ControlTemplate.Triggers><Trigger Property='Text' Value=''><Setter TargetName='v' Property='Visibility' Value='Visible'/></Trigger><Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='{StaticResource Acento}'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='ComboBoxItem'>
    <Setter Property='Foreground' Value='{StaticResource Texto}'/><Setter Property='FontSize' Value='13'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ComboBoxItem'>
      <Border x:Name='b' Background='Transparent' CornerRadius='6' Padding='6,4,14,5'><DockPanel><TextBlock x:Name='v' Text='&#xE73E;' FontFamily='Segoe Fluent Icons, Segoe MDL2 Assets' FontSize='10' Width='18' VerticalAlignment='Center' Opacity='0'/><ContentPresenter/></DockPanel></Border>
      <ControlTemplate.Triggers><Trigger Property='IsSelected' Value='True'><Setter TargetName='v' Property='Opacity' Value='1'/></Trigger><Trigger Property='IsHighlighted' Value='True'><Setter TargetName='b' Property='Background' Value='{StaticResource Acento}'/><Setter Property='Foreground' Value='White'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='ComboBox'>
    <Setter Property='Foreground' Value='{StaticResource Texto}'/><Setter Property='FontSize' Value='13'/><Setter Property='Height' Value='28'/><Setter Property='FocusVisualStyle' Value='{StaticResource Foco}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ComboBox'>
      <Grid>
        <ToggleButton Focusable='False' ClickMode='Press' IsChecked='{Binding IsDropDownOpen,Mode=TwoWay,RelativeSource={RelativeSource TemplatedParent}}'>
          <ToggleButton.Template><ControlTemplate TargetType='ToggleButton'><Border x:Name='b' Background='{StaticResource BotonFondo}' BorderBrush='{StaticResource BotonBorde}' BorderThickness='1' CornerRadius='7'>
            <Path Data='M0,3.5 L3.5,0 L7,3.5 M0,7.5 L3.5,11 L7,7.5' Stroke='{StaticResource Tenue}' StrokeThickness='1.5' StrokeStartLineCap='Round' StrokeEndLineCap='Round' HorizontalAlignment='Right' VerticalAlignment='Center' Margin='0,0,9,0'/></Border>
            <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{StaticResource BotonEncima}'/></Trigger></ControlTemplate.Triggers></ControlTemplate></ToggleButton.Template>
        </ToggleButton>
        <ContentPresenter Content='{TemplateBinding SelectionBoxItem}' IsHitTestVisible='False' VerticalAlignment='Center' Margin='12,0,28,1'/>
        <Popup x:Name='PART_Popup' IsOpen='{TemplateBinding IsDropDownOpen}' AllowsTransparency='True' Placement='Bottom' HorizontalOffset='-14' PopupAnimation='Fade'>
          <Border Background='{StaticResource Flotante}' BorderBrush='{StaticResource Separador}' BorderThickness='1' CornerRadius='10' Padding='5' Margin='14,4,14,20' MinWidth='{TemplateBinding ActualWidth}'>
            <Border.Effect><DropShadowEffect BlurRadius='18' ShadowDepth='4' Direction='270' Opacity='0.3'/></Border.Effect>
            <ScrollViewer MaxHeight='300' VerticalScrollBarVisibility='Auto'><ItemsPresenter/></ScrollViewer></Border>
        </Popup>
      </Grid>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='Nada' TargetType='RepeatButton'><Setter Property='Focusable' Value='False'/><Setter Property='IsTabStop' Value='False'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='RepeatButton'><Border Background='Transparent'/></ControlTemplate></Setter.Value></Setter></Style>
  <Style x:Key='Lleno' TargetType='RepeatButton'><Setter Property='Focusable' Value='False'/><Setter Property='IsTabStop' Value='False'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='RepeatButton'><Grid Background='Transparent'><Border Height='4' CornerRadius='2' Background='{StaticResource Acento}' Margin='2,0,-8,0'/></Grid></ControlTemplate></Setter.Value></Setter></Style>
  <Style TargetType='Slider'>
    <Setter Property='Height' Value='24'/><Setter Property='FocusVisualStyle' Value='{StaticResource Foco}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Slider'>
      <Grid><Border Height='4' CornerRadius='2' Background='{StaticResource Apagado}' Margin='2,0'/>
        <Track x:Name='PART_Track'>
          <Track.DecreaseRepeatButton><RepeatButton Command='Slider.DecreaseLarge' Style='{StaticResource Lleno}'/></Track.DecreaseRepeatButton>
          <Track.IncreaseRepeatButton><RepeatButton Command='Slider.IncreaseLarge' Style='{StaticResource Nada}'/></Track.IncreaseRepeatButton>
          <Track.Thumb><Thumb Focusable='False'><Thumb.Template><ControlTemplate TargetType='Thumb'><Ellipse Width='18' Height='18' Fill='White' Stroke='#22000000' StrokeThickness='0.5'><Ellipse.Effect><DropShadowEffect BlurRadius='5' ShadowDepth='1' Direction='270' Opacity='0.35'/></Ellipse.Effect></Ellipse></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
        </Track></Grid>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='ScrollBar'>
    <Setter Property='Width' Value='12'/><Setter Property='Background' Value='Transparent'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>
      <Grid Background='Transparent'><Track x:Name='PART_Track' IsDirectionReversed='True'>
        <Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'><Border Background='Transparent'><Border x:Name='b' Background='{StaticResource Barra}' CornerRadius='3' Margin='3,2' Opacity='0.6'/></Border><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Opacity' Value='1'/></Trigger></ControlTemplate.Triggers></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
      </Track></Grid>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='ListBox'><Setter Property='Background' Value='Transparent'/><Setter Property='BorderThickness' Value='0'/><Setter Property='Padding' Value='0'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ListBox'><ScrollViewer Focusable='False' HorizontalScrollBarVisibility='Disabled' VerticalScrollBarVisibility='Auto'><ItemsPresenter/></ScrollViewer></ControlTemplate></Setter.Value></Setter></Style>
  <Style TargetType='ListBoxItem'>
    <Setter Property='Foreground' Value='{StaticResource Texto}'/><Setter Property='FontSize' Value='13.5'/><Setter Property='FocusVisualStyle' Value='{StaticResource Foco}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ListBoxItem'>
      <Border x:Name='b' Background='Transparent' CornerRadius='8' Padding='8,5'><ContentPresenter/></Border>
      <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{StaticResource Encima}'/></Trigger>
      <Trigger Property='IsSelected' Value='True'><Setter TargetName='b' Property='Background' Value='{StaticResource Acento}'/><Setter Property='Foreground' Value='White'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
</ResourceDictionary>";
    }
}
