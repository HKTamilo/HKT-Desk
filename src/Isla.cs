using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using WF = System.Windows.Forms;

namespace HKTDesk
{
    /// Porcentaje de uso del plan de Claude. Sale del historial que la app de escritorio deja en este equipo;
    /// no lee claves ni conversaciones, y no consulta a ningún servidor.
    static class UsoClaude
    {
        public static double? Horas, Semana;
        public static DateTime Medido;

        public static void Leer()
        {
            try
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                var carpetas = new List<string> { System.IO.Path.Combine(roaming, "Claude") };
                string movida = System.IO.Path.Combine(local, "Claude-Data"), paquetes = System.IO.Path.Combine(local, "Packages");
                if (Directory.Exists(movida)) carpetas.AddRange(Directory.GetDirectories(movida));
                if (Directory.Exists(paquetes)) carpetas.AddRange(Directory.GetDirectories(paquetes, "Claude_*").Select(p => System.IO.Path.Combine(p, @"LocalCache\Roaming\Claude")));
                double mejor = 0;
                foreach (var f in carpetas.Select(c => System.IO.Path.Combine(c, "plan-usage-history.json")).Where(File.Exists))
                {
                    var j = new JavaScriptSerializer { MaxJsonLength = 8 << 20 }.Deserialize<Dictionary<string, object>>(File.ReadAllText(f));
                    foreach (Dictionary<string, object> m in (System.Collections.ArrayList)j["samples"])
                    {
                        double t = Convert.ToDouble(m["t"]);
                        if (t <= mejor) continue;
                        var u = (Dictionary<string, object>)m["u"];
                        mejor = t;
                        Horas = u.ContainsKey("fh") ? Convert.ToDouble(u["fh"]) : (double?)null;
                        Semana = u.ContainsKey("sd") ? Convert.ToDouble(u["sd"]) : (double?)null;
                        Medido = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(t).ToLocalTime();
                    }
                }
            }
            catch (Exception) { } // no está instalada o cambió el formato: la isla muestra lo demás
        }

