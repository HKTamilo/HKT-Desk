using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WF = System.Windows.Forms;

namespace HKTDesk
{
    /// Panel que aparece al dejar el mouse en la esquina superior derecha: qué está conectado, su batería y qué se puede conectar.
    public class Conexiones : Window
    {
        static Conexiones abierta;
        public static void Activar(bool si)
        {
            if (si == (abierta != null)) return;
            if (si) { abierta = new Conexiones(); new WindowInteropHelper(abierta).EnsureHandle(); abierta.reloj.Start(); if (!PantallaCompleta()) abierta.Leer(); }
            else { abierta.reloj.Stop(); abierta.Parar(); abierta.Close(); abierta = null; }
        }

        /// Para verlo desde los ajustes.
        public static void Mostrar() { if (abierta != null) { abierta.fija = DateTime.Now.AddSeconds(5); abierta.Abrir(WF.Screen.PrimaryScreen); } }

        [StructLayout(LayoutKind.Sequential)] struct Rect4 { public int L, T, R, B; }
        [DllImport("user32")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32")] static extern bool GetWindowRect(IntPtr h, out Rect4 r);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32")] static extern int SetWindowLong(IntPtr h, int i, int v);

        const double Ancho = 332, Sombra = 30, Radio = 28;
        static Brush Fijo(string c) { var b = new SolidColorBrush(Widget.Rgb(c)); b.Freeze(); return b; }
        static Brush Blanco(byte a) { var b = new SolidColorBrush(Color.FromArgb(a, 255, 255, 255)); b.Freeze(); return b; }
        static readonly Brush Tenue = Blanco(0xA8), Velo = Blanco(0x17), Verde = Fijo("32D74B"), Naranjo = Fijo("FF9F0A"), Rojo = Fijo("FF453A");
        static readonly FontFamily Glifos = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");

