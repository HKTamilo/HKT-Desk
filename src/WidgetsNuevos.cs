using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace HKTDesk
{
    public class Tarea
    {
        public string Texto { get; set; }
        public bool Hecha { get; set; }
    }

    public partial class Widget
    {
        static readonly FontFamily Glifos = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");

        void Seguir(FrameworkElement e, DependencyProperty p) { e.SetBinding(p, new System.Windows.Data.Binding("Foreground") { Source = this }); }

        Button BotonGlifo(string nombre, string glifo, out TextBlock dibujo)
        {
            Path nada;
            var b = BotonMusica(nombre, "M0,0", out nada);
            dibujo = Texto(15, 1); dibujo.Text = glifo; dibujo.FontFamily = Glifos;
            b.Content = dibujo;
            return b;
        }

        // ---------- clima ----------
        /// Dato es la ciudad. El pronóstico es de Open-Meteo, que no pide cuenta.
        UIElement CrearClima()
        {
            var p = new StackPanel { Width = 250 };
            var arriba = new DockPanel { Height = 62 };
            var cielo = new Border { Width = 58, Height = 58, Margin = new Thickness(-4, 0, 10, 0) };
            var grados = Texto(44, 1); grados.FontWeight = FontWeights.Light; grados.VerticalAlignment = VerticalAlignment.Center; grados.Margin = new Thickness(0, -6, 12, 0);
            var ciudad = Texto(14, 1); ciudad.FontWeight = FontWeights.SemiBold; ciudad.TextWrapping = TextWrapping.Wrap; ciudad.MaxHeight = 38; ciudad.TextTrimming = TextTrimming.CharacterEllipsis;
            var estado = Texto(12.5, 0.75); estado.TextWrapping = TextWrapping.Wrap;
            var textos = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            textos.Children.Add(ciudad); textos.Children.Add(estado);
            arriba.Children.Add(cielo); arriba.Children.Add(grados); arriba.Children.Add(textos);
            var dias = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4, Margin = new Thickness(0, 10, 0, 0) };
            p.Children.Add(arriba); p.Children.Add(dias);
            Action<double, int, bool, string> ahora = (t, codigo, dia, sitio) =>
            {
                cielo.Child = Cielo(codigo, dia, 58); grados.Text = Math.Round(t) + "°"; ciudad.Text = sitio; estado.Text = NombreCielo(codigo);
            };
            Action<string, int, double, double> pon = (dia, codigo, max, min) =>
            {
                var s = new StackPanel();
                var n = Texto(12, 0.7); n.Text = dia; n.HorizontalAlignment = HorizontalAlignment.Center;
                var g = Texto(12, 1); g.HorizontalAlignment = HorizontalAlignment.Center;
                g.Inlines.Add(Math.Round(max) + "° "); g.Inlines.Add(new Run(Math.Round(min) + "°") { FontWeight = FontWeights.Light });
                var c = Cielo(codigo, true, 26); c.Margin = new Thickness(0, 3, 0, 3);
                s.Children.Add(n); s.Children.Add(c); s.Children.Add(g);
                dias.Children.Add(s);
            };
            if (muestra)
            {
                ahora(24, 2, true, "Santiago");
                string[] n = { "hoy", "vie", "sáb", "dom" }; int[] c = { 2, 0, 61, 95 }; int[] x = { 27, 29, 19, 17 }, m = { 13, 14, 11, 9 };
                for (int i = 0; i < 4; i++) pon(n[i], c[i], x[i], m[i]);
                return p;
            }
            grados.Text = "–"; ciudad.Text = Conf.Dato; estado.Text = "Cargando…";
            string lugar = null, nombre = null;
            Action<string> fallo = s => { estado.Text = s; reloj.Interval = TimeSpan.FromMinutes(3); };
            Action pedir = () => Consultar("https://api.open-meteo.com/v1/forecast?" + lugar + "&current=temperature_2m,weather_code,is_day&daily=weather_code,temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=4", r =>
            {
                var hoy = (Dictionary<string, object>)r["current"]; var d = (Dictionary<string, object>)r["daily"];
                ahora(Convert.ToDouble(hoy["temperature_2m"]), Convert.ToInt32(hoy["weather_code"]), Convert.ToInt32(hoy["is_day"]) == 1, nombre);
                var f = (IList)d["time"]; var c = (IList)d["weather_code"]; var x = (IList)d["temperature_2m_max"]; var m = (IList)d["temperature_2m_min"];
                dias.Children.Clear();
                for (int i = 0; i < Math.Min(4, f.Count); i++)
                    pon(i == 0 ? "hoy" : DateTime.Parse((string)f[i], CultureInfo.InvariantCulture).ToString("ddd", Es).TrimEnd('.'), Convert.ToInt32(c[i]), Convert.ToDouble(x[i]), Convert.ToDouble(m[i]));
                reloj.Interval = TimeSpan.FromMinutes(30);
            }, () => fallo("Sin conexión. Reintento en unos minutos."));
            reloj.Interval = TimeSpan.FromMinutes(30);
            tic = delegate
            {
                if (lugar != null) { pedir(); return; }
                Consultar("https://geocoding-api.open-meteo.com/v1/search?count=1&language=es&name=" + Uri.EscapeDataString(Conf.Dato ?? ""), r =>
                {
                    var l = r.ContainsKey("results") ? (IList)r["results"] : null;
                    if (l == null || l.Count == 0) { grados.Text = ""; estado.Text = "No encuentro esa ciudad. Cámbiala con clic derecho."; reloj.Stop(); return; }
                    var c = (Dictionary<string, object>)l[0];
                    nombre = Convert.ToString(c["name"]);
                    ciudad.ToolTip = nombre + (c.ContainsKey("admin1") ? ", " + c["admin1"] : "") + (c.ContainsKey("country") ? ", " + c["country"] : "") + ". Pronóstico de Open-Meteo.com"; // por si hay varias con el mismo nombre
                    lugar = string.Format(CultureInfo.InvariantCulture, "latitude={0}&longitude={1}", Convert.ToDouble(c["latitude"]), Convert.ToDouble(c["longitude"]));
                    pedir();
                }, () => fallo("Sin conexión. Reintento en unos minutos."));
            };
            return p;
        }

        void Consultar(string url, Action<Dictionary<string, object>> f, Action fallo)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var w = new WebClient { Encoding = System.Text.Encoding.UTF8 };
            w.Headers.Add("User-Agent", "HKT-Desk");
            w.DownloadStringCompleted += (s, e) =>
            {
                w.Dispose();
                if (e.Error != null) { fallo(); return; }
                try { f(new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(e.Result)); }
                catch (Exception) { fallo(); } // la respuesta no trae lo esperado
            };
            w.DownloadStringAsync(new Uri(url));
        }

        static string NombreCielo(int c)
        {
            return c == 0 ? "Despejado" : c == 1 ? "Casi despejado" : c == 2 ? "Algo nublado" : c == 3 ? "Nublado" : c < 50 ? "Niebla" : c < 60 ? "Llovizna" : c < 70 ? "Lluvia" : c < 80 ? "Nieve" : c < 83 ? "Chubascos" : c < 90 ? "Nieve" : "Tormenta";
        }

        FrameworkElement Cielo(int c, bool dia, double lado)
        {
            var l = new Canvas { Width = 48, Height = 48 };
            var sol = new SolidColorBrush(Rgb("FFC233")); var agua = new SolidColorBrush(Rgb("5AB4FF"));
            bool nube = c >= 2, solo = c < 2, algo = c == 1 || c == 2 || c >= 80 && c < 83;
            Func<string, Brush, Brush, double, Path> traza = (d, relleno, borde, grosor) =>
            {
                var x = new Path { Data = Geometry.Parse(d), Fill = relleno, Stroke = borde, StrokeThickness = grosor, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
                l.Children.Add(x);
                return x;
            };
            if (solo || algo)
            {
                double x = nube ? 31 : 24, y = nube ? 16 : 24, r = nube ? 7.5 : 9.5;
                if (dia)
                {
                    l.Children.Add(new Path { Data = new EllipseGeometry(new Point(x, y), r, r), Fill = sol });
                    for (int i = 0; i < 8; i++)
                    {
                        double a = i * Math.PI / 4, u = r + 4, v = r + 8;
                        l.Children.Add(new Line { X1 = x + u * Math.Cos(a), Y1 = y + u * Math.Sin(a), X2 = x + v * Math.Cos(a), Y2 = y + v * Math.Sin(a), Stroke = sol, StrokeThickness = 2.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
                    }
                }
                else l.Children.Add(new Path { Data = new CombinedGeometry(GeometryCombineMode.Exclude, new EllipseGeometry(new Point(x, y), r + 3, r + 3), new EllipseGeometry(new Point(x + 6, y - 4), r + 1, r + 1)), Fill = new SolidColorBrush(Rgb("FFE08A")) });
            }
            if (nube)
            {
                double baja = c == 2 || c == 3 ? 4 : 0;
                var n = traza("M13,34 A8,8 0 0 1 13,18 A11,11 0 0 1 33.5,15.5 A9.3,9.3 0 0 1 35,34 Z", null, null, 0);
                Seguir(n, Shape.FillProperty);
                n.RenderTransform = new TranslateTransform(0, baja);
            }
            if (c >= 45 && c < 50) { var n = traza("M12,39 H36 M17,44 H31", null, null, 2.6); Seguir(n, Shape.StrokeProperty); n.Opacity = 0.7; }
            else if (c >= 95) traza("M26,29 L19,39 H25 L22,47 L32,36 H26 Z", sol, null, 0);
            else if (c >= 70 && c < 80 || c >= 85) for (int i = 0; i < 3; i++) l.Children.Add(new Path { Data = new EllipseGeometry(new Point(15 + i * 9, i == 1 ? 44 : 40), 2.2, 2.2), Fill = agua });
            else if (c >= 50) traza(c < 60 ? "M17,38 L16,41 M25,38 L24,41 M33,38 L32,41" : "M17,38 L14,45 M25,38 L22,45 M33,38 L30,45", null, agua, 2.8);
            return new Viewbox { Child = l, Width = lado, Height = lado };
        }

        // ---------- temporizador ----------
        UIElement CrearTemporizador()
        {
            int minutos;
            if (!int.TryParse(Conf.Dato, out minutos) || minutos < 1 || minutos > 180) minutos = 25;
            var g = new Grid { Width = 252 };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition());
            var aro = new Anillo { Width = 134, Height = 134, Grosor = 8, Color = new SolidColorBrush(Rgb("FF9F0A")), Riel = new SolidColorBrush(Color.FromArgb(0x48, 128, 128, 128)), Margin = new Thickness(-2, 0, 16, 0) };
            var tiempo = Texto(32, 1); tiempo.FontWeight = FontWeights.Light; tiempo.HorizontalAlignment = HorizontalAlignment.Center; tiempo.VerticalAlignment = VerticalAlignment.Center; tiempo.Margin = new Thickness(-2, 0, 16, 2);
            Typography.SetNumeralAlignment(tiempo, FontNumeralAlignment.Tabular);
            var titulo = Texto(15, 1); titulo.Text = "Concentración"; titulo.FontWeight = FontWeights.SemiBold;
            var bajada = Texto(12.5, 0.7); bajada.Margin = new Thickness(0, 1, 0, 8);
            TextBlock play, x;
            var bPlay = BotonGlifo("Iniciar o pausar", "\uE768", out play); var bCero = BotonGlifo("Volver a empezar", "\uE72C", out x);
            var bMenos = BotonGlifo("Cinco minutos menos", "\uE738", out x); var bMas = BotonGlifo("Cinco minutos más", "\uE710", out x);
            var f1 = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-8, 0, 0, 2) }; f1.Children.Add(bPlay); f1.Children.Add(bCero);
            var f2 = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-8, 0, 0, 0) }; f2.Children.Add(bMenos); f2.Children.Add(bMas);
            var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            s.Children.Add(titulo); s.Children.Add(bajada); s.Children.Add(f1); s.Children.Add(f2);
            Grid.SetColumn(s, 1);
            g.Children.Add(aro); g.Children.Add(tiempo); g.Children.Add(s);

            DateTime? fin = null;
            var queda = TimeSpan.FromMinutes(minutos);
            Action pintar = () =>
            {
                var q = TimeSpan.FromSeconds(Math.Ceiling(Math.Max(0, queda.TotalSeconds)));
                tiempo.Text = (int)q.TotalMinutes + ":" + q.Seconds.ToString("00");
                aro.Valor = 100 * queda.TotalMinutes / minutos;
                bajada.Text = minutos + " minutos";
                play.Text = fin == null ? "\uE768" : "\uE769";
                bMenos.IsEnabled = minutos > 5;
            };
            Action<int> cambiar = d =>
            {
                minutos = Math.Max(5, Math.Min(180, (minutos + d) / 5 * 5));
                fin = null; queda = TimeSpan.FromMinutes(minutos);
                titulo.Text = "Concentración"; Conf.Dato = minutos.ToString(); Datos.Guardar(); pintar();
            };
            bPlay.Click += delegate
            {
                if (fin == null)
                {
                    if (queda <= TimeSpan.Zero) queda = TimeSpan.FromMinutes(minutos);
                    fin = DateTime.UtcNow + queda; titulo.Text = "Concentración";
                }
                else { queda = fin.Value - DateTime.UtcNow; fin = null; }
                pintar();
            };
            bCero.Click += delegate { cambiar(0); };
            bMenos.Click += delegate { cambiar(-5); };
            bMas.Click += delegate { cambiar(5); };
            if (muestra) { queda = TimeSpan.FromSeconds(1104); pintar(); play.Text = "\uE769"; return g; }
            pintar();
            reloj.Interval = TimeSpan.FromMilliseconds(250);
            tic = delegate
            {
                if (fin == null) return;
                queda = fin.Value - DateTime.UtcNow;
                if (queda <= TimeSpan.Zero)
                {
                    fin = null; queda = TimeSpan.Zero; titulo.Text = "¡Listo!";
                    System.Media.SystemSounds.Exclamation.Play();
                    if (Principal.Actual != null) Principal.Actual.Notificar("¡Listo!", "Se cumplieron los " + minutos + " minutos.");
                }
                pintar();
            };
            return g;
        }

        // ---------- tareas ----------
        UIElement CrearTareas()
        {
            var datos = muestra ? new List<Tarea> { new Tarea { Texto = "Elegir un estilo", Hecha = true }, new Tarea { Texto = "Ordenar el escritorio" }, new Tarea { Texto = "Guardar un perfil" } } : Datos.A.Tareas;
            var p = new StackPanel { Width = 250, VerticalAlignment = VerticalAlignment.Top };
            var cabeza = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var cuenta = Texto(12.5, 0.65); DockPanel.SetDock(cuenta, Dock.Right); cuenta.VerticalAlignment = VerticalAlignment.Center;
            var titulo = Texto(15, 1); titulo.Text = "Tareas"; titulo.FontWeight = FontWeights.SemiBold;
            cabeza.Children.Add(cuenta); cabeza.Children.Add(titulo);
            var lista = new StackPanel();
            var campo = new TextBox { Background = Brushes.Transparent, BorderThickness = new Thickness(0), FontSize = 13.5, MaxLength = 160, Margin = new Thickness(23, 3, 0, 0) };
            AutomationProperties.SetName(campo, "Agregar una tarea");
            Seguir(campo, ForegroundProperty); campo.SetBinding(TextBox.CaretBrushProperty, new System.Windows.Data.Binding("Foreground") { Source = this });
            var guiaTexto = Texto(13.5, 0.5); guiaTexto.Text = "Agregar una tarea…"; guiaTexto.IsHitTestVisible = false; guiaTexto.Margin = new Thickness(26, 3, 0, 0);
            var mas = Texto(12, 0.5); mas.Text = "\uE710"; mas.FontFamily = Glifos; mas.Margin = new Thickness(3, 7, 0, 0); mas.HorizontalAlignment = HorizontalAlignment.Left; mas.IsHitTestVisible = false;
            var pie = new Grid(); pie.Children.Add(campo); pie.Children.Add(guiaTexto); pie.Children.Add(mas);
            Action pintar = null;
            pintar = () =>
            {
                lista.Children.Clear();
                cuenta.Text = datos.Count == 0 ? "" : datos.Count(x => x.Hecha) + " de " + datos.Count;
                foreach (var x in datos)
                {
                    var t = x;
                    var fila = new DockPanel { Background = Brushes.Transparent, Margin = new Thickness(0, 0, 0, 5) };
                    var aro = new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1.6), Background = t.Hecha ? new SolidColorBrush(Rgb("34C759")) : Brushes.Transparent, BorderBrush = t.Hecha ? new SolidColorBrush(Rgb("34C759")) : new SolidColorBrush(Color.FromArgb(0xA0, 140, 140, 140)) };
                    if (t.Hecha) aro.Child = new TextBlock { Text = "\uE73E", FontFamily = Glifos, FontSize = 10, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                    var marca = Liso(aro, (t.Hecha ? "Desmarcar " : "Completar ") + t.Texto);
                    marca.Click += delegate { t.Hecha = !t.Hecha; Datos.Guardar(); pintar(); };
                    var cruz = Texto(10, 0.7); cruz.Text = "\uE711"; cruz.FontFamily = Glifos;
                    var quita = Liso(cruz, "Borrar " + t.Texto); quita.Opacity = 0; quita.Padding = new Thickness(6, 4, 2, 4);
                    quita.Click += delegate { datos.Remove(t); Datos.Guardar(); pintar(); };
                    fila.MouseEnter += delegate { quita.Opacity = 1; }; fila.MouseLeave += delegate { quita.Opacity = 0; };
                    DockPanel.SetDock(quita, Dock.Right);
                    var texto = Texto(13.5, t.Hecha ? 0.5 : 1); texto.Text = t.Texto; texto.TextWrapping = TextWrapping.Wrap; texto.Margin = new Thickness(8, 0, 0, 0); texto.VerticalAlignment = VerticalAlignment.Center;
                    if (t.Hecha) texto.TextDecorations = TextDecorations.Strikethrough;
                    fila.Children.Add(marca); fila.Children.Add(quita); fila.Children.Add(texto);
                    lista.Children.Add(fila);
                }
            };
            campo.TextChanged += delegate { guiaTexto.Visibility = campo.Text == "" ? Visibility.Visible : Visibility.Collapsed; };
            campo.KeyDown += (o, e) =>
            {
                if (e.Key != Key.Enter || campo.Text.Trim() == "") return;
                datos.Add(new Tarea { Texto = campo.Text.Trim() }); campo.Text = "";
                Datos.Guardar(); pintar();
            };
            pintar();
            p.Children.Add(cabeza);
            p.Children.Add(new ScrollViewer { Content = lista, MaxHeight = 330, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
            p.Children.Add(pie);
            return p;
        }

        static Button Liso(UIElement contenido, string nombre)
        {
            var b = new Button { Content = contenido, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center };
            b.Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse("<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'><Border Background='#01000000' Padding='{TemplateBinding Padding}'><ContentPresenter/></Border></ControlTemplate>");
            b.Padding = new Thickness(0);
            AutomationProperties.SetName(b, nombre);
            return b;
        }

        // ---------- cuenta regresiva ----------
        /// Dato es "aaaa-mm-dd|nombre".
        public static bool LeerCuenta(string dato, out DateTime dia, out string nombre)
        {
            var p = (dato ?? "").Split(new[] { '|' }, 2);
            nombre = p.Length > 1 ? p[1] : "";
            return DateTime.TryParseExact(p[0], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out dia);
        }

        UIElement CrearCuenta()
        {
            var p = new StackPanel { MaxWidth = 250 };
            var titulo = Texto(15, 1); titulo.FontWeight = FontWeights.SemiBold; titulo.TextTrimming = TextTrimming.CharacterEllipsis;
            var fila = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, -4, 0, -2) };
            var numero = Texto(64, 1); numero.FontWeight = FontWeights.Light;
            var dias = Texto(18, 0.75); dias.VerticalAlignment = VerticalAlignment.Bottom; dias.Margin = new Thickness(8, 0, 0, 13);
            fila.Children.Add(numero); fila.Children.Add(dias);
            var fecha = Texto(13, 0.7);
            p.Children.Add(titulo); p.Children.Add(fila); p.Children.Add(fecha);
            DateTime cuando; string nombre;
            if (!LeerCuenta(Conf.Dato, out cuando, out nombre)) { titulo.Text = "Falta la fecha"; fecha.Text = "Ponla con clic derecho."; return p; }
            reloj.Interval = TimeSpan.FromSeconds(30);
            tic = delegate
            {
                int n = (cuando - DateTime.Today).Days;
                titulo.Text = nombre;
                numero.Text = n == 0 ? "Hoy" : Math.Abs(n).ToString();
                dias.Text = n == 0 ? "" : (Math.Abs(n) == 1 ? "día" : "días") + (n < 0 ? " desde entonces" : "");
                fecha.Text = cuando.ToString("dddd d 'de' MMMM 'de' yyyy", Es);
            };
            return p;
        }

        // ---------- horas del mundo ----------
        UIElement CrearMundo()
        {
            var p = new StackPanel { Width = 250 };
            var sitios = new[] { new[] { "Nueva York", "Eastern Standard Time" }, new[] { "Madrid", "Romance Standard Time" }, new[] { "Tokio", "Tokyo Standard Time" } };
            var pasos = new List<Action>();
            foreach (var x in sitios)
            {
                var zona = TimeZoneInfo.FindSystemTimeZoneById(x[1]);
                var fila = new DockPanel { Margin = new Thickness(0, p.Children.Count == 0 ? 0 : 10, 0, 0) };
                var hora = Texto(29, 1); hora.FontWeight = FontWeights.Light; hora.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(hora, Dock.Right);
                Typography.SetNumeralAlignment(hora, FontNumeralAlignment.Tabular);
                var textos = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                var n = Texto(15, 1); n.Text = x[0]; var d = Texto(12, 0.65);
                textos.Children.Add(n); textos.Children.Add(d);
                fila.Children.Add(hora); fila.Children.Add(textos);
                p.Children.Add(fila);
                pasos.Add(() =>
                {
                    var alla = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zona);
                    double h = (zona.GetUtcOffset(DateTime.UtcNow) - TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow)).TotalHours;
                    int salto = (alla.Date - DateTime.Today).Days;
                    hora.Text = alla.ToString("HH:mm");
                    d.Text = (salto == 0 ? "Hoy" : salto > 0 ? "Mañana" : "Ayer") + (h == 0 ? ", misma hora" : string.Format(Es, ", {0}{1:0.##} h", h > 0 ? "+" : "−", Math.Abs(h)));
                });
            }
            reloj.Interval = TimeSpan.FromSeconds(1);
            tic = delegate { foreach (var f in pasos) f(); };
            return p;
        }

        // ---------- red ----------
        UIElement CrearRed()
        {
            var p = new StackPanel { Width = 250 };
            Brush azul = new SolidColorBrush(Rgb("3D9BFF")), lila = new SolidColorBrush(Rgb("B07CFF"));
            var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition());
            Func<int, string, string, Brush, TextBlock> dato = (col, glifo, nombre, color) =>
            {
                var s = new StackPanel();
                var c = new StackPanel { Orientation = Orientation.Horizontal };
                c.Children.Add(new TextBlock { Text = glifo, FontFamily = Glifos, FontSize = 11, Foreground = color, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 6, 0) });
                var n = Texto(12.5, 0.7); n.Text = nombre; c.Children.Add(n);
                var v = Texto(21, 1); v.Text = "–";
                s.Children.Add(c); s.Children.Add(v); Grid.SetColumn(s, col); g.Children.Add(s);
                return v;
            };
            var baja = dato(0, "\uE74B", "Descarga", azul); var sube = dato(1, "\uE74A", "Subida", lila);
            var dibujo = new Grafico { Height = 78, Margin = new Thickness(0, 12, 0, 0), A = azul, B = lila };
            p.Children.Add(g); p.Children.Add(dibujo);
            if (muestra)
            {
                baja.Text = Velocidad(18.4e6); sube.Text = Velocidad(2.1e6);
                for (int i = 0; i < Grafico.Puntos; i++) dibujo.Poner(11 + 5 * Math.Sin(i * 0.33) + 4 * Math.Sin(i * 0.9 + 1), 2.5 + 1.6 * Math.Sin(i * 0.5 + 2));
                return p;
            }
            NetworkInterface[] redes = null;
            long r0 = 0, e0 = 0; int vuelta = 0; var antes = DateTime.MinValue;
            reloj.Interval = TimeSpan.FromSeconds(1);
            tic = delegate
            {
                try
                {
                    if (vuelta++ % 20 == 0)
                    {
                        // Solo las que salen a internet; así una VPN o una red virtual no se cuenta de más.
                        var nuevas = NetworkInterface.GetAllNetworkInterfaces().Where(x => x.OperationalStatus == OperationalStatus.Up && x.NetworkInterfaceType != NetworkInterfaceType.Loopback && x.GetIPProperties().GatewayAddresses.Any(y => !y.Address.Equals(IPAddress.Any))).ToArray();
                        if (redes == null || !nuevas.Select(x => x.Id).SequenceEqual(redes.Select(x => x.Id))) antes = DateTime.MinValue;
                        redes = nuevas;
                    }
                    long r = 0, e = 0;
                    foreach (var x in redes) { var q = x.GetIPStatistics(); r += q.BytesReceived; e += q.BytesSent; }
                    var ya = DateTime.UtcNow;
                    double seg = (ya - antes).TotalSeconds;
                    if (antes != DateTime.MinValue && seg > 0.2)
                    {
                        double a = Math.Max(0, r - r0) / seg, b = Math.Max(0, e - e0) / seg;
                        baja.Text = redes.Length == 0 ? "Sin red" : Velocidad(a); sube.Text = redes.Length == 0 ? "" : Velocidad(b);
                        dibujo.Poner(a, b);
                    }
                    r0 = r; e0 = e; antes = ya;
                }
                catch (NetworkInformationException) { vuelta = 0; antes = DateTime.MinValue; } // la red cambió justo ahora
            };
            return p;
        }

        static string Velocidad(double b)
        {
            return b >= 1e6 ? string.Format(Es, "{0:0.0} MB/s", b / 1e6) : string.Format(Es, "{0:0} KB/s", b / 1e3);
        }

        // ---------- año ----------
        UIElement CrearAño()
        {
            var p = new StackPanel { Width = 250 };
            var cabeza = new DockPanel { Margin = new Thickness(0, 0, 0, 9) };
            var queda = Texto(12.5, 0.7); DockPanel.SetDock(queda, Dock.Right); queda.VerticalAlignment = VerticalAlignment.Center;
            var año = Texto(16, 1); año.FontWeight = FontWeights.SemiBold;
            cabeza.Children.Add(queda); cabeza.Children.Add(año);
            var puntos = new DiasDelAño { Width = 250, Height = 118 };
            Seguir(puntos, DiasDelAño.PincelProperty);
            p.Children.Add(cabeza); p.Children.Add(puntos);
            reloj.Interval = TimeSpan.FromSeconds(30);
            tic = delegate
            {
                var hoy = DateTime.Today;
                int total = DateTime.IsLeapYear(hoy.Year) ? 366 : 365, n = total - hoy.DayOfYear;
                año.Text = hoy.Year.ToString(); queda.Text = n == 0 ? "último día" : n == 1 ? "queda 1 día" : "quedan " + n + " días";
                puntos.Poner(hoy.DayOfYear, total);
            };
            return p;
        }

        // ---------- uso de Claude ----------
        UIElement CrearClaude()
        {
            var p = new StackPanel { Width = 220 };
            var titulo = Texto(15, 1); titulo.Text = "Claude"; titulo.FontWeight = FontWeights.SemiBold; titulo.Margin = new Thickness(0, 0, 0, 10);
            var barras = new StackPanel();
            var horas = Medidor(barras, "Últimas 5 horas"); var semana = Medidor(barras, "Esta semana");
            foreach (var b in barras.Children.OfType<Grid>().Select(x => (Border)x.Children[1])) { System.Windows.Data.BindingOperations.ClearBinding(b, Border.BackgroundProperty); b.Background = new SolidColorBrush(Rgb("D97757")); }
            var pie = Texto(12, 0.65); pie.TextWrapping = TextWrapping.Wrap; pie.Margin = new Thickness(0, 10, 0, 0);
            p.Children.Add(titulo); p.Children.Add(barras); p.Children.Add(pie);
            if (muestra) { horas(49, ""); semana(35, ""); pie.Text = "Medido hace 4 min"; return p; }
            Action pintar = () =>
            {
                bool hay = UsoClaude.Horas != null || UsoClaude.Semana != null;
                barras.Visibility = hay ? Visibility.Visible : Visibility.Collapsed;
                horas(UsoClaude.Vigente ? UsoClaude.Horas.Value : 0, ""); semana(UsoClaude.Semana ?? 0, "");
                pie.Text = hay ? "Medido " + Hace(UsoClaude.Medido.ToUniversalTime().ToString("o")) : "Aparece cuando usas la app de Claude para Windows.";
            };
            reloj.Interval = TimeSpan.FromMinutes(1);
            tic = delegate { ThreadPool.QueueUserWorkItem(delegate { UsoClaude.Leer(); Dispatcher.BeginInvoke(pintar); }); };
            pintar();
            return p;
        }

        // ---------- vista previa ----------
        /// El widget de verdad, dibujado sin abrirlo. Lo personal o lo que viene de internet lleva datos de ejemplo.
        public static BitmapSource Vista(string tipo, string estilo, double nitidez)
        {
            string dato = tipo == "GitHub" ? "tu-usuario" : tipo == "Cuenta regresiva" ? new DateTime(DateTime.Today.Year + 1, 1, 1).ToString("yyyy-MM-dd") + "|Año Nuevo" : null;
            var w = new Widget(new WidgetConf { Tipo = tipo, Estilo = estilo, Dato = dato, Escala = 1 }, true);
            try
            {
                w.Ajustar();
                var m = w.marco;
                m.InvalidateMeasure();
                m.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                m.Arrange(new Rect(m.DesiredSize));
                m.UpdateLayout();
                var r = new RenderTargetBitmap((int)Math.Ceiling(m.ActualWidth * nitidez), (int)Math.Ceiling(m.ActualHeight * nitidez), 96 * nitidez, 96 * nitidez, PixelFormats.Pbgra32);
                r.Render(m);
                r.Freeze();
                return r;
            }
            finally { w.Close(); }
        }

        static BitmapSource paisaje;
        /// Imagen de ejemplo para la foto y la carátula.
        static BitmapSource Paisaje()
        {
            if (paisaje != null) return paisaje;
            var v = new DrawingVisual();
            using (var d = v.RenderOpen())
            {
                var cielo = new LinearGradientBrush(Rgb("FF8A4C"), Rgb("7A2A8C"), 90); cielo.GradientStops.Insert(1, new GradientStop(Rgb("F0506E"), 0.5));
                d.DrawRectangle(cielo, null, new Rect(0, 0, 420, 420));
                d.DrawEllipse(new SolidColorBrush(Rgb("FFE3A0")), null, new Point(215, 205), 62, 62);
                d.DrawGeometry(new SolidColorBrush(Rgb("8E2A6B")), null, Geometry.Parse("M0,250 C90,215 160,275 250,245 S370,225 420,255 V420 H0 Z"));
                d.DrawGeometry(new SolidColorBrush(Rgb("4A1A55")), null, Geometry.Parse("M0,305 C110,270 200,335 300,300 S390,290 420,300 V420 H0 Z"));
            }
            var r = new RenderTargetBitmap(420, 420, 96, 96, PixelFormats.Pbgra32);
            r.Render(v); r.Freeze();
            return paisaje = r;
        }
    }

    /// Bajada y subida de los últimos segundos.
    class Grafico : FrameworkElement
    {
        public const int Puntos = 45;
        readonly List<Point> datos = new List<Point>();
        public Brush A, B;

        public void Poner(double a, double b)
        {
            datos.Add(new Point(a, b));
            if (datos.Count > Puntos) datos.RemoveAt(0);
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            var gris = new Pen(new SolidColorBrush(Color.FromArgb(0x40, 128, 128, 128)), 1);
            for (int i = 0; i <= 2; i++) { double y = Math.Round((h - 1) * i / 2) + 0.5; dc.DrawLine(gris, new Point(0, y), new Point(w, y)); }
            if (datos.Count < 2) return;
            double tope = Math.Max(datos.Max(p => Math.Max(p.X, p.Y)) * 1.12, 1);
            Trazo(dc, datos.Select(p => p.X / tope).ToList(), A, w, h); Trazo(dc, datos.Select(p => p.Y / tope).ToList(), B, w, h);
        }

        static void Trazo(DrawingContext dc, List<double> v, Brush color, double w, double h)
        {
            Func<int, Point> p = i => new Point(w - (v.Count - 1 - i) * w / (Puntos - 1), (h - 2) * (1 - v[i]) + 1);
            foreach (bool area in new[] { true, false })
            {
                var g = new StreamGeometry();
                using (var c = g.Open())
                {
                    c.BeginFigure(area ? new Point(p(0).X, h) : p(0), area, area);
                    for (int i = area ? 0 : 1; i < v.Count; i++) c.LineTo(p(i), true, true);
                    if (area) c.LineTo(new Point(w, h), false, false);
                }
                if (area) { dc.PushOpacity(0.22); dc.DrawGeometry(color, null, g); dc.Pop(); }
                else dc.DrawGeometry(null, new Pen(color, 2) { LineJoin = PenLineJoin.Round }, g);
            }
        }
    }

    /// Un punto por día: llenos los que pasaron, naranjo el de hoy.
    class DiasDelAño : FrameworkElement
    {
        public static readonly DependencyProperty PincelProperty = DependencyProperty.Register("Pincel", typeof(Brush), typeof(DiasDelAño), new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));
        const int Columnas = 26;
        int hoy, total;
        public void Poner(int d, int t) { if (d == hoy && t == total) return; hoy = d; total = t; InvalidateVisual(); }

        protected override void OnRender(DrawingContext dc)
        {
            var b = (Brush)GetValue(PincelProperty); var naranjo = new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A));
            double px = (ActualWidth - 6) / (Columnas - 1), py = (ActualHeight - 6) / 14;
            for (int i = 0; i < total; i++)
            {
                var c = new Point(3 + i % Columnas * px, 3 + i / Columnas * py);
                if (i + 1 == hoy) { dc.DrawEllipse(naranjo, null, c, 3.6, 3.6); continue; }
                dc.PushOpacity(i + 1 < hoy ? 0.9 : 0.25); dc.DrawEllipse(b, null, c, 2.5, 2.5); dc.Pop();
            }
        }
    }
}