        /// La ventana de cinco horas ya se renovó si la medición es más vieja que eso.
        public static bool Vigente { get { return Horas != null && DateTime.Now - Medido < TimeSpan.FromHours(5); } }
    }

    /// Anillo de porcentaje.
    class Anillo : FrameworkElement
    {
        double v;
        public Brush Color = Brushes.White, Riel = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x38, 255, 255, 255));
        public double Grosor = 2.6;
        public double Valor { get { return v; } set { value = Math.Max(0, Math.Min(100, value)); if (Math.Abs(v - value) < 0.5) return; v = value; InvalidateVisual(); } }
        public Anillo() { Width = Height = 15; VerticalAlignment = VerticalAlignment.Center; }

        protected override void OnRender(DrawingContext dc)
        {
            double r = Width / 2 - Grosor / 2 - 0.2;
            var c = new Point(Width / 2, Width / 2);
            dc.DrawEllipse(null, new Pen(Riel, Grosor), c, r, r);
            if (v < 1) return;
            var p = new Pen(Color, Grosor) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            if (v > 99) { dc.DrawEllipse(null, p, c, r, r); return; }
            double a = v / 100 * 2 * Math.PI;
            var g = new StreamGeometry();
            using (var x = g.Open())
            {
                x.BeginFigure(new Point(c.X, c.Y - r), false, false);
                x.ArcTo(new Point(c.X + r * Math.Sin(a), c.Y - r * Math.Cos(a)), new Size(r, r), 0, a > Math.PI, SweepDirection.Clockwise, true, false);
            }
            dc.DrawGeometry(null, p, g);
        }
    }

    /// Isla negra pegada al borde de arriba. Muestra lo esencial y se abre al pasar el mouse.
    public class Isla : Window
    {
        static Isla abierta;
        public static void Activar(bool si)
        {
            if (si == (abierta != null)) return;
            if (si) { abierta = new Isla(); abierta.Show(); }
            else { abierta.Close(); abierta = null; }
        }

        /// Solo para pruebas y para mostrarla desde los ajustes.
        public static void Mostrar() { if (abierta != null) { abierta.fija = DateTime.Now.AddSeconds(4); abierta.Decidir(); } }

        [StructLayout(LayoutKind.Sequential)] struct Rect4 { public int L, T, R, B; }
        [DllImport("user32")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32")] static extern bool GetWindowRect(IntPtr h, out Rect4 r);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32")] static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32")] static extern bool SetWindowPos(IntPtr h, IntPtr tras, int x, int y, int w, int a, uint f);
        [DllImport("kernel32")] static extern bool GetSystemTimes(out long libre, out long nucleo, out long usuario);
        [StructLayout(LayoutKind.Sequential)]
        struct Memoria { public uint Tam, Uso; public ulong Total, Libre, a, b, c, d, e; }
        [DllImport("kernel32")] static extern bool GlobalMemoryStatusEx(ref Memoria m);

        const double Curva = 14, AltoChica = 32, AnchoGrande = 380;
        static readonly Brush Naranja = Fijo("E8764A"), Celeste = Fijo("7CC7F2"), Verde = Fijo("7BD88F"), Tenue = Fijo("9A9AA2"), Tarjeta = Fijo("17171A");
        static Brush Fijo(string c) { var b = new SolidColorBrush(Widget.Rgb(c)); b.Freeze(); return b; }

        // Medidas que se animan; cada cambio redibuja la silueta.
        public static readonly DependencyProperty AnchoProperty = DependencyProperty.Register("Ancho", typeof(double), typeof(Isla), new PropertyMetadata(200.0, (d, e) => ((Isla)d).Trazar()));
        public static readonly DependencyProperty AltoProperty = DependencyProperty.Register("Alto", typeof(double), typeof(Isla), new PropertyMetadata(0.0, (d, e) => ((Isla)d).Trazar()));
        double Ancho { get { return (double)GetValue(AnchoProperty); } set { SetValue(AnchoProperty, value); } }
        double Alto { get { return (double)GetValue(AltoProperty); } set { SetValue(AltoProperty, value); } }

        readonly System.Windows.Shapes.Path silueta = new System.Windows.Shapes.Path { Fill = Brushes.Black };
        readonly Canvas lienzo = new Canvas();
        readonly StackPanel chica = new StackPanel { Orientation = Orientation.Horizontal, Height = AltoChica, IsHitTestVisible = false };
        readonly StackPanel grande = new StackPanel { Width = AnchoGrande - 28, Margin = new Thickness(0, 14, 0, 14), Opacity = 0 };
        readonly DispatcherTimer reloj = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        readonly Musica musica = new Musica();
        IntPtr h;
        int vuelta;
        int estado = -1; // 0 oculta, 1 asomada, 2 chica, 3 grande
        bool encima, ocupada;
        DateTime desde = DateTime.MinValue, fija = DateTime.MinValue;
        double cpu, ram;
        long l0, t0;

        public Isla()
        {
            Title = "HKT Desk · Isla";
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false; ShowActivated = false; Topmost = true; UseLayoutRounding = true;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"); Foreground = Brushes.White; FontSize = 13;
            Width = AnchoGrande + 2 * Curva + 20; Height = 420;
            Resources = (ResourceDictionary)System.Windows.Markup.XamlReader.Parse(BotonXaml);
            lienzo.Children.Add(silueta); lienzo.Children.Add(chica); lienzo.Children.Add(grande);
            Content = lienzo;
            CrearChica(); CrearGrande();
            silueta.MouseEnter += delegate { Entrar(true); }; grande.MouseEnter += delegate { Entrar(true); };
            MouseLeave += delegate { Entrar(false); };
            reloj.Tick += delegate { Latir(); };
            Loaded += delegate { Latir(); reloj.Start(); };
            Closed += delegate { reloj.Stop(); };
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            h = new WindowInteropHelper(this).Handle;
            SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x80 | 0x08000000); // fuera de Alt+Tab y sin quitar el foco
        }

        // ---------- contenido ----------
        readonly TextBlock tClaude = new TextBlock(), tCpu = new TextBlock(), tHora = new TextBlock();
        readonly Anillo aClaude = new Anillo { Color = Naranja }, aCpu = new Anillo { Color = Celeste };
        readonly StackPanel gClaude = new StackPanel { Orientation = Orientation.Horizontal };
        readonly Border tapa = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(5), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        readonly Onda onda = new Onda { Width = 40, Height = 16, VerticalAlignment = VerticalAlignment.Center, Pincel = Verde };
        readonly StackPanel gMusica = new StackPanel { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed };

        static UIElement Destello(double lado)
        {
            var g = new GeometryGroup();
            for (int i = 0; i < 6; i++)
            {
                double a = i * Math.PI / 6;
                g.Children.Add(new LineGeometry(new Point(8 + 7 * Math.Cos(a), 8 + 7 * Math.Sin(a)), new Point(8 - 7 * Math.Cos(a), 8 - 7 * Math.Sin(a))));
            }
            return new System.Windows.Shapes.Path { Data = g, Stroke = Naranja, StrokeThickness = 1.9, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Width = 16, Height = 16, LayoutTransform = new ScaleTransform(lado / 16, lado / 16), VerticalAlignment = VerticalAlignment.Center };
        }

        void CrearChica()
        {
            foreach (var t in new[] { tClaude, tCpu, tHora }) { t.VerticalAlignment = VerticalAlignment.Center; t.FontWeight = FontWeights.SemiBold; t.FontSize = 12.5; }
            tClaude.Margin = tCpu.Margin = new Thickness(7, 0, 7, 0);
            gClaude.Children.Add(Destello(14)); gClaude.Children.Add(tClaude); gClaude.Children.Add(aClaude);
            gClaude.Margin = new Thickness(0, 0, 18, 0);
            gMusica.Children.Add(tapa); gMusica.Children.Add(onda); gMusica.Margin = new Thickness(0, 0, 18, 0);
            var gCpu = new StackPanel { Orientation = Orientation.Horizontal };
            gCpu.Children.Add(new TextBlock { Text = "CPU", Foreground = Tenue, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center }); gCpu.Children.Add(tCpu); gCpu.Children.Add(aCpu);
            gCpu.Margin = new Thickness(0, 0, 18, 0);
            chica.Children.Add(gClaude); chica.Children.Add(gMusica); chica.Children.Add(gCpu); chica.Children.Add(tHora);
            chica.SizeChanged += delegate { Colocar(); if (estado == 1 || estado == 2) Ir(estado, true); };
        }

        readonly TextBlock medido = new TextBlock { Foreground = Tenue, FontSize = 11.5, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
        readonly TextBlock cancion = new TextBlock { FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis }, artista = new TextBlock { Foreground = Tenue, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
        readonly Border tapaGrande = new Border { Width = 46, Height = 46, CornerRadius = new CornerRadius(9), Margin = new Thickness(0, 0, 12, 0) };
        readonly System.Windows.Shapes.Path figura = Icono(Musica.IconoPlay);
        Border tMusica, tUso;
        Action<double, string> bHoras, bSemana, bCpu, bRam;

        static System.Windows.Shapes.Path Icono(string d) { return new System.Windows.Shapes.Path { Data = Geometry.Parse(d), Fill = Brushes.White, Width = 16, Height = 16 }; }

        static Border Caja(UIElement x) { return new Border { Child = x, Background = Tarjeta, CornerRadius = new CornerRadius(13), Padding = new Thickness(14, 11, 14, 12), Margin = new Thickness(0, 0, 0, 8) }; }

        void CrearGrande()
        {
            var uso = new StackPanel();
            var cab = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            cab.Children.Add(Destello(15)); cab.Children.Add(new TextBlock { Text = "Claude", FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, 0, 0, 0) });
            uso.Children.Add(cab);
            bHoras = Barra(uso, "Últimas 5 horas", Naranja); bSemana = Barra(uso, "Esta semana", Naranja);
            uso.Children.Add(medido);
            tUso = Caja(uso);

            var son = new DockPanel();
            var botones = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Action<string, UIElement, Func<System.Threading.Tasks.Task>> boton = (n, i, f) =>
            {
                var b = new Button { Content = i, Style = (Style)Resources["Boton"] };
                System.Windows.Automation.AutomationProperties.SetName(b, n);
                b.Click += async delegate { try { await f(); await Escuchar(); } catch (Exception) { } };
                botones.Children.Add(b);
            };
            boton("Anterior", Icono("M2,1 H4 V15 H2 Z M15,1 V15 L5,8 Z"), musica.Anterior);
            boton("Reproducir o pausar", figura, musica.Alternar);
            boton("Siguiente", Icono("M1,1 L11,8 L1,15 Z M12,1 H14 V15 H12 Z"), musica.Siguiente);
            DockPanel.SetDock(botones, Dock.Right); son.Children.Add(botones);
            DockPanel.SetDock(tapaGrande, Dock.Left); son.Children.Add(tapaGrande);
            var textos = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            textos.Children.Add(cancion); textos.Children.Add(artista); son.Children.Add(textos);
            tMusica = Caja(son);

            var pc = new StackPanel();
            bCpu = Barra(pc, "Procesador", Celeste); bRam = Barra(pc, "Memoria", Celeste);
            var tPc = Caja(pc); tPc.Margin = new Thickness(0);
            grande.Children.Add(tUso); grande.Children.Add(tMusica); grande.Children.Add(tPc);
        }

        Action<double, string> Barra(StackPanel p, string nombre, Brush color)
        {
            var d = new DockPanel { Margin = new Thickness(0, 5, 0, 5) };
            var v = new TextBlock { FontWeight = FontWeights.SemiBold }; DockPanel.SetDock(v, Dock.Right);
            d.Children.Add(v); d.Children.Add(new TextBlock { Text = nombre });
            double ancho = AnchoGrande - 28 - 28;
            var riel = new Grid { Height = 5, Margin = new Thickness(0, 0, 0, 3) };
            var barra = new Border { Background = color, CornerRadius = new CornerRadius(2.5), HorizontalAlignment = HorizontalAlignment.Left };
            riel.Children.Add(new Border { Background = Fijo("34343A"), CornerRadius = new CornerRadius(2.5) }); riel.Children.Add(barra);
            p.Children.Add(d); p.Children.Add(riel);
            return (x, t) => { v.Text = t; barra.Width = ancho * Math.Max(0, Math.Min(100, x)) / 100; };
        }

        // ---------- datos ----------
        async void Latir()
        {
            vuelta++;
            Decidir();
            if (estado == 0) return; // en pantalla completa no gasta nada
            if (vuelta % 300 == 1) UsoClaude.Leer();
            if (vuelta % 10 == 1) Medir();
            if (vuelta % 5 == 1) { tHora.Text = DateTime.Now.ToString("HH:mm"); Escribir(); await Escuchar(); }
        }

        void Medir()
        {
            long l, n, u;
            GetSystemTimes(out l, out n, out u);
            long t = n + u;
            if (t0 > 0 && t > t0) cpu = Math.Max(0, 100.0 * (1 - (double)(l - l0) / (t - t0)));
            l0 = l; t0 = t;
            var m = new Memoria { Tam = 64 };
            GlobalMemoryStatusEx(ref m);
            ram = m.Uso;
        }

        static string Hace(DateTime d)
        {
            var t = DateTime.Now - d;
            return t.TotalMinutes < 1 ? "recién" : t.TotalMinutes < 60 ? "hace " + (int)t.TotalMinutes + " min" : t.TotalHours < 24 ? "hace " + (int)t.TotalHours + " h" : "hace " + (int)t.TotalDays + (t.TotalDays < 2 ? " día" : " días");
        }

        void Escribir()
        {
            bool hay = UsoClaude.Horas != null || UsoClaude.Semana != null;
            gClaude.Visibility = tUso.Visibility = hay ? Visibility.Visible : Visibility.Collapsed;
            if (hay)
            {
                bool v = UsoClaude.Vigente;
                double a = UsoClaude.Horas ?? 0, s = UsoClaude.Semana ?? 0;
                tClaude.Text = v ? Math.Round(a) + " %" : "–"; aClaude.Valor = v ? a : 0;
                bHoras(v ? a : 0, v ? Math.Round(a) + " %" : "sin dato reciente"); bSemana(s, Math.Round(s) + " %");
                medido.Text = "Medido " + Hace(UsoClaude.Medido) + " por la app de Claude";
            }
            tCpu.Text = Math.Round(cpu) + " %"; aCpu.Valor = cpu;
            bCpu(cpu, Math.Round(cpu) + " %"); bRam(ram, Math.Round(ram) + " %");
        }

        async System.Threading.Tasks.Task Escuchar()
        {
            if (ocupada) return;
            ocupada = true;
            try
            {
                if (await musica.Actualizar())
                {
                    cancion.Text = string.IsNullOrEmpty(musica.Titulo) ? "Sin título" : musica.Titulo; artista.Text = musica.Artista;
                    var b = musica.Caratula == null ? (Brush)Fijo("34343A") : new ImageBrush(musica.Caratula) { Stretch = Stretch.UniformToFill };
                    tapa.Background = tapaGrande.Background = b;
                    if (musica.Caratula != null) onda.Pincel = new SolidColorBrush(Musica.Dominante(musica.Caratula));
                }
                figura.Data = Geometry.Parse(musica.Sonando ? Musica.IconoPausa : Musica.IconoPlay);
                gMusica.Visibility = musica.HaySesion && musica.Sonando ? Visibility.Visible : Visibility.Collapsed;
                onda.Sonando = musica.Sonando && estado == 2;
                bool antes = tMusica.Visibility == Visibility.Visible;
                tMusica.Visibility = musica.HaySesion ? Visibility.Visible : Visibility.Collapsed;
                if (antes != musica.HaySesion && estado == 3) Ir(3, true);
            }
            catch (Exception) { gMusica.Visibility = tMusica.Visibility = Visibility.Collapsed; }
            finally { ocupada = false; }
        }

        // ---------- forma ----------
        void Entrar(bool si)
        {
            if (encima == si) return;
            encima = si; desde = DateTime.Now;
        }

        /// Qué hay al frente: 0 nada encima, 1 una ventana tapa el lugar de la isla, 2 pantalla completa.
        int Frente()
        {
            IntPtr f = GetForegroundWindow();
            Rect4 r;
            if (f == IntPtr.Zero || f == h || !GetWindowRect(f, out r)) return 0;
            var s = new StringBuilder(64);
            GetClassName(f, s, 64);
            if (new[] { "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "XamlExplorerHostIslandWindow", "Windows.UI.Core.CoreWindow" }.Contains(s.ToString())) return 0;
            var m = WF.Screen.PrimaryScreen.Bounds;
            if (r.L <= m.Left && r.T <= m.Top && r.R >= m.Right && r.B >= m.Bottom) return 2;
            int medio = m.Left + m.Width / 2, mitad = 170;
            return r.L < medio + mitad && r.R > medio - mitad && r.T < m.Top + 34 && r.B > m.Top ? 1 : 0;
        }

        void Decidir()
        {
            int f = Frente();
            double hace = (DateTime.Now - desde).TotalMilliseconds;
            int e = f == 2 ? 0 : DateTime.Now < fija || encima && (hace > 110 || estado == 3) || !encima && estado == 3 && hace < 260 ? 3 : f == 1 ? 1 : 2;
            if (e != estado) Ir(e, false);
        }

        void Ir(int e, bool soloMedida)
        {
            bool primera = estado < 0;
            estado = e;
            if (!soloMedida)
            {
                var a = WF.Screen.PrimaryScreen.Bounds;
                double k = a.Width / SystemParameters.PrimaryScreenWidth;
                Left = Math.Round((a.Left + a.Width / 2.0) / k - Width / 2); Top = a.Top / k;
                if (h != IntPtr.Zero) SetWindowPos(h, new IntPtr(-1), 0, 0, 0, 0, 0x13); // otra ventana siempre visible pudo quedar encima
            }
            chica.Measure(new Size(1000, AltoChica)); grande.Measure(new Size(1000, 1000));
            double w = e == 3 ? AnchoGrande : e == 1 ? 120 : chica.DesiredSize.Width + 36, alto = e == 0 ? 0 : e == 1 ? 5 : e == 2 ? AltoChica : grande.DesiredSize.Height;
            int ms = !Widget.Animar || primera ? 1 : e == 3 ? 340 : 280;
            var f = e == 3 ? (IEasingFunction)new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.25 } : new CubicEase { EasingMode = EasingMode.EaseOut };
            BeginAnimation(AnchoProperty, new DoubleAnimation(w, TimeSpan.FromMilliseconds(ms)) { EasingFunction = f });
            BeginAnimation(AltoProperty, new DoubleAnimation(alto, TimeSpan.FromMilliseconds(ms)) { EasingFunction = f });
            chica.BeginAnimation(OpacityProperty, new DoubleAnimation(e == 2 ? 1 : 0, TimeSpan.FromMilliseconds(e == 2 ? 220 : 90)));
            grande.BeginAnimation(OpacityProperty, new DoubleAnimation(e == 3 ? 1 : 0, TimeSpan.FromMilliseconds(e == 3 ? 260 : 90)));
            grande.IsHitTestVisible = e == 3;
            onda.Sonando = musica.Sonando && e == 2;
            Colocar();
        }

        void Colocar()
        {
            chica.Measure(new Size(1000, AltoChica));
            Canvas.SetLeft(chica, Math.Round((Width - chica.DesiredSize.Width) / 2));
            Canvas.SetLeft(grande, (Width - grande.Width) / 2);
        }

        /// Pegada arriba con dos curvas hacia afuera, como si saliera del borde de la pantalla.
        void Trazar()
        {
            double w = Ancho, a = Math.Max(0, Alto), x = (Width - w) / 2;
            double c = Math.Min(Curva, a / 2), r = Math.Min(estado == 3 ? 22 : 15, a - c);
            silueta.Visibility = a < 0.5 ? Visibility.Hidden : Visibility.Visible;
            var g = new StreamGeometry();
            using (var t = g.Open())
            {
                t.BeginFigure(new Point(x - c, 0), true, true);
                t.QuadraticBezierTo(new Point(x, 0), new Point(x, c), false, true);
                t.LineTo(new Point(x, a - r), false, true);
                t.QuadraticBezierTo(new Point(x, a), new Point(x + r, a), false, true);
                t.LineTo(new Point(x + w - r, a), false, true);
                t.QuadraticBezierTo(new Point(x + w, a), new Point(x + w, a - r), false, true);
                t.LineTo(new Point(x + w, c), false, true);
                t.QuadraticBezierTo(new Point(x + w, 0), new Point(x + w + c, 0), false, true);
            }
            g.Freeze();
            silueta.Data = g;
            lienzo.Clip = g;
        }

        const string BotonXaml = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Style x:Key='Boton' TargetType='Button'>
    <Setter Property='Focusable' Value='False'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
      <Border x:Name='b' Width='34' Height='34' CornerRadius='17' Background='#17171A'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
      <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='#34343A'/></Trigger>
      <Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.6'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
</ResourceDictionary>";
    }
}