        readonly DispatcherTimer reloj = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        readonly StackPanel frente = new StackPanel(), cerca = new StackPanel();
        readonly WrapPanel otros = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 0) };
        readonly TextBlock nota = new TextBlock { Foreground = Tenue, FontSize = 12, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(10, 2, 10, 10), Visibility = Visibility.Collapsed };
        readonly Border fondo = new Border { CornerRadius = new CornerRadius(Radio) };
        readonly ScaleTransform crece = new ScaleTransform(0.9, 0.9);
        readonly Button buscar, puntos;
        readonly TextBlock tBuscar = new TextBlock { FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        string elegido;
        readonly Dictionary<string, Equipo> hallados = new Dictionary<string, Equipo>();
        List<Equipo> usb = new List<Equipo>(), bt = new List<Equipo>();
        DateTime desde = DateTime.MaxValue, fuera = DateTime.MaxValue, fija = DateTime.MinValue, leido = DateTime.MinValue;
        bool visible, apretado, leyendo, ocupado;
        int sujeta;
        Action parar;
        DateTime finBusqueda;

        Conexiones()
        {
            Title = "HKT Desk · Dispositivos";
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false; ShowActivated = false; Topmost = true; UseLayoutRounding = true; WindowStartupLocation = WindowStartupLocation.Manual;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"); Foreground = Brushes.White; FontSize = 13.5;
            Width = Ancho + 2 * Sombra; SizeToContent = SizeToContent.Height;
            Resources = (ResourceDictionary)System.Windows.Markup.XamlReader.Parse(Estilos);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);

            var fila = new StackPanel { Orientation = Orientation.Horizontal };
            fila.Children.Add(new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = Fijo("0A84FF"), Margin = new Thickness(0, 0, 11, 0), Child = Glifo("\uE702", 14) });
            fila.Children.Add(tBuscar);
            buscar = new Button { Content = fila, Style = (Style)Resources["Fila"] };
            buscar.Click += delegate { if (parar == null) Buscar(); else Parar(); };
            var ajustes = new Button { Content = Glifo("\uE713", 16), Style = (Style)Resources["Fila"], Width = 48, Padding = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), ToolTip = "Configuración de Bluetooth" };
            AutomationProperties.SetName(ajustes, "Configuración de Bluetooth");
            ajustes.Click += delegate { Process.Start("ms-settings:bluetooth"); fija = DateTime.MinValue; Cerrar(); };
            DockPanel.SetDock(ajustes, Dock.Right);
            var pie = new DockPanel { Margin = new Thickness(0, 16, 0, 0), Height = 48 };
            pie.Children.Add(ajustes); pie.Children.Add(buscar);
            Titular("Conectar un dispositivo");

            var s = new StackPanel();
            s.Children.Add(frente); s.Children.Add(otros); s.Children.Add(pie);
            s.Children.Add(new Border { Height = 10 });
            s.Children.Add(nota);
            s.Children.Add(new ScrollViewer { Content = cerca, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 210, Focusable = false });
            puntos = new Button { Content = "\uE712", Style = (Style)Resources["Puntos"], HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 14, 14, 0) };
            puntos.Click += delegate { if (puntos.ContextMenu != null) { puntos.ContextMenu.PlacementTarget = puntos; puntos.ContextMenu.IsOpen = true; } };

            var g = new Grid { Margin = new Thickness(Sombra), RenderTransform = crece, RenderTransformOrigin = new Point(1, 0), Opacity = 0 };
            g.Children.Add(new Border { CornerRadius = new CornerRadius(Radio), Background = Fijo("1C1C22"), Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 30, ShadowDepth = 8, Direction = 270, Opacity = 0.45 } });
            g.Children.Add(fondo);
            g.Children.Add(new Border { CornerRadius = new CornerRadius(Radio), Background = new LinearGradientBrush(Color.FromArgb(0x8C, 0x20, 0x20, 0x28), Color.FromArgb(0xC4, 0x14, 0x14, 0x1A), 90) });
            // Filo de luz arriba, como el canto de un vidrio.
            g.Children.Add(new Border { CornerRadius = new CornerRadius(Radio), BorderThickness = new Thickness(1), BorderBrush = new LinearGradientBrush(Color.FromArgb(0x70, 255, 255, 255), Color.FromArgb(0x18, 255, 255, 255), 90) });
            g.Children.Add(new Border { Child = s, Padding = new Thickness(16, 18, 16, 6) });
            g.Children.Add(puntos);
            Content = g;
            reloj.Tick += delegate { Latir(); };
        }

        static TextBlock Glifo(string g, double tam) { return new TextBlock { Text = g, FontFamily = Glifos, FontSize = tam, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; }
        void Titular(string t) { tBuscar.Text = t; AutomationProperties.SetName(buscar, t); }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            var h = new WindowInteropHelper(this).Handle;
            SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x80 | 0x08000000); // fuera de Alt+Tab y sin quitar el foco
        }

        // ---------- aparecer y desaparecer ----------
        /// Juegos y videos a pantalla completa: ahí el panel no estorba ni consulta nada.
        internal static bool PantallaCompleta()
        {
            IntPtr f = GetForegroundWindow(); Rect4 r;
            if (f == IntPtr.Zero || !GetWindowRect(f, out r) || (GetWindowLong(f, -16) & 0xC00000) == 0xC00000) return false;
            var s = new StringBuilder(64); GetClassName(f, s, 64);
            if (new[] { "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "XamlExplorerHostIslandWindow", "Windows.UI.Core.CoreWindow" }.Contains(s.ToString())) return false;
            var m = WF.Screen.FromRectangle(System.Drawing.Rectangle.FromLTRB(r.L, r.T, r.R, r.B)).Bounds;
            return r.L <= m.Left && r.T <= m.Top && r.R >= m.Right && r.B >= m.Bottom;
        }

        System.Drawing.Point raton;
        void Latir()
        {
            var c = WF.Cursor.Position;
            if (!visible && c == raton && desde == DateTime.MaxValue) return; // nada se movió
            raton = c;
            var p = WF.Screen.FromPoint(c);
            bool esquina = c.X >= p.Bounds.Right - 3 && c.Y <= p.Bounds.Top + 2;
            if (!esquina) { desde = DateTime.MaxValue; apretado = false; }
            else if (WF.Control.MouseButtons != WF.MouseButtons.None) apretado = true; // está cerrando una ventana maximizada
            else if (desde == DateTime.MaxValue) desde = DateTime.Now;
            if (!visible)
            {
                if (esquina && !apretado && (DateTime.Now - desde).TotalMilliseconds > 320 && !PantallaCompleta()) Abrir(p);
                return;
            }
            if (parar != null && DateTime.Now > finBusqueda) Parar();
            if (!ocupado && !leyendo && (DateTime.Now - leido).TotalSeconds > 4) Leer(); // si enchufas algo con el panel abierto, aparece
            double k = Escala();
            bool dentro = esquina || sujeta > 0 || ocupado || DateTime.Now < fija || c.X >= Left * k && c.X <= p.Bounds.Right && p.Bounds.Contains((int)(Left * k) + 40, c.Y) && c.Y <= (Top + ActualHeight) * k;
            if (dentro) fuera = DateTime.MaxValue;
            else if (fuera == DateTime.MaxValue) fuera = DateTime.Now;
            else if ((DateTime.Now - fuera).TotalMilliseconds > (parar != null ? 3000 : 450)) Cerrar();
        }

        double Escala() { var f = PresentationSource.FromVisual(this); return f == null ? 1 : f.CompositionTarget.TransformToDevice.M11; }

        void Abrir(WF.Screen p)
        {
            visible = true; fuera = DateTime.MaxValue; elegido = null;
            double k = Escala();
            // Deja libre el borde de arriba, para no tapar el botón de cerrar.
            Left = p.WorkingArea.Right / k - Width + Sombra - 12; Top = p.WorkingArea.Top / k + 42 - Sombra;
            if (!IsVisible) Esmerilar(p, k);
            Pintar();
            Show();
            Animar(1, 1, 300);
            Leer();
        }

        /// Copia lo que hay detrás y lo desenfoca una vez: el panel dura poco y así no gasta mientras está abierto.
        void Esmerilar(WF.Screen p, double k)
        {
            int x = (int)((Left + Sombra) * k), y = (int)((Top + Sombra) * k), w = (int)(Ancho * k), h = p.WorkingArea.Bottom - y;
            try
            {
                BitmapSource b;
                using (var foto = new System.Drawing.Bitmap(w, h))
                using (var chica = new System.Drawing.Bitmap(w / 4, h / 4))
                {
                    using (var g = System.Drawing.Graphics.FromImage(foto)) g.CopyFromScreen(x, y, 0, 0, foto.Size);
                    using (var g = System.Drawing.Graphics.FromImage(chica)) { g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear; g.DrawImage(foto, 0, 0, chica.Width, chica.Height); }
                    var q = chica.LockBits(new System.Drawing.Rectangle(0, 0, chica.Width, chica.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
                    b = BitmapSource.Create(q.Width, q.Height, 96, 96, PixelFormats.Bgr32, null, q.Scan0, q.Stride * q.Height, q.Stride);
                    chica.UnlockBits(q);
                }
                const double m = 24; // margen, para que el desenfoque no aclare las orillas
                var i = new Image { Source = b, Stretch = Stretch.Fill, Width = b.Width + 2 * m, Height = b.Height + 2 * m, Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 16 } };
                i.Measure(new Size(i.Width, i.Height)); i.Arrange(new Rect(-m, -m, i.Width, i.Height));
                var r = new RenderTargetBitmap(b.PixelWidth, b.PixelHeight, 96, 96, PixelFormats.Pbgra32);
                r.Render(i); r.Freeze();
                fondo.Background = new ImageBrush(r) { ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, Ancho, h / k), Stretch = Stretch.Fill };
            }
            catch (Exception) { fondo.Background = null; } // pantalla bloqueada o en cambio de resolución: queda el color liso
        }

        void Cerrar()
        {
            visible = false; Parar(); nota.Visibility = Visibility.Collapsed;
            Animar(0.92, 0, 170);
        }

        void Animar(double tam, double opaco, int ms)
        {
            var e = new QuinticEase { EasingMode = EasingMode.EaseOut };
            var o = new DoubleAnimation(opaco, TimeSpan.FromMilliseconds(ms * 0.7)) { EasingFunction = e };
            if (opaco == 0) o.Completed += delegate { if (!visible) Hide(); };
            ((UIElement)Content).BeginAnimation(OpacityProperty, o);
            // Crece desde la esquina donde está el mouse. Sin animaciones en Windows, solo se desvanece.
            var t = new DoubleAnimation(SystemParameters.ClientAreaAnimation ? tam : 1, TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? ms : 0)) { EasingFunction = e };
            crece.BeginAnimation(ScaleTransform.ScaleXProperty, t); crece.BeginAnimation(ScaleTransform.ScaleYProperty, t);
        }

        // ---------- datos ----------
        async void Leer()
        {
            if (leyendo) return;
            leyendo = true;
            try
            {
                usb = await Task.Run(() => Equipos.Leer());
                Pintar();
                if (await Equipos.BluetoothEncendido()) { bt = await Equipos.Emparejados(); buscar.IsEnabled = true; }
                else { bt = new List<Equipo>(); buscar.IsEnabled = false; Titular("Bluetooth está apagado"); }
                if (buscar.IsEnabled && parar == null) Titular("Conectar un dispositivo");
                Pintar();
            }
            catch (Exception) { } // Windows a veces falla justo al enchufar o quitar algo; se reintenta solo
            finally { leyendo = false; leido = DateTime.Now; }
        }

        string pintado;
        void Pintar()
        {
            var l = usb.Concat(bt).OrderByDescending(x => x.Conectado).ThenByDescending(x => x.Bateria != null).ThenBy(x => x.Tipo == "Receptor").ToList();
            string firma = elegido + string.Join("|", l.Select(x => { var c = Propio(x.Id); return x.Id + x.Nombre + x.Bateria + x.Cargando + x.Conectado + c.Nombre + c.Tipo + c.Foto; }));
            if (firma == pintado || sujeta > 0) return;
            pintado = firma;
            frente.Children.Clear(); otros.Children.Clear();
            puntos.Visibility = l.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (l.Count == 0) { frente.Children.Add(new TextBlock { Text = leido == DateTime.MinValue ? "Buscando lo que tienes conectado…" : "No hay nada conectado", Foreground = Tenue, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 26, 0, 20) }); return; }
            var primero = l.FirstOrDefault(x => x.Id == elegido) ?? l[0];
            Destacar(primero);
            if (l.Count > 1) foreach (var x in l) otros.Children.Add(Circulo(x, x == primero));
        }

        static EquipoConf Propio(string id) { return HKTDesk.Datos.A.Equipos.FirstOrDefault(x => x.Id == id) ?? new EquipoConf { Id = id }; }

        void Cambiar(string id, Action<EquipoConf> f)
        {
            var c = Propio(id); f(c);
            if (!HKTDesk.Datos.A.Equipos.Contains(c)) HKTDesk.Datos.A.Equipos.Add(c);
            HKTDesk.Datos.Guardar(); Pintar();
        }

        static readonly string[] Tipos = { "Mouse", "Teclado", "Audífonos", "Micrófono", "Control", "Teléfono" };
        static string GlifoDe(string tipo)
        {
            switch (tipo)
            {
                case "Mouse": return "\uE962";
                case "Teclado": return "\uE92E";
                case "Audífonos": return "\uE7F6";
                case "Micrófono": return "\uE720";
                case "Control": return "\uE7FC";
                case "Teléfono": return "\uE8EA";
                case "Receptor": return "\uE88E";
                default: return "\uE702";
            }
        }

        static Brush ColorDe(Equipo x) { return x.Cargando || x.Bateria > 20 ? Verde : x.Bateria > 10 ? Naranjo : Rojo; }

        /// El dispositivo elegido, en grande.
        void Destacar(Equipo x)
        {
            var c = Propio(x.Id);
            string nombre = c.Nombre ?? x.Nombre, tipo = c.Tipo ?? x.Tipo;
            BitmapSource foto = c.Foto == null ? null : Foto(c.Foto);
            FrameworkElement figura;
            if (foto != null)
            {
                double k = Math.Min(250 / foto.Width, 150 / foto.Height);
                figura = new Border { Width = foto.Width * k, Height = foto.Height * k, CornerRadius = new CornerRadius(16), Background = new ImageBrush(foto) };
            }
            else figura = new Retrato { Tipo = tipo, Width = 164, Height = 164 };
            figura.HorizontalAlignment = HorizontalAlignment.Center; figura.Opacity = x.Conectado ? 1 : 0.45;
            var luz = new RadialGradientBrush(Color.FromArgb(0x3C, 255, 255, 255), Color.FromArgb(0, 255, 255, 255));
            var escena = new Grid { Height = 172 };
            escena.Children.Add(new System.Windows.Shapes.Ellipse { Width = 260, Height = 190, Fill = luz, Margin = new Thickness(0, -10, 0, -10) });
            escena.Children.Add(figura);
            frente.Children.Add(escena);
            frente.Children.Add(new TextBlock { Text = nombre, FontSize = 19, FontWeight = FontWeights.SemiBold, FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxHeight = 52, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(12, 6, 12, 0) });

            if (x.Bateria != null)
            {
                int v = Math.Max(0, Math.Min(100, x.Bateria.Value));
                var f = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 5, 0, 0) };
                var pila = new Grid { Width = 27, Height = 13, Margin = new Thickness(0, 1, 0, 0) };
                pila.Children.Add(new Border { BorderBrush = Blanco(0x80), BorderThickness = new Thickness(1.2), CornerRadius = new CornerRadius(4) });
                pila.Children.Add(new Border { Background = ColorDe(x), CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(2.6), Width = Math.Max(2.5, 21.8 * v / 100) });
                f.Children.Add(pila);
                f.Children.Add(new Border { Width = 2, Height = 5, CornerRadius = new CornerRadius(0, 1, 1, 0), Background = Blanco(0x80), Margin = new Thickness(1, 1, 8, 0) });
                f.Children.Add(new TextBlock { Text = v + " %" + (x.Cargando ? ", cargando" : ""), FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
                frente.Children.Add(f);
            }
            else
            {
                string t = !x.Conectado ? "Desconectado" : tipo == "Receptor" ? "¿Qué es? Elígelo y queda guardado." : x.Via == "USB" ? "Conectado por USB" : "Conectado. No informa su batería.";
                frente.Children.Add(new TextBlock { Text = t, Foreground = Tenue, FontSize = 13, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 4, 12, 0) });
            }
            if (tipo == "Receptor")
            {
                var w = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
                foreach (var t in Tipos)
                {
                    string z = t;
                    var b = new Button { Content = Glifo(GlifoDe(z), 17), Style = (Style)Resources["Fila"], Width = 42, Height = 42, Padding = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Center, Margin = new Thickness(3), ToolTip = z };
                    AutomationProperties.SetName(b, "Es: " + z);
                    b.Click += delegate { elegido = x.Id; Cambiar(x.Id, q => { q.Tipo = z; if (q.Nombre == null) q.Nombre = z + " inalámbrico"; }); };
                    w.Children.Add(b);
                }
                frente.Children.Add(w);
            }
            puntos.ContextMenu = Opciones(x, c, nombre, tipo);
            AutomationProperties.SetName(puntos, "Opciones de " + nombre);
        }

        ContextMenu Opciones(Equipo x, EquipoConf c, string nombre, string tipo)
        {
            var menu = new ContextMenu();
            menu.Opened += delegate { sujeta++; }; menu.Closed += delegate { sujeta--; Pintar(); };
            Action<ItemsControl, string, bool, Action> item = (m, t, marcado, f) => { var i = new MenuItem { Header = t, IsChecked = marcado }; i.Click += delegate { f(); }; m.Items.Add(i); };
            item(menu, "Cambiar nombre…", false, () => { fija = DateTime.MinValue; Cerrar(); Principal.Actual.Mostrar(); Principal.Actual.Pedir("¿Cómo se llama?", "Es el nombre que verás en el panel.", "Guardar", "Nombre", nombre, s => Cambiar(x.Id, q => q.Nombre = s)); });
            item(menu, "Elegir una foto…", false, () =>
            {
                sujeta++;
                try { var d = new Microsoft.Win32.OpenFileDialog { Filter = "Imágenes|*.jpg;*.jpeg;*.png;*.bmp" }; if (d.ShowDialog() == true) Cambiar(x.Id, q => q.Foto = d.FileName); }
                finally { sujeta--; pintado = null; Pintar(); }
            });
            if (c.Foto != null) item(menu, "Quitar la foto", false, () => Cambiar(x.Id, q => q.Foto = null));
            var que = new MenuItem { Header = "¿Qué es?" };
            foreach (var t in Tipos) { string z = t; item(que, z, tipo == z, () => Cambiar(x.Id, q => q.Tipo = z)); }
            menu.Items.Add(que);
            return menu;
        }

        /// Cada dispositivo como un anillo de batería. Al tocarlo pasa al frente.
        UIElement Circulo(Equipo x, bool actual)
        {
            var c = Propio(x.Id);
            string nombre = c.Nombre ?? x.Nombre, tipo = c.Tipo ?? x.Tipo;
            var g = new Grid { Width = 54, Height = 54 };
            g.Children.Add(new System.Windows.Shapes.Ellipse { Fill = actual ? Blanco(0x38) : Velo, Margin = new Thickness(x.Bateria == null ? 0 : 6) });
            if (x.Bateria != null) g.Children.Add(new Anillo { Width = 54, Height = 54, Grosor = 3.6, Riel = Blanco(0x24), Color = ColorDe(x), Valor = x.Bateria.Value });
            g.Children.Add(Glifo(GlifoDe(tipo), 19));
            var s = new StackPanel { Width = 72, Opacity = x.Conectado ? 1 : 0.5 };
            s.Children.Add(g);
            s.Children.Add(new TextBlock { Text = x.Bateria != null ? x.Bateria + " %" : tipo == "Receptor" ? "2.4G" : tipo == "Otro" ? nombre : tipo, FontSize = 11.5, Foreground = actual ? Brushes.White : Tenue, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 5, 0, 0) });
            var b = new Button { Content = s, Style = (Style)Resources["Libre"], ToolTip = nombre, Margin = new Thickness(0, 0, 0, 6) };
            AutomationProperties.SetName(b, nombre + (x.Bateria != null ? ", batería " + x.Bateria + " %" : ""));
            b.Click += delegate { elegido = x.Id; Pintar(); };
            return b;
        }

        static BitmapSource Foto(string ruta)
        {
            try
            {
                var b = new BitmapImage();
                b.BeginInit(); b.UriSource = new Uri(ruta); b.DecodePixelHeight = 320; b.CacheOption = BitmapCacheOption.OnLoad; b.EndInit(); b.Freeze();
                return b;
            }
            catch (Exception) { return null; } // la movieron o no es una imagen: vuelve el dibujo
        }

        // ---------- buscar y conectar ----------
        void Buscar()
        {
            hallados.Clear(); cerca.Children.Clear();
            Decir("Pon el aparato en modo de emparejamiento. Lo que se conecta por cable o con receptor USB aparece solo al enchufarlo.");
            Titular("Buscando… toca para detener"); finBusqueda = DateTime.Now.AddSeconds(45);
            parar = Equipos.Buscar(e => Dispatcher.BeginInvoke(new Action(() => { if (parar == null || ocupado) return; hallados[e.Id] = e; PintarCerca(); })),
                id => Dispatcher.BeginInvoke(new Action(() => { foreach (var k in hallados.Where(x => x.Value.Bluetooth.Id == id).Select(x => x.Key).ToList()) hallados.Remove(k); if (!ocupado) PintarCerca(); })));
        }

        void Parar()
        {
            if (parar == null) return;
            parar(); parar = null;
            Titular("Conectar un dispositivo");
            if (hallados.Count == 0) Decir("No apareció nada nuevo."); else if (!visible) { hallados.Clear(); cerca.Children.Clear(); }
        }

        void Decir(string s) { nota.Text = s; nota.Visibility = Visibility.Visible; }

        void PintarCerca()
        {
            cerca.Children.Clear();
            foreach (var x in hallados.Values.OrderBy(q => q.Tipo == "Otro").ThenBy(q => q.Nombre))
            {
                var e = x;
                var b = Boton("Conectar", () => Conectar(e)); b.IsEnabled = !ocupado; b.Padding = new Thickness(12, 5, 12, 5); b.VerticalAlignment = VerticalAlignment.Center;
                AutomationProperties.SetName(b, "Conectar " + e.Nombre);
                DockPanel.SetDock(b, Dock.Right);
                var d = new DockPanel { Margin = new Thickness(4, 0, 0, 7) };
                d.Children.Add(b); d.Children.Add(new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Background = Velo, Margin = new Thickness(0, 0, 10, 0), Child = Glifo(GlifoDe(e.Tipo), 14) });
                d.Children.Add(new TextBlock { Text = e.Nombre, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 8, 0) });
                cerca.Children.Add(d);
            }
        }

        async void Conectar(Equipo e)
        {
            if (ocupado) return;
            ocupado = true; PintarCerca();
            Decir("Conectando " + e.Nombre + "…");
            bool bien = false;
            try
            {
                bien = await Equipos.Conectar(e, (pin, responder) => Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (responder == null) { Decir("Escribe " + pin + " en " + e.Nombre + " y presiona Enter."); return; }
                    Decir("¿Ves el código " + pin + " en " + e.Nombre + "?");
                    var f = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 0, 0, 10) };
                    f.Children.Add(Boton("Sí, es el mismo", () => { cerca.Children.Remove(f); responder(true); }));
                    var no = Boton("No", () => { cerca.Children.Remove(f); responder(false); }); no.Margin = new Thickness(8, 0, 0, 0);
                    f.Children.Add(no); cerca.Children.Insert(0, f);
                })));
            }
            catch (Exception) { } // apagado o fuera de alcance: se avisa abajo
            ocupado = false; fija = DateTime.Now.AddSeconds(4);
            if (bien) hallados.Remove(e.Id);
            if (visible) { PintarCerca(); if (parar != null) finBusqueda = DateTime.Now.AddSeconds(bien ? 0 : 30); }
            Leer();
            Dispatcher.BeginInvoke(new Action(() => Decir(bien ? e.Nombre + " quedó conectado." : "No se pudo conectar " + e.Nombre + ". Déjalo en modo de emparejamiento y prueba de nuevo.")), DispatcherPriority.Background);
        }

        Button Boton(string t, Action f)
        {
            var b = new Button { Content = t, Style = (Style)Resources["Boton"] };
            b.Click += delegate { f(); };
            return b;
        }

        const string Estilos = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Style x:Key='Fila' TargetType='Button'>
    <Setter Property='Foreground' Value='White'/><Setter Property='Padding' Value='11,0'/><Setter Property='Focusable' Value='False'/><Setter Property='HorizontalContentAlignment' Value='Left'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
      <Border x:Name='b' CornerRadius='16' Background='#17FFFFFF' Padding='{TemplateBinding Padding}'><ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='Center'/></Border>
      <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='#2CFFFFFF'/></Trigger>
      <Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Background' Value='#40FFFFFF'/></Trigger>
      <Trigger Property='IsEnabled' Value='False'><Setter TargetName='b' Property='Opacity' Value='0.45'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='Boton' TargetType='Button' BasedOn='{StaticResource Fila}'><Setter Property='FontSize' Value='12.5'/><Setter Property='FontWeight' Value='SemiBold'/><Setter Property='Padding' Value='14,8'/></Style>
  <Style x:Key='Libre' TargetType='Button'>
    <Setter Property='Foreground' Value='White'/><Setter Property='Focusable' Value='False'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
      <Border Background='#01000000'><ContentPresenter x:Name='c' RenderTransformOrigin='0.5,0.4'/></Border>
      <ControlTemplate.Triggers><Trigger Property='IsPressed' Value='True'><Setter TargetName='c' Property='RenderTransform'><Setter.Value><ScaleTransform ScaleX='0.94' ScaleY='0.94'/></Setter.Value></Setter></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='Puntos' TargetType='Button'>
    <Setter Property='Foreground' Value='White'/><Setter Property='FontFamily' Value='Segoe Fluent Icons, Segoe MDL2 Assets'/><Setter Property='FontSize' Value='14'/><Setter Property='Focusable' Value='False'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
      <Border x:Name='b' Width='28' Height='28' CornerRadius='14' Background='#17FFFFFF'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
      <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='#38FFFFFF'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
