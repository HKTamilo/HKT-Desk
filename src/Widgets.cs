using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace HKTDesk
{
    public partial class Widget : Window
    {
        public static readonly List<Widget> Abiertos = new List<Widget>();
        static readonly CultureInfo Es = new CultureInfo("es-CL");

        [DllImport("user32")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32")] static extern int SetWindowLong(IntPtr h, int i, int v);
        [StructLayout(LayoutKind.Sequential)] struct Rect4 { public int L, T, R, B; }
        [DllImport("user32")] static extern IntPtr GetWindow(IntPtr h, uint que);
        [DllImport("user32")] static extern bool GetWindowRect(IntPtr h, out Rect4 r);
        [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32")] static extern bool IsIconic(IntPtr h);
        [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int t);
        [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out Rect4 v, int t);

        /// Si una sola ventana lo cubre entero. Entonces no vale la pena animar nada.
        bool Tapado()
        {
            IntPtr yo = new WindowInteropHelper(this).Handle; Rect4 r, v; int oculta;
            if (yo == IntPtr.Zero || !GetWindowRect(yo, out r)) return false;
            for (IntPtr w = GetWindow(yo, 3); w != IntPtr.Zero; w = GetWindow(w, 3)) // 3: la que está justo encima
            {
                if (!IsWindowVisible(w) || IsIconic(w) || (GetWindowLong(w, -20) & 0x80020) != 0) continue; // las que pueden ser transparentes no cuentan
                if (DwmGetWindowAttribute(w, 14, out oculta, 4) == 0 && oculta != 0) continue; // de otro escritorio o suspendida
                if (DwmGetWindowAttribute(w, 9, out v, 16) == 0 && v.L <= r.L && v.T <= r.T && v.R >= r.R && v.B >= r.B) return true;
            }
            return false;
        }
        [DllImport("kernel32")] static extern bool GetSystemTimes(out long libre, out long nucleo, out long usuario);
        [DllImport("kernel32")] static extern bool GlobalMemoryStatusEx(ref Memoria m);
        [StructLayout(LayoutKind.Sequential)]
        struct Memoria { public uint Tam, Uso; public ulong Total, Libre, a, b, c, d, e; }
        [StructLayout(LayoutKind.Sequential)]
        struct PosVentana { public IntPtr H, Tras; public int X, Y, W, Hh; public uint Flags; }

        public readonly WidgetConf Conf;
        readonly Border marco = new Border { CornerRadius = new CornerRadius(16), Padding = new Thickness(20, 16, 20, 18) };
        readonly DispatcherTimer reloj = new DispatcherTimer();
        readonly DispatcherTimer guardar = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        readonly DispatcherTimer quieto = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        Action tic;

        public static event Action Cambio;

        readonly bool muestra; // solo para la vista previa: no se abre, no guarda y usa datos de ejemplo

        public Widget(WidgetConf c) : this(c, false) { }
        Widget(WidgetConf c, bool ejemplo)
        {
            Conf = c; muestra = ejemplo;
            if (c.Escala < 0.5 || c.Escala > 3) c.Escala = 1;
            Title = "HKT Desk · " + c.Tipo;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            ShowInTaskbar = false; ShowActivated = false; ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            FontFamily = Familia(FuenteDe(c));
            Left = c.X; Top = c.Y;
            Content = marco;
            var dentro = (FrameworkElement)Crear();
            if (c.Tipo != "Foto" && c.Tipo != "Notas" && c.Tipo != "Tareas" && c.Estilo != "tarjeta") dentro.VerticalAlignment = VerticalAlignment.Center;
            var capas = new Grid();
            if (c.Tipo == "Música")
            {
                // Cubre también el relleno del marco.
                var p = marco.Padding;
                imagen.Margin = velo.Margin = new Thickness(-p.Left, -p.Top, -p.Right, -p.Bottom);
                capas.Children.Add(imagen); capas.Children.Add(velo);
            }
            // Sin fondo, una sombra suave separa el texto de la imagen del escritorio.
            if (c.Fondo == "ninguno" && c.Tipo != "Foto") dentro.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 12, ShadowDepth = 1, Direction = 270, Opacity = 0.55 };
            capas.Children.Add(dentro);
            capas.Children.Add(CrearEsquina());
            marco.Child = capas;
            Montar();
            FondoMusica();
            Estilo();
            if (!muestra) ContextMenu = Menu();
            MouseLeftButtonDown += (s, e) =>
            {
                if (Datos.A.WidgetFijos || Mouse.LeftButton != MouseButtonState.Pressed || EmpezarInclinar(e)) return;
                Arrastrar();
            };
            LocationChanged += delegate { if (guia != null && !estirando) Guiar(); };
            guardar.Tick += delegate { guardar.Stop(); Datos.Guardar(); };
            reloj.Tick += delegate { tic(); };
            if (tic != null) { tic(); if (!muestra) reloj.Start(); }
            Closed += delegate { reloj.Stop(); quieto.Stop(); if (guardar.IsEnabled) { guardar.Stop(); Datos.Guardar(); } };
            Loaded += delegate { Ajustar(); Encajar(false); Aparecer(); };
            // DWM ignora el recorte de las esquinas si la ventana aun no se ve o esta cambiando de medida.
            quieto.Tick += delegate { quieto.Stop(); Desenfocar(); };
            ContentRendered += delegate { Reposar(); };
            SizeChanged += delegate
            {
                Reposar();
                // Cambió la escala o el contenido: vuelve a ocupar casillas completas.
                if (!IsLoaded || estirando || Math.Abs(ActualWidth - medida.Width) < 1.5 && Math.Abs(ActualHeight - medida.Height) < 1.5) return;
                Ajustar(); Encajar(false);
            };
        }

        // ---------- animaciones ----------
        // Respeta la opción de Windows que apaga los efectos de animación.
        public static bool Animar { get { return SystemParameters.ClientAreaAnimation; } }

        public static DoubleAnimation Curva(double de, double a, int ms)
        {
            return new DoubleAnimation(de, a, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        }

        void Aparecer()
        {
            if (!Animar || rehecho) return;
            var e = new ScaleTransform(1, 1);
            marco.RenderTransformOrigin = new Point(0.5, 0.5);
            marco.RenderTransform = e;
            marco.BeginAnimation(OpacityProperty, Curva(0, 1, 240));
            e.BeginAnimation(ScaleTransform.ScaleXProperty, Curva(0.94, 1, 280));
            e.BeginAnimation(ScaleTransform.ScaleYProperty, Curva(0.94, 1, 280));
        }

        void Desaparecer()
        {
            var fuente = PresentationSource.FromVisual(this) as HwndSource;
            if (!Animar || fuente == null) { Close(); return; }
            quieto.Stop();
            if (desenfocado) HKTDesk.Vidrio.Aplicar(fuente.Handle, false, false); // el desenfoque no se puede desvanecer
            IsHitTestVisible = false;
            var s = Curva(1, 0, 160);
            s.Completed += delegate { Close(); };
            marco.BeginAnimation(OpacityProperty, s);
        }

        static Brush Hacia(Brush actual, Color c)
        {
            var b = actual as SolidColorBrush;
            if (!Animar || b == null || b.IsFrozen) return new SolidColorBrush(c);
            b.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(c, TimeSpan.FromMilliseconds(260)));
            return b;
        }

        // ---------- espacios ----------
        Size medida;
        Rect? casilla;
        Guia guia;

        /// Estira el widget hasta completar casillas, para que todos queden alineados.
        public Size Ajustar()
        {
            var s = Natural();
            medida = Rejilla.Completar(new Size(s.Width * Conf.Escala, s.Height * Conf.Escala));
            marco.MinWidth = medida.Width / Conf.Escala; marco.MinHeight = medida.Height / Conf.Escala;
            Proyectar();
            return medida;
        }

        /// Lo que ocupa el contenido a escala 1, sin estirar.
        Size Natural()
        {
            marco.MinWidth = marco.MinHeight = 0;
            marco.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return new Size(marco.DesiredSize.Width / Conf.Escala, marco.DesiredSize.Height / Conf.Escala);
        }

        // ---------- tamaño ----------
        const double EscalaMin = 0.5, EscalaMax = 3;
        bool estirando;
        double escalaAntes;
        Size natural, tamañoAntes;
        Rect? destino;
        Point origen;

        /// Tirador de la esquina inferior derecha. Aparece al pasar el mouse por el widget.
        UIElement CrearEsquina()
        {
            var arco = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M16,4 A12,12 0 0 1 4,16"), StrokeThickness = 3, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 6, 6)
            };
            arco.SetBinding(System.Windows.Shapes.Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground") { Source = this });
            var p = marco.Padding;
            var g = new Grid
            {
                Width = 32, Height = 32, Background = Brushes.Transparent, Cursor = Cursors.SizeNWSE, Opacity = 0, ToolTip = "Arrastra para cambiar el tamaño",
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, -p.Right, -p.Bottom)
            };
            g.Children.Add(arco);
            Action<double> ver = o => { if (Animar) g.BeginAnimation(OpacityProperty, Curva(g.Opacity, o, 140)); else g.Opacity = o; };
            MouseEnter += delegate { g.Visibility = Datos.A.WidgetFijos ? Visibility.Collapsed : Visibility.Visible; ver(0.8); };
            MouseLeave += delegate { if (!estirando) ver(0); };
            g.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true; // si no, también movería el widget
                if (!g.CaptureMouse()) return;
                origen = PuntoPantalla(e);
                EmpezarTamaño();
            };
            g.MouseMove += (s, e) => { if (estirando) Estirar(PuntoPantalla(e) - origen); };
            g.MouseLeftButtonUp += (s, e) => { e.Handled = true; g.ReleaseMouseCapture(); };
            g.LostMouseCapture += delegate { TerminarTamaño(); if (!IsMouseOver) ver(0); };
            return g;
        }

        Point PuntoPantalla(MouseEventArgs e)
        {
            var p = PointToScreen(e.GetPosition(this));
            return PresentationSource.FromVisual(this).CompositionTarget.TransformFromDevice.Transform(p);
        }

        void EmpezarTamaño()
        {
            BeginAnimation(LeftProperty, null); BeginAnimation(TopProperty, null);
            escalaAntes = Conf.Escala; tamañoAntes = medida;
            estirando = true; destino = null;
            natural = Natural();
            guia = new Guia();
        }

        void Estirar(Vector v)
        {
            if (destino == null && v.Length < 5) return; // un clic no es arrastrar
            double k = (tamañoAntes.Width + v.X + tamañoAntes.Height + v.Y) / (tamañoAntes.Width + tamañoAntes.Height);
            double e = Math.Max(EscalaMin, Math.Min(EscalaMax, escalaAntes * k));
            var otros = Ocupados();
            Rect? r = null;
            // Si no cabe tan grande, crece hasta donde haya espacio.
            for (; r == null; e = Math.Max(escalaAntes, e - 0.05))
            {
                var t = Rejilla.Completar(new Size(natural.Width * e, natural.Height * e));
                r = casilla == null ? Rejilla.Cercano(new Rect(new Point(Left, Top), t), otros) : Rejilla.Junto(casilla.Value, t, otros);
                if (r != null || e <= escalaAntes) break;
            }
            if (r == null) return;
            destino = r;
            Conf.Escala = e;
            marco.LayoutTransform = new ScaleTransform(e, e);
            guia.Poner(r.Value);
            if (!guia.IsVisible) guia.Show();
        }

        void TerminarTamaño()
        {
            if (!estirando) return;
            guia.Close(); guia = null;
            if (destino != null)
            {
                // El contenido llena las casillas elegidas.
                var d = destino.Value;
                Conf.Escala = Math.Max(EscalaMin, Math.Min(EscalaMax, Math.Min(d.Width / natural.Width, d.Height / natural.Height)));
                Left = d.X; Top = d.Y;
            }
            else Conf.Escala = escalaAntes;
            Estilo();
            Ajustar();
            estirando = false;
            Encajar(true);
            Conf.X = casilla == null ? Left : casilla.Value.X; Conf.Y = casilla == null ? Top : casilla.Value.Y;
            Datos.Guardar();
        }

        List<Rect> Ocupados() { return Abiertos.Where(o => o != this && o.casilla != null).Select(o => o.casilla.Value).ToList(); }

        /// Lleva el widget al espacio libre más cercano a donde está.
        public void Encajar(bool suave)
        {
            Ir(Rejilla.Cercano(new Rect(new Point(Left, Top), medida), Ocupados()), suave);
        }

        void Ir(Rect? r, bool suave)
        {
            if (r == null) return; // no queda ningún espacio: se queda donde está
            casilla = r;
            double x = Left, y = Top;
            Left = r.Value.X; Top = r.Value.Y;
            if (!suave || !Animar) return;
            var ax = Curva(x, Left, 180); ax.FillBehavior = FillBehavior.Stop; BeginAnimation(LeftProperty, ax);
            var ay = Curva(y, Top, 180); ay.FillBehavior = FillBehavior.Stop; BeginAnimation(TopProperty, ay);
        }

        void Arrastrar()
        {
            BeginAnimation(LeftProperty, null); BeginAnimation(TopProperty, null);
            guia = new Guia();
            Guiar();
            try { DragMove(); }
            finally { guia.Close(); guia = null; }
            Encajar(true);
            Conf.X = casilla == null ? Left : casilla.Value.X; Conf.Y = casilla == null ? Top : casilla.Value.Y;
            Datos.Guardar();
        }

        void Guiar()
        {
            var r = Rejilla.Cercano(new Rect(new Point(Left, Top), medida), Ocupados());
            if (r == null) return;
            guia.Poner(r.Value);
            // Con un simple clic no aparece.
            if (!guia.IsVisible && casilla != null && (new Point(Left, Top) - casilla.Value.TopLeft).Length > 6) guia.Show();
        }

        // ---------- fondo del widget de música ----------
        readonly Border imagen = new Border(), velo = new Border();
        BitmapSource caratula;

        /// Conf.Dato guarda el fondo: vacío, "caratula" o la ruta de una imagen.
        void FondoMusica()
        {
            if (Conf.Tipo != "Música") return;
            if (Conf.Estilo == "tarjeta" && Conf.Dato == "caratula") { velo.Visibility = Visibility.Collapsed; return; } // la tarjeta saca su propio tono
            BitmapSource b = null;
            try
            {
                if (Conf.Dato == "caratula") b = caratula == null ? null : Desenfocada(caratula);
                else if (!string.IsNullOrEmpty(Conf.Dato)) b = Imagen(Conf.Dato);
            }
            catch (Exception) { } // la imagen se movió o no se puede leer: queda el color
            imagen.Background = b == null ? null : new ImageBrush(b) { Stretch = Stretch.UniformToFill };
            velo.Visibility = b == null ? Visibility.Collapsed : Visibility.Visible;
            if (b != null && Animar) imagen.BeginAnimation(OpacityProperty, Curva(0, 1, 400));
        }

        public void CambiarFondoMusica(string dato)
        {
            Conf.Dato = dato;
            FondoMusica();
            Datos.Guardar();
            if (Cambio != null) Cambio();
        }

        public void ElegirFondoMusica()
        {
            string f = Principal.Archivo("Imágenes|*.jpg;*.jpeg;*.png;*.bmp");
            if (f != null) CambiarFondoMusica(f);
        }

        static BitmapImage Imagen(string ruta)
        {
            var b = new BitmapImage();
            b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelWidth = 900; b.UriSource = new Uri(ruta); b.EndInit();
            b.Freeze();
            return b;
        }

        /// Se desenfoca una sola vez, en pequeño: mucho más liviano que un efecto en vivo.
        static BitmapSource Desenfocada(BitmapSource b)
        {
            const int w = 240, h = 120, m = 40;
            var i = new Image { Source = b, Stretch = Stretch.UniformToFill, Width = w + 2 * m, Height = h + 2 * m, Effect = new System.Windows.Media.Effects.BlurEffect { Radius = 28 } };
            var c = new Canvas { Width = w, Height = h, ClipToBounds = true };
            Canvas.SetLeft(i, -m); Canvas.SetTop(i, -m);
            c.Children.Add(i);
            c.Measure(new Size(w, h)); c.Arrange(new Rect(0, 0, w, h));
            var r = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            r.Render(c);
            r.Freeze();
            return r;
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            IntPtr h = new WindowInteropHelper(this).Handle;
            SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x80); // fuera de Alt+Tab
            HwndSource.FromHwnd(h).AddHook(AlFondo);
        }

        // Siempre detrás de las demás ventanas, sobre el escritorio.
        public static IntPtr AlFondo(IntPtr h, int m, IntPtr w, IntPtr l, ref bool listo)
        {
            if (m == 0x46)
            {
                var p = (PosVentana)Marshal.PtrToStructure(l, typeof(PosVentana));
                p.Tras = new IntPtr(1);
                p.Flags &= ~4u;
                Marshal.StructureToPtr(p, l, false);
            }
            return IntPtr.Zero;
        }

        public static Color Rgb(string s) { return (Color)ColorConverter.ConvertFromString("#" + s); }

        public void Estilo()
        {
            var f = Rgb(Datos.A.WidgetFondo);
            // Con alfa 0 la ventana dejaría de recibir clics.
            bool vidrio = ConVidrio;
            f.A = (byte)(Conf.Fondo == "ninguno" ? 1 : Conf.Fondo == "solido" ? 255 : Math.Max(1, Datos.A.WidgetOpacidad * 255 / 100));
            if (!vidrio) marco.Background = Hacia(marco.Background, f);
            Foreground = Hacia(Foreground, Rgb(Conf.Color != null && Conf.Estilo != "apilado" && Conf.Estilo != "tarjeta" ? Conf.Color : Datos.A.WidgetTexto));
            marco.LayoutTransform = new ScaleTransform(Conf.Escala, Conf.Escala);
            marco.CornerRadius = new CornerRadius(vidrio ? HKTDesk.Vidrio.Radio / Conf.Escala : 16);
            // El velo usa el color de fondo elegido, para que el texto se lea sobre cualquier imagen.
            imagen.CornerRadius = velo.CornerRadius = marco.CornerRadius;
            var v = f; v.A = 0x8C; velo.Background = new SolidColorBrush(v);
            marco.BorderThickness = new Thickness(vidrio ? 1 : 0);
            marco.BorderBrush = vidrio ? HKTDesk.Vidrio.Borde() : null;
            if (vidrio)
            {
                f.A = (byte)(f.A * 0.45); // el tinte baja para que se note lo de atrás
                marco.Background = new DrawingBrush(new DrawingGroup
                {
                    Children = {
                        new GeometryDrawing(new SolidColorBrush(f), null, new RectangleGeometry(new Rect(0, 0, 1, 1))),
                        new GeometryDrawing(HKTDesk.Vidrio.Brillo(), null, new RectangleGeometry(new Rect(0, 0, 1, 1))) }
                }) { Stretch = Stretch.Fill };
            }
            Reposar();
        }

        bool ConVidrio { get { return Datos.A.Vidrio && Conf.Fondo == null && !Inclinado; } }

        void Reposar() { quieto.Stop(); quieto.Start(); }

        bool desenfocado;
        void Desenfocar()
        {
            var fuente = PresentationSource.FromVisual(this) as HwndSource;
            if (fuente == null || !IsVisible || (!ConVidrio && !desenfocado)) return;
            desenfocado = ConVidrio;
            HKTDesk.Vidrio.Aplicar(fuente.Handle, desenfocado, true);
        }

        ContextMenu Menu()
        {
            var m = new ContextMenu();
            foreach (var t in new[] { new { N = "Pequeño", E = 0.8 }, new { N = "Mediano", E = 1.0 }, new { N = "Grande", E = 1.4 }, new { N = "Enorme", E = 2.0 } })
            {
                var i = new MenuItem { Header = t.N };
                double e = t.E;
                i.Click += delegate { Conf.Escala = e; Estilo(); Datos.Guardar(); };
                m.Items.Add(i);
            }
            m.Items.Insert(0, new Separator());
            var editar = new MenuItem { Header = "Personalizar…", FontWeight = FontWeights.SemiBold };
            editar.Click += delegate { Principal.Actual.Personalizar(this); };
            m.Items.Insert(0, editar);
            var diseños = Diseños(Conf.Tipo);
            if (diseños.Length > 0) m.Items.Add(new Separator());
            for (int k = 0; k < diseños.Length; k += 2)
            {
                string estilo = diseños[k + 1];
                var i = new MenuItem { Header = diseños[k], IsChecked = Conf.Estilo == estilo };
                i.Click += delegate { Estilar(estilo); };
                m.Items.Add(i);
            }
            if (Conf.Tipo == "Música")
            {
                m.Items.Add(new Separator());
                var opciones = new[] { new { N = "Sin imagen de fondo", F = new Action(() => CambiarFondoMusica(null)) },
                    new { N = "Carátula de fondo", F = new Action(() => CambiarFondoMusica("caratula")) }, new { N = "Elegir imagen de fondo…", F = new Action(ElegirFondoMusica) } };
                foreach (var o in opciones)
                {
                    var i = new MenuItem { Header = o.N };
                    var f = o.F;
                    i.Click += delegate { f(); };
                    m.Items.Add(i);
                }
            }
            if (Conf.Tipo == "Clima" || Conf.Tipo == "Cuenta regresiva")
            {
                m.Items.Add(new Separator());
                var i = new MenuItem { Header = Conf.Tipo == "Clima" ? "Cambiar ciudad…" : "Cambiar nombre o fecha…" };
                i.Click += delegate { Principal.Actual.Mostrar(); Principal.Actual.Configurar(Conf.Tipo, Conf.Dato ?? "", s => { Conf.Dato = s; Rehacer(); }); };
                m.Items.Add(i);
            }
            m.Items.Add(new Separator());
            var q = new MenuItem { Header = "Quitar widget" };
            q.Click += delegate { Quitar(); };
            m.Items.Add(q);
            return m;
        }

        public void Quitar()
        {
            Abiertos.Remove(this);
            Datos.A.Widgets.Remove(Conf);
            Desaparecer();
            Datos.Guardar();
            if (Cambio != null) Cambio();
        }

        TextBlock Texto(double tam, double opacidad)
        {
            var t = new TextBlock { FontSize = tam, Opacity = opacidad };
            t.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding("Foreground") { Source = this });
            return t;
        }

        UIElement Crear()
        {
            switch (Conf.Tipo)
            {
                case "Reloj": return CrearReloj();
                case "Calendario": return CrearCalendario();
                case "Música": return Conf.Estilo == "tarjeta" ? CrearTarjeta() : CrearMusica();
                case "Letra": return CrearLetra();
                case "Sistema": return CrearSistema();
                case "Notas": return CrearNotas();
                case "GitHub": return CrearGitHub();
                case "Clima": return CrearClima();
                case "Temporizador": return CrearTemporizador();
                case "Tareas": return CrearTareas();
                case "Cuenta regresiva": return CrearCuenta();
                case "Horas del mundo": return CrearMundo();
                case "Red": return CrearRed();
                case "Año": return CrearAño();
                case "Claude": return CrearClaude();
                default: return CrearFoto();
            }
        }

        /// Cambia el diseño del widget sin moverlo de su lugar.
        public void Estilar(string estilo)
        {
            if (Conf.Estilo == estilo) return;
            Conf.Estilo = estilo;
            if (Conf.Tipo == "Letra") Conf.Fuente = null;
            if (estilo == "tarjeta" && Conf.Dato == null) Conf.Dato = "caratula";
            Rehacer();
        }

        static bool rehaciendo;
        readonly bool rehecho = rehaciendo; // al editarlo cambia en su sitio, sin volver a aparecer

        internal void Rehacer()
        {
            Abiertos.Remove(this);
            rehaciendo = true;
            try { Abrir(Conf); } finally { rehaciendo = false; }
            Close();
            Datos.Guardar();
            if (Cambio != null) Cambio();
        }

        UIElement CrearAnalogo()
        {
            const double L = 176;
            var c = new Canvas { Width = L, Height = L };
            Func<double, double, double, double, double, System.Windows.Shapes.Line> raya = (y1, y2, grosor, opacidad, angulo) =>
            {
                var l = new System.Windows.Shapes.Line { X1 = L / 2, X2 = L / 2, Y1 = y1, Y2 = y2, StrokeThickness = grosor, Opacity = opacidad, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, RenderTransform = new RotateTransform(angulo, L / 2, L / 2) };
                l.SetBinding(System.Windows.Shapes.Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground") { Source = this });
                c.Children.Add(l);
                return l;
            };
            for (int i = 0; i < 60; i++) if (i % 5 == 0) raya(4, i % 15 == 0 ? 17 : 12, 3, i % 15 == 0 ? 0.95 : 0.6, i * 6); else raya(4, 7, 1.4, 0.3, i * 6);
            var hora = (RotateTransform)raya(L / 2 + 8, 46, 6, 1, 0).RenderTransform;
            var minuto = (RotateTransform)raya(L / 2 + 8, 22, 4, 1, 0).RenderTransform;
            var aguja = raya(L / 2 + 18, 16, 1.8, 1, 0);
            var rojo = new SolidColorBrush(Rgb("FF5A36"));
            aguja.Stroke = rojo;
            var segundo = (RotateTransform)aguja.RenderTransform;
            var centro = new System.Windows.Shapes.Ellipse { Width = 9, Height = 9, Fill = rojo };
            Canvas.SetLeft(centro, L / 2 - 4.5); Canvas.SetTop(centro, L / 2 - 4.5);
            c.Children.Add(centro);
            reloj.Interval = TimeSpan.FromSeconds(1);
            tic = delegate
            {
                var t = DateTime.Now;
                hora.Angle = t.Hour % 12 * 30 + t.Minute * 0.5; minuto.Angle = t.Minute * 6 + t.Second * 0.1; segundo.Angle = t.Second * 6;
            };
            return c;
        }

        UIElement CrearReloj()
        {
            if (Conf.Estilo == "analogo") return CrearAnalogo();
            if (Conf.Estilo == "apilado") return CrearApilado();
            var p = new StackPanel();
            var h = Texto(64, 1); h.FontWeight = FontWeights.Light;
            Typography.SetNumeralAlignment(h, FontNumeralAlignment.Tabular);
            var f = Texto(16, 0.75);
            p.Children.Add(h); if (!Conf.SinFecha) p.Children.Add(f);
            reloj.Interval = TimeSpan.FromSeconds(1);
            tic = delegate
            {
                h.Text = DateTime.Now.ToString(Conf.Segundos ? "HH:mm:ss" : "HH:mm");
                f.Text = DateTime.Now.ToString("dddd d 'de' MMMM", Es);
            };
            return p;
        }

        UIElement CrearCalendario()
        {
            var g = new Grid { Width = 238 };
            DateTime hecho = DateTime.MinValue;
            reloj.Interval = TimeSpan.FromSeconds(30);
            tic = delegate
            {
                DateTime hoy = DateTime.Today;
                if (hoy == hecho) return;
                hecho = hoy;
                g.Children.Clear(); g.RowDefinitions.Clear(); g.ColumnDefinitions.Clear();
                for (int i = 0; i < 7; i++) g.ColumnDefinitions.Add(new ColumnDefinition());
                for (int i = 0; i < 8; i++) g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(i == 0 ? 34 : 29) });
                var t = Texto(17, 1); t.Text = hoy.ToString("MMMM yyyy", Es); t.FontWeight = FontWeights.SemiBold;
                Grid.SetColumnSpan(t, 7); g.Children.Add(t);
                for (int i = 0; i < 7; i++) Celda(g, "LMXJVSD".Substring(i, 1), 1, i, 0.55, false);
                var d = new DateTime(hoy.Year, hoy.Month, 1);
                int fila = 2;
                for (; d.Month == hoy.Month; d = d.AddDays(1))
                {
                    int col = ((int)d.DayOfWeek + 6) % 7;
                    if (col == 0 && d.Day > 1) fila++;
                    Celda(g, d.Day.ToString(), fila, col, 1, d == hoy);
                }
            };
            return g;
        }

        void Celda(Grid g, string s, int fila, int col, double op, bool hoy)
        {
            var t = Texto(13, op);
            t.Text = s; t.HorizontalAlignment = HorizontalAlignment.Center; t.VerticalAlignment = VerticalAlignment.Center;
            var b = new Border { Child = t, Width = 27, Height = 27, CornerRadius = new CornerRadius(14) };
            if (hoy) { b.BorderThickness = new Thickness(1.5); b.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("Foreground") { Source = this }); t.FontWeight = FontWeights.Bold; }
            Grid.SetRow(b, fila); Grid.SetColumn(b, col);
            g.Children.Add(b);
        }

        UIElement CrearMusica()
        {
            var m = new Musica();
            var g = new Grid { Width = 300 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            Arte arte = Conf.Estilo == "vinilo" ? (Arte)new Vinilo() : new Pelota();
            arte.Margin = new Thickness(-8, -6, 8, -8);
            var titulo = Texto(16, 1); titulo.FontWeight = FontWeights.SemiBold; titulo.TextTrimming = TextTrimming.CharacterEllipsis;
            var artista = Texto(13, 0.75); artista.TextTrimming = TextTrimming.CharacterEllipsis; artista.Margin = new Thickness(0, 1, 0, 8);
            var botones = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-9, 0, 0, 0) };
            System.Windows.Shapes.Path figura, otra;
            Func<System.Threading.Tasks.Task> refrescar = null;
            var antes = BotonMusica("Anterior", "M2,1 H4 V15 H2 Z M15,1 V15 L5,8 Z", out otra);
            var centro = BotonMusica("Reproducir o pausar", Musica.IconoPlay, out figura);
            var luego = BotonMusica("Siguiente", "M1,1 L11,8 L1,15 Z M12,1 H14 V15 H12 Z", out otra);
            antes.Click += async delegate { try { await m.Anterior(); } catch (Exception) { } };
            centro.Click += async delegate { try { await m.Alternar(); await refrescar(); } catch (Exception) { } };
            luego.Click += async delegate { try { await m.Siguiente(); } catch (Exception) { } };
            botones.Children.Add(antes); botones.Children.Add(centro); botones.Children.Add(luego);
            var onda = new Onda { Width = 84, Height = 24, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            onda.SetBinding(Vivo.PincelProperty, new System.Windows.Data.Binding("Foreground") { Source = this });
            botones.Children.Add(onda);
            var textos = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            textos.Children.Add(titulo); textos.Children.Add(artista); textos.Children.Add(botones);
            Grid.SetColumn(textos, 1);
            g.Children.Add(arte); g.Children.Add(textos);

            if (muestra)
            {
                titulo.Text = "Tu canción"; artista.Text = "Spotify, YouTube y más";
                arte.Imagen = Paisaje(); arte.Pincel = new SolidColorBrush(Rgb("F0506E"));
                figura.Data = Geometry.Parse(Musica.IconoPausa);
                onda.Ejemplo();
                return g;
            }

            bool ocupado = false, primera = true;
            refrescar = async delegate
            {
                if (ocupado) return;
                ocupado = true;
                try
                {
                    if (await m.Actualizar() || primera)
                    {
                        primera = false;
                        titulo.Text = m.HaySesion ? (string.IsNullOrEmpty(m.Titulo) ? "Sin título" : m.Titulo) : "Nada sonando";
                        artista.Text = m.HaySesion ? m.Artista : "Pon música en Spotify o YouTube";
                        arte.Imagen = caratula = m.Caratula;
                        if (Conf.Dato == "caratula") FondoMusica();
                        // Los anillos toman el color de la carátula; sin ella, el del texto.
                        if (m.Caratula != null) arte.Pincel = new SolidColorBrush(Musica.Dominante(m.Caratula));
                        else arte.SetBinding(Vivo.PincelProperty, new System.Windows.Data.Binding("Foreground") { Source = this });
                        if (Animar) { arte.BeginAnimation(OpacityProperty, Curva(0, 1, 260)); titulo.BeginAnimation(OpacityProperty, Curva(0, 1, 260)); }
                    }
                    figura.Data = Musica.Icono(m.Sonando);
                    onda.Sonando = arte.Sonando = m.Sonando && !Tapado();
                    botones.IsEnabled = m.HaySesion;
                    botones.Opacity = m.HaySesion ? 1 : 0.35;
                }
                catch (Exception) { titulo.Text = "Sin control de música"; artista.Text = "Windows no respondió. Reintentando…"; primera = true; }
                finally { ocupado = false; }
            };
            reloj.Interval = TimeSpan.FromSeconds(1);
            tic = delegate { refrescar(); };
            return g;
        }

        Button BotonMusica(string nombre, string dibujo, out System.Windows.Shapes.Path figura)
        {
            figura = new System.Windows.Shapes.Path { Data = Geometry.Parse(dibujo), Width = 16, Height = 16 };
            figura.SetBinding(System.Windows.Shapes.Shape.FillProperty, new System.Windows.Data.Binding("Foreground") { Source = this });
            var b = new Button { Content = figura, Cursor = Cursors.Hand, ToolTip = nombre };
            b.Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(
                "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>" +
                "<Border x:Name='b' Width='34' Height='30' CornerRadius='8' Background='#01000000'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>" +
                "<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='#30808080'/></Trigger>" +
                "<Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.6'/></Trigger></ControlTemplate.Triggers></ControlTemplate>");
            System.Windows.Automation.AutomationProperties.SetName(b, nombre);
            return b;
        }

        UIElement CrearSistema()
        {
            var p = new StackPanel { Width = 220 };
            var cpu = Medidor(p, "Procesador"); var ram = Medidor(p, "Memoria"); var disco = Medidor(p, "Disco " + Path.GetPathRoot(Environment.SystemDirectory).TrimEnd('\\'));
            long l0 = 0, t0 = 0;
            reloj.Interval = TimeSpan.FromSeconds(2);
            tic = delegate
            {
                long l, n, u;
                GetSystemTimes(out l, out n, out u);
                long t = n + u; // el tiempo de núcleo ya incluye el inactivo
                if (t0 > 0 && t > t0) cpu(100.0 * (1 - (double)(l - l0) / (t - t0)), "");
                l0 = l; t0 = t;
                if (muestra) cpu(14, "");
                var m = new Memoria { Tam = 64 };
                GlobalMemoryStatusEx(ref m);
                double gb = 1073741824.0;
                ram(m.Uso, string.Format(Es, "{0:0.0} de {1:0} GB", (m.Total - m.Libre) / gb, m.Total / gb));
                var d = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory));
                disco(100.0 * (d.TotalSize - d.AvailableFreeSpace) / d.TotalSize, string.Format(Es, "{0:0} GB libres", d.AvailableFreeSpace / gb));
            };
            return p;
        }

        Action<double, string> Medidor(StackPanel p, string nombre)
        {
            var fila = new DockPanel { Margin = new Thickness(0, p.Children.Count == 0 ? 0 : 14, 0, 6) };
            var v = Texto(13, 0.75); DockPanel.SetDock(v, Dock.Right);
            var n = Texto(13, 1); n.Text = nombre;
            fila.Children.Add(v); fila.Children.Add(n);
            var barra = new Border { Height = 5, CornerRadius = new CornerRadius(2.5), HorizontalAlignment = HorizontalAlignment.Left };
            barra.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Foreground") { Source = this });
            var riel = new Grid();
            var fondo = new Border { Height = 5, CornerRadius = new CornerRadius(2.5), Opacity = 0.18 };
            fondo.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Foreground") { Source = this });
            riel.Children.Add(fondo); riel.Children.Add(barra);
            p.Children.Add(fila); p.Children.Add(riel);
            return (x, extra) =>
            {
                x = Math.Max(0, Math.Min(100, x));
                barra.Width = 220 * x / 100;
                v.Text = extra == "" ? Math.Round(x) + " %" : extra;
            };
        }

        UIElement CrearNotas()
        {
            var t = new TextBox
            {
                Text = muestra ? "Ideas para hoy\n· Probar el efecto genio\n· Cambiar el fondo" : Datos.A.Notas ?? "", Width = 240, MinHeight = 130, MaxHeight = 420, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), FontSize = 15,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            t.SetBinding(TextBox.ForegroundProperty, new System.Windows.Data.Binding("Foreground") { Source = this });
            t.SetBinding(TextBox.CaretBrushProperty, new System.Windows.Data.Binding("Foreground") { Source = this });
            if (!muestra) t.TextChanged += delegate { Datos.A.Notas = t.Text; guardar.Stop(); guardar.Start(); };
            var p = new StackPanel();
            var c = Texto(13, 0.6); c.Text = "Notas"; c.Margin = new Thickness(2, 0, 0, 8);
            p.Children.Add(c); p.Children.Add(t);
            return p;
        }

        UIElement CrearGitHub()
        {
            var p = new StackPanel { Width = 250 };
            var c = Texto(13, 0.6); c.Text = "GitHub · " + Conf.Dato; c.Margin = new Thickness(0, 0, 0, 10);
            var lista = new StackPanel();
            var estado = Texto(13, 0.75); estado.Text = "Cargando…"; estado.TextWrapping = TextWrapping.Wrap;
            p.Children.Add(c); p.Children.Add(lista); p.Children.Add(estado);
            Action<string, string> poner = (nombre, cuando) =>
            {
                var fila = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };
                var hace = Texto(12, 0.65); hace.Text = cuando; hace.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(hace, Dock.Right);
                var n = Texto(14, 1); n.Text = nombre; n.TextTrimming = TextTrimming.CharacterEllipsis; n.Margin = new Thickness(0, 0, 10, 0);
                fila.Children.Add(hace); fila.Children.Add(n);
                lista.Children.Add(fila);
            };
            if (muestra)
            {
                poner("mi-proyecto", "hace 2 h"); poner("pagina-web", "hace 3 días"); poner("notas", "hace 8 días"); poner("experimentos", "hace 20 días");
                estado.Visibility = Visibility.Collapsed;
                return p;
            }
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            reloj.Interval = TimeSpan.FromMinutes(15); // sin cuenta, GitHub permite 60 consultas por hora
            tic = delegate
            {
                var w = new WebClient { Encoding = System.Text.Encoding.UTF8 };
                w.Headers.Add("User-Agent", "HKT-Desk");
                w.DownloadStringCompleted += (s, e) =>
                {
                    w.Dispose();
                    if (e.Error != null)
                    {
                        var r = e.Error is WebException ? ((WebException)e.Error).Response as HttpWebResponse : null;
                        estado.Text = r != null && r.StatusCode == HttpStatusCode.NotFound ? "Ese usuario no existe" : "Sin conexión con GitHub. Reintento en 15 minutos.";
                        return;
                    }
                    var repos = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<List<Dictionary<string, object>>>(e.Result);
                    lista.Children.Clear();
                    foreach (var r in repos) poner(Convert.ToString(r["name"]), Hace(Convert.ToString(r["pushed_at"])));
                    estado.Text = repos.Count == 0 ? "Sin repositorios públicos" : "";
                    estado.Visibility = estado.Text == "" ? Visibility.Collapsed : Visibility.Visible;
                };
                w.DownloadStringAsync(new Uri("https://api.github.com/users/" + Uri.EscapeDataString(Conf.Dato ?? "") + "/repos?sort=pushed&per_page=5"));
            };
            return p;
        }

        static string Hace(string fecha)
        {
            DateTime d;
            if (!DateTime.TryParse(fecha, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out d)) return "";
            var t = DateTime.UtcNow - d;
            if (t.TotalMinutes < 60) return "hace " + Math.Max(1, (int)t.TotalMinutes) + " min";
            if (t.TotalHours < 24) return "hace " + (int)t.TotalHours + " h";
            if (t.TotalDays < 60) return "hace " + (int)t.TotalDays + (t.TotalDays < 2 ? " día" : " días");
            return "hace " + (int)(t.TotalDays / 30) + " meses";
        }

        UIElement CrearFoto()
        {
            marco.Padding = new Thickness(6);
            try
            {
                var b = muestra ? Paisaje() : Imagen(Conf.Dato);
                // Tres casillas de ancho; el alto es el que mejor calza con la foto, que rellena el marco.
                double w = 280, h = Math.Max(1, Math.Round((w * b.PixelHeight / b.PixelWidth + 26) / 102)) * 102 - 26;
                return new Border { MinWidth = w, MinHeight = h, CornerRadius = new CornerRadius(11), Background = new ImageBrush(b) { Stretch = Stretch.UniformToFill } };
            }
            catch (Exception)
            {
                var t = Texto(14, 0.8); t.Text = "No encuentro la imagen"; t.Margin = new Thickness(20);
                return t;
            }
        }

        // ---------- conjunto ----------
        public static void Abrir(WidgetConf c)
        {
            var w = new Widget(c);
            Abiertos.Add(w);
            w.Show();
        }

        public static void Agregar(string tipo, string dato, string estilo)
        {
            var c = Nuevo(tipo, dato, estilo);
            Datos.A.Widgets.Add(c);
            Abrir(c);
            Abiertos.Last().Acomodar();
            Datos.Guardar();
            if (Cambio != null) Cambio();
        }

        void Acomodar()
        {
            Ajustar();
            Ir(Rejilla.Primero(medida, Ocupados()), false);
            Conf.X = Left; Conf.Y = Top;
        }

        /// Cierra los abiertos sin borrarlos de los ajustes y abre los del perfil recién cargado.
        public static void Recargar()
        {
            foreach (var w in Abiertos.ToList()) w.Close();
            Abiertos.Clear();
            AbrirGuardados();
        }

        public static void AbrirGuardados() { foreach (var c in Datos.A.Widgets.ToList()) Abrir(c); }
        public static void Repintar() { foreach (var w in Abiertos) w.Estilo(); }
        public static void QuitarTodos() { foreach (var w in Abiertos.ToList()) w.Quitar(); }
    }
}
