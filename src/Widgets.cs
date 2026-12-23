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
    public class Widget : Window
    {
        public static readonly string[] Tipos = { "Reloj", "Calendario", "Música", "Sistema", "Notas", "GitHub", "Foto" };
        public static readonly List<Widget> Abiertos = new List<Widget>();
        static readonly CultureInfo Es = new CultureInfo("es-CL");

        [DllImport("user32")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32")] static extern int SetWindowLong(IntPtr h, int i, int v);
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

        public Widget(WidgetConf c)
        {
            Conf = c;
            if (c.Escala < 0.5 || c.Escala > 3) c.Escala = 1;
            Title = "HKT Desk · " + c.Tipo;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            ShowInTaskbar = false; ShowActivated = false; ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI");
            Left = c.X; Top = c.Y;
            Content = marco;
            marco.Child = Crear();
            Estilo();
            ContextMenu = Menu();
            MouseLeftButtonDown += delegate
            {
                if (Datos.A.WidgetFijos || Mouse.LeftButton != MouseButtonState.Pressed) return;
                DragMove();
                Conf.X = Left; Conf.Y = Top;
                Datos.Guardar();
            };
            guardar.Tick += delegate { guardar.Stop(); Datos.Guardar(); };
            reloj.Tick += delegate { tic(); };
            if (tic != null) { tic(); reloj.Start(); }
            Closed += delegate { reloj.Stop(); quieto.Stop(); if (guardar.IsEnabled) { guardar.Stop(); Datos.Guardar(); } };
            Loaded += delegate { TraerAPantalla(); Aparecer(); };
            // DWM ignora el recorte de las esquinas si la ventana aun no se ve o esta cambiando de medida.
            quieto.Tick += delegate { quieto.Stop(); Desenfocar(); };
            ContentRendered += delegate { Reposar(); };
            SizeChanged += delegate { Reposar(); };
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
            if (!Animar) return;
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

        // Si se desconectó un monitor, el widget no puede quedar fuera de vista.
        void TraerAPantalla()
        {
            double x0 = SystemParameters.VirtualScreenLeft, y0 = SystemParameters.VirtualScreenTop;
            double x1 = x0 + SystemParameters.VirtualScreenWidth, y1 = y0 + SystemParameters.VirtualScreenHeight;
            Left = Math.Max(x0, Math.Min(Left, x1 - ActualWidth));
            Top = Math.Max(y0, Math.Min(Top, y1 - ActualHeight));
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            IntPtr h = new WindowInteropHelper(this).Handle;
            SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x80); // fuera de Alt+Tab
            HwndSource.FromHwnd(h).AddHook(Proc);
        }

        // Siempre detrás de las demás ventanas, sobre el escritorio.
        IntPtr Proc(IntPtr h, int m, IntPtr w, IntPtr l, ref bool listo)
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
            f.A = (byte)Math.Max(1, Datos.A.WidgetOpacidad * 255 / 100);
            if (!Datos.A.Vidrio) marco.Background = Hacia(marco.Background, f);
            Foreground = Hacia(Foreground, Rgb(Datos.A.WidgetTexto));
            marco.LayoutTransform = new ScaleTransform(Conf.Escala, Conf.Escala);
            bool vidrio = Datos.A.Vidrio;
            marco.CornerRadius = new CornerRadius(vidrio ? HKTDesk.Vidrio.Radio / Conf.Escala : 16);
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

        void Reposar() { quieto.Stop(); quieto.Start(); }

        bool desenfocado;
        void Desenfocar()
        {
            var fuente = PresentationSource.FromVisual(this) as HwndSource;
            if (fuente == null || !IsVisible || (!Datos.A.Vidrio && !desenfocado)) return;
            desenfocado = Datos.A.Vidrio;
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
                case "Música": return CrearMusica();
                case "Sistema": return CrearSistema();
                case "Notas": return CrearNotas();
                case "GitHub": return CrearGitHub();
                default: return CrearFoto();
            }
        }

        UIElement CrearReloj()
        {
            var p = new StackPanel();
            var h = Texto(64, 1); h.FontWeight = FontWeights.Light;
            Typography.SetNumeralAlignment(h, FontNumeralAlignment.Tabular);
            var f = Texto(16, 0.75);
            p.Children.Add(h); p.Children.Add(f);
            reloj.Interval = TimeSpan.FromSeconds(1);
            tic = delegate
            {
                h.Text = DateTime.Now.ToString("HH:mm");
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
            var arte = new Pelota { Margin = new Thickness(-8, -6, 8, -8) };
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
                        arte.Imagen = m.Caratula;
                        // Los anillos toman el color de la carátula; sin ella, el del texto.
                        if (m.Caratula != null) arte.Pincel = new SolidColorBrush(Musica.Dominante(m.Caratula));
                        else arte.SetBinding(Vivo.PincelProperty, new System.Windows.Data.Binding("Foreground") { Source = this });
                        if (Animar) { arte.BeginAnimation(OpacityProperty, Curva(0, 1, 260)); titulo.BeginAnimation(OpacityProperty, Curva(0, 1, 260)); }
                    }
                    figura.Data = Geometry.Parse(m.Sonando ? Musica.IconoPausa : Musica.IconoPlay);
                    onda.Sonando = arte.Sonando = m.Sonando;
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
                Text = Datos.A.Notas ?? "", Width = 240, MinHeight = 130, MaxHeight = 420, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), FontSize = 15,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            t.SetBinding(TextBox.ForegroundProperty, new System.Windows.Data.Binding("Foreground") { Source = this });
            t.SetBinding(TextBox.CaretBrushProperty, new System.Windows.Data.Binding("Foreground") { Source = this });
            t.TextChanged += delegate { Datos.A.Notas = t.Text; guardar.Stop(); guardar.Start(); };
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
                    foreach (var r in repos)
                    {
                        var fila = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };
                        var hace = Texto(12, 0.65); hace.Text = Hace(Convert.ToString(r["pushed_at"])); hace.VerticalAlignment = VerticalAlignment.Center;
                        DockPanel.SetDock(hace, Dock.Right);
                        var n = Texto(14, 1); n.Text = Convert.ToString(r["name"]); n.TextTrimming = TextTrimming.CharacterEllipsis; n.Margin = new Thickness(0, 0, 10, 0);
                        fila.Children.Add(hace); fila.Children.Add(n);
                        lista.Children.Add(fila);
                    }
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
                var b = new BitmapImage();
                b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelWidth = 900; b.UriSource = new Uri(Conf.Dato); b.EndInit();
                double w = 300, h = w * b.PixelHeight / b.PixelWidth;
                return new Border { Width = w, Height = h, CornerRadius = new CornerRadius(11), Background = new ImageBrush(b) { Stretch = Stretch.UniformToFill } };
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

        public static void Agregar(string tipo, string dato)
        {
            var c = new WidgetConf { Tipo = tipo, Dato = dato, Escala = 1 };
            Datos.A.Widgets.Add(c);
            Abrir(c);
            Abiertos.Last().Acomodar();
            Datos.Guardar();
            if (Cambio != null) Cambio();
        }

        /// Primer lugar libre del monitor principal, por columnas desde la derecha.
        void Acomodar()
        {
            UpdateLayout();
            var z = SystemParameters.WorkArea;
            double w = ActualWidth, h = ActualHeight, m = 16;
            var otros = Abiertos.Where(o => o != this).Select(o => new Rect(o.Left - m, o.Top - m, o.ActualWidth + 2 * m, o.ActualHeight + 2 * m)).ToList();
            var lugar = new Point(z.Right - w - m, z.Top + m);
            for (double x = lugar.X; x >= z.Left; x -= 20)
                for (double y = z.Top + m; y + h <= z.Bottom - m; y += 20)
                    if (!otros.Any(o => o.IntersectsWith(new Rect(x, y, w, h)))) { lugar = new Point(x, y); goto listo; }
        listo:
            Left = Conf.X = lugar.X; Top = Conf.Y = lugar.Y;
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