</ResourceDictionary>";
    }

    /// Dibujo propio de cada tipo de dispositivo, para cuando no hay una foto. Luz desde arriba a la izquierda.
    class Retrato : FrameworkElement
    {
        public string Tipo;

        static Color C(string c, byte a) { var x = Widget.Rgb(c); x.A = a; return x; }
        static Brush Paso(double x1, double y1, double x2, double y2, params object[] p)
        {
            var g = new LinearGradientBrush { StartPoint = new Point(x1, y1), EndPoint = new Point(x2, y2) };
            for (int i = 0; i < p.Length; i += 2) g.GradientStops.Add(new GradientStop((Color)p[i], Convert.ToDouble(p[i + 1])));
            g.Freeze();
            return g;
        }
        static readonly Brush Cuerpo = Paso(0, 0, 1, 0, C("A9AEBA", 255), 0, C("E6E8ED", 255), 0.13, C("FFFFFF", 255), 0.34, C("F3F4F7", 255), 0.62, C("C9CDD6", 255), 0.88, C("8F95A3", 255), 1);
        static readonly Brush Caida = Paso(0, 0, 0, 1, C("FFFFFF", 0x50), 0, C("FFFFFF", 0), 0.25, C("30364A", 0), 0.55, C("30364A", 0x5A), 1);
        static readonly Brush Negro = Paso(0, 0, 0, 1, C("4B4E57", 255), 0, C("24262C", 255), 0.18, C("101114", 255), 1);
        static readonly Brush Tecla = Paso(0, 0, 0, 1, C("FFFFFF", 255), 0, C("E2E5EB", 255), 1);
        static readonly Pen Canto = new Pen(Paso(0, 0, 0, 1, C("FFFFFF", 0xE0), 0, C("FFFFFF", 0x20), 0.5, C("000000", 0x30), 1), 0.7);
        static readonly Pen Surco = new Pen(new SolidColorBrush(C("4A5063", 0xB0)), 0.7), Luz = new Pen(new SolidColorBrush(C("FFFFFF", 0xB0)), 0.6);

        static void Piso(DrawingContext dc, double x, double y, double a, double b)
        {
            var g = new RadialGradientBrush(); g.GradientStops.Add(new GradientStop(C("000000", 0x90), 0)); g.GradientStops.Add(new GradientStop(C("000000", 0x40), 0.55)); g.GradientStops.Add(new GradientStop(C("000000", 0), 1));
            dc.DrawEllipse(g, null, new Point(x, y), a, b);
        }

        static void Pieza(DrawingContext dc, Geometry g) { dc.DrawGeometry(Cuerpo, null, g); dc.DrawGeometry(Caida, Canto, g); }
        static Geometry Caja(double x, double y, double w, double h, double r) { return new RectangleGeometry(new Rect(x, y, w, h), r, r); }

        protected override void OnRender(DrawingContext dc)
        {
            double k = Math.Min(ActualWidth, ActualHeight) / 100;
            dc.PushTransform(new ScaleTransform(k, k));
            switch (Tipo)
            {
                case "Mouse":
                    Piso(dc, 54, 91, 34, 8);
                    dc.PushTransform(new RotateTransform(9, 50, 50));
                    var m = Geometry.Parse("M50,5 C61,5 69.5,8.5 71,20 C72,29 70,38 70.4,48 C70.8,58 73.4,64 73,73 C72,87.5 62.5,95 50,95 C37.5,95 28,87.5 27,73 C26.6,64 29.2,58 29.6,48 C30,38 28,29 29,20 C30.5,8.5 39,5 50,5 Z");
                    Pieza(dc, m);
                    dc.PushClip(m);
                    // Lomo: brillo ancho y suave
                    var lomo = new RadialGradientBrush(C("FFFFFF", 0xD0), C("FFFFFF", 0)); dc.DrawEllipse(lomo, null, new Point(45, 63), 17, 24);
                    // Botones separados del lomo
                    dc.DrawGeometry(null, Surco, Geometry.Parse("M29,47.5 C36,50.5 42,51.5 47,51.5 V5 M71,47.5 C64,50.5 58,51.5 53,51.5 V5"));
                    dc.DrawGeometry(null, Luz, Geometry.Parse("M29,48.4 C36,51.4 42,52.4 47.6,52.4 M71,48.4 C64,51.4 58,52.4 52.4,52.4"));
                    dc.DrawGeometry(Paso(0, 0, 1, 0, C("AEB3BF", 255), 0, C("DDE0E6", 255), 0.5, C("9EA4B1", 255), 1), null, Geometry.Parse("M47.3,5 H52.7 V51 H47.3 Z"));
                    dc.Pop();
                    dc.DrawGeometry(Negro, null, Caja(46.2, 14, 7.6, 21, 3.8));
                    dc.DrawGeometry(Paso(0, 0, 0, 1, C("17181B", 255), 0, C("8A8E99", 255), 0.42, C("5C606A", 255), 0.6, C("121316", 255), 1), null, Caja(47.7, 16, 4.6, 17, 2.3));
                    for (int i = 0; i < 7; i++) dc.DrawLine(new Pen(new SolidColorBrush(C("000000", 0x70)), 0.5), new Point(47.9, 18.2 + i * 2.1), new Point(52.1, 18.2 + i * 2.1));
                    dc.DrawGeometry(Negro, null, Caja(48.4, 40.5, 3.2, 5.5, 1.6));
                    dc.Pop();
                    break;
                case "Teclado":
                    Piso(dc, 50, 72, 50, 7);
                    Pieza(dc, Caja(1, 28, 98, 41, 5));
                    dc.DrawGeometry(Negro, null, Caja(3.4, 30.4, 93.2, 36.2, 3.2));
                    double[][] filas = { new[] { 1.0, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 2 }, new[] { 1.5, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1.5 }, new[] { 1.8, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 2.2 }, new[] { 2.3, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 2.7 }, new[] { 1.3, 1.3, 1.3, 6.1, 1.25, 1.25, 1.25, 1.25 } };
                    for (int j = 0; j < 5; j++)
                    {
                        double x = 4.4;
                        foreach (double a in filas[j]) { double w = a * 91.2 / 15; dc.DrawRoundedRectangle(Tecla, null, new Rect(x + 0.4, 31.6 + j * 6.85, w - 0.8, 5.9), 1.1, 1.1); x += w; }
                    }
                    break;
                case "Audífonos":
                    Piso(dc, 50, 92, 36, 6);
                    var arco = Geometry.Parse("M20,58 V46 A30,34 0 0 1 80,46 V58").GetWidenedPathGeometry(new Pen(Brushes.Black, 6.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
                    Pieza(dc, arco);
                    dc.DrawGeometry(null, new Pen(Negro, 3), Geometry.Parse("M28,34 A25,28 0 0 1 72,34"));
                    foreach (int d in new[] { -1, 1 })
                    {
                        dc.DrawGeometry(Negro, null, Caja(d < 0 ? 24 : 65, 52, 11, 34, 5.5));
                        Pieza(dc, Caja(d < 0 ? 11 : 71, 49, 18, 40, 9));
                    }
                    break;
                case "Micrófono":
                    Piso(dc, 50, 93, 30, 5);
                    dc.DrawGeometry(Negro, null, Caja(46.5, 68, 7, 22, 2)); Pieza(dc, Geometry.Parse("M31,92 C31,87 40,86 50,86 C60,86 69,87 69,92 Z"));
                    Pieza(dc, Caja(32, 5, 36, 68, 17));
                    dc.PushClip(Caja(35.5, 9, 29, 38, 13.5)); dc.DrawRectangle(Negro, null, new Rect(35, 8, 30, 40));
                    for (int j = 0; j < 13; j++) for (int i = 0; i < 11; i++) dc.DrawEllipse(new SolidColorBrush(C("FFFFFF", 0x38)), null, new Point(36.5 + i * 2.8 + j % 2 * 1.4, 10.5 + j * 3), 0.75, 0.75);
                    dc.Pop();
                    dc.DrawEllipse(Negro, null, new Point(50, 60), 4.6, 4.6); dc.DrawEllipse(null, Luz, new Point(50, 60), 4.6, 4.6);
                    break;
                case "Control":
                    Piso(dc, 50, 84, 40, 6);
                    Pieza(dc, Geometry.Parse("M32,23 C38,23 40,26 50,26 C60,26 62,23 68,23 C82,23 88,38 93,60 C96,75 90,83 82,80 C74,77 71,64 62,64 H38 C29,64 26,77 18,80 C10,83 4,75 7,60 C12,38 18,23 32,23 Z"));
                    dc.DrawGeometry(Negro, null, Geometry.Combine(Caja(21.5, 37.5, 15, 5, 1.4), Caja(26.5, 32.5, 5, 15, 1.4), GeometryCombineMode.Union, null));
                    foreach (var p in new[] { new Point(71, 33.6), new Point(71, 46.4), new Point(64.6, 40), new Point(77.4, 40) }) dc.DrawEllipse(Negro, null, p, 3.1, 3.1);
                    foreach (double x in new[] { 40.0, 60 }) { dc.DrawEllipse(Negro, null, new Point(x, 53.5), 7, 7); dc.DrawEllipse(null, new Pen(new SolidColorBrush(C("FFFFFF", 0x40)), 0.8), new Point(x, 53), 4.6, 4.6); }
                    break;
                case "Teléfono":
                    Piso(dc, 50, 95, 28, 4);
                    Pieza(dc, Caja(27, 4, 46, 90, 10)); dc.DrawGeometry(Negro, null, Caja(29, 6, 42, 86, 8.2)); dc.DrawGeometry(Brushes.Black, null, Caja(43, 9, 14, 4, 2));
                    break;
                case "Receptor":
                    Piso(dc, 50, 90, 24, 5);
                    dc.DrawGeometry(Paso(0, 0, 1, 0, C("7C818C", 255), 0, C("E4E6EA", 255), 0.35, C("B3B7C0", 255), 0.7, C("6B707B", 255), 1), null, Caja(37, 10, 26, 34, 1.6));
                    dc.DrawGeometry(Negro, null, Caja(42, 19, 5.6, 6, 0.8)); dc.DrawGeometry(Negro, null, Caja(52.4, 19, 5.6, 6, 0.8));
                    Pieza(dc, Caja(31, 41, 38, 48, 8));
                    break;
                default:
                    Piso(dc, 50, 90, 28, 5);
                    dc.DrawEllipse(Paso(0, 0, 0, 1, C("4DA8FF", 255), 0, C("0A6CFF", 255), 1), Canto, new Point(50, 48), 36, 36);
                    dc.DrawGeometry(null, new Pen(Brushes.White, 4.6) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Geometry.Parse("M37,37 L62,59 L50,70 V26 L62,37 L37,59"));
                    break;
            }
            dc.Pop();
        }
    }
}
