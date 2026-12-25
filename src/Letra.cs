using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace HKTDesk
{
    class Verso { public double T; public string S; }

    /// Letra sincronizada de LRCLIB, un servicio abierto y sin cuenta. Solo se envían el título y el artista.
    static class Letras
    {
        static readonly Dictionary<string, List<Verso>> vistas = new Dictionary<string, List<Verso>>();

        /// null si nadie la ha sincronizado. Lanza una excepción si no hay conexión.
        public static async Task<List<Verso>> Pedir(string titulo, string artista, double duracion)
        {
            string clave = titulo + "|" + artista + "|" + Math.Round(duracion / 5);
            List<Verso> l;
            if (vistas.TryGetValue(clave, out l)) return l;
            string t = Limpio(titulo), a = Autor(artista);
            var intentos = new List<string[]> { new[] { t, a } };
            // En YouTube el título suele traer "Artista - Canción".
            int g = t.IndexOf(" - ", StringComparison.Ordinal);
            if (g > 0) intentos.Insert(0, new[] { t.Substring(g + 3).Trim(), Autor(t.Substring(0, g)) });
            foreach (var x in intentos)
                foreach (string q in new[] { "track_name=" + Uri.EscapeDataString(x[0]) + "&artist_name=" + Uri.EscapeDataString(x[1]), "q=" + Uri.EscapeDataString(x[0] + " " + x[1]) })
                {
                    if (l != null || x[0] == "" || x[1] == "") continue;
                    string s;
                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                    using (var w = new WebClient { Encoding = Encoding.UTF8 })
                    {
                        w.Headers.Add("User-Agent", "HKT-Desk");
                        s = await w.DownloadStringTaskAsync(new Uri("https://lrclib.net/api/search?" + q));
                    }
                    l = await Task.Run(() => Elegir(s, x[1], duracion));
                }
            if (vistas.Count > 60) vistas.Clear();
            return vistas[clave] = l;
        }

        static List<Verso> Elegir(string json, string artista, double duracion)
        {
            List<Verso> mejor = null; double menor = double.MaxValue;
            foreach (var o in (IEnumerable)new JavaScriptSerializer { MaxJsonLength = 16000000 }.DeserializeObject(json))
            {
                var d = (Dictionary<string, object>)o; object v;
                string s = d.TryGetValue("syncedLyrics", out v) ? v as string : null, suyo = Llano(d.TryGetValue("artistName", out v) ? v as string : "");
                if (string.IsNullOrEmpty(s) || !(suyo.Contains(Llano(artista)) || suyo != "" && Llano(artista).Contains(suyo))) continue;
                double largo = d.TryGetValue("duration", out v) && v != null ? Convert.ToDouble(v, CultureInfo.InvariantCulture) : 0;
                double lejos = duracion > 0 && largo > 0 ? Math.Abs(largo - duracion) : 10;
                if (lejos > 15 || lejos >= menor) continue; // otra versión: los tiempos no calzarían
                var l = Leer(s);
                if (l.Count > 0) { mejor = l; menor = lejos; }
            }
            return mejor;
        }

        internal static List<Verso> Leer(string lrc)
        {
            var l = new List<Verso>();
            foreach (var r in lrc.Split('\n'))
            {
                var m = Regex.Matches(r, @"\[(\d+):(\d+(?:\.\d+)?)\]");
                if (m.Count == 0) continue;
                string s = Regex.Replace(r, @"\[[^\]]*\]|<\d+:[\d.]+>", "").Trim();
                foreach (Match x in m) l.Add(new Verso { T = int.Parse(x.Groups[1].Value) * 60 + double.Parse(x.Groups[2].Value, CultureInfo.InvariantCulture), S = s == "" ? "♪" : s });
            }
            return l.OrderBy(x => x.T).ToList();
        }

        internal static string Limpio(string t)
        {
            const string sobra = "official|oficial|video|audio|lyric|letra|remaster|visuali|feat|ft\\.|prod|hd\\b|4k|live session|explicit";
            t = Regex.Replace(t ?? "", @"\s*[\(\[][^\)\]]*(" + sobra + @")[^\)\]]*[\)\]]", "", RegexOptions.IgnoreCase);
            t = Regex.Replace(t, @"\s+-\s+[^-]*(official|oficial|remaster|lyric|audio)[^-]*$", "", RegexOptions.IgnoreCase);
            return Regex.Replace(t, @"\s+(feat\.?|ft\.)\s.*$|\s*\|.*$", "", RegexOptions.IgnoreCase).Trim();
        }

        internal static string Autor(string a)
        {
            a = Regex.Replace(a ?? "", @"\s+-\s+(Topic|Tema)$|VEVO$|\s+Official$", "", RegexOptions.IgnoreCase);
            return Regex.Split(a, @",|;|\s&\s|\s+(?:feat|ft)\.?\s|\s+x\s", RegexOptions.IgnoreCase)[0].Trim();
        }

        static string Llano(string s)
        {
            var b = new StringBuilder();
            foreach (char c in (s ?? "").ToLowerInvariant().Normalize(NormalizationForm.FormD)) if (char.IsLetterOrDigit(c)) b.Append(c);
            return b.ToString();
        }
    }

    public partial class Widget
    {
        // ---------- tipografías ----------
        static FontFamily rubik;
        /// Rubik viene dentro del programa; Windows necesita el archivo en disco para usarla.
        static FontFamily Rubik()
        {
            if (rubik != null) return rubik;
            try
            {
                string c = System.IO.Path.Combine(Datos.Carpeta, "fuentes");
                Directory.CreateDirectory(c);
                foreach (string n in new[] { "Rubik.ttf", "OFL-Rubik.txt" })
                    using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(n + ".gz"))
                    {
                        // Los últimos cuatro bytes de un gzip son el tamaño del original.
                        var fin = new byte[4];
                        s.Seek(-4, SeekOrigin.End); s.Read(fin, 0, 4); s.Position = 0;
                        var f = new FileInfo(System.IO.Path.Combine(c, n));
                        if (f.Exists && f.Length == BitConverter.ToInt32(fin, 0)) continue;
                        using (var g = new System.IO.Compression.GZipStream(s, System.IO.Compression.CompressionMode.Decompress))
                        using (var d = f.Create()) g.CopyTo(d);
                    }
                return rubik = new FontFamily(new Uri(c + "\\"), "./#Rubik");
            }
            catch (Exception) { return new FontFamily("Bahnschrift, Segoe UI"); } // carpeta sin permiso de escritura
        }

        public static FontFamily Familia(string nombre) { return nombre == "Rubik" ? Rubik() : new FontFamily((nombre ?? "Segoe UI Variable Display") + ", Segoe UI"); }

        /// La que trae cada diseño mientras no se elija otra.
        public static string FuenteDe(WidgetConf c)
        {
            return c.Fuente ?? (c.Tipo == "Letra" ? (c.Estilo == "manuscrita" ? "Ink Free" : "Rubik") : c.Estilo == "apilado" || c.Estilo == "tarjeta" ? "Rubik" : "Segoe UI Variable Display");
        }

        /// Nombre y clave de cada diseño del widget.
        public static string[] Diseños(string tipo)
        {
            return tipo == "Música" ? new[] { "Pelota", null, "Vinilo", "vinilo", "Tarjeta", "tarjeta" } : tipo == "Reloj" ? new[] { "Digital", null, "Apilado", "apilado", "Análogo", "analogo" } : tipo == "Letra" ? new[] { "Moderna", null, "Manuscrita", "manuscrita" } : new string[0];
        }

        static WidgetConf Nuevo(string tipo, string dato, string estilo)
        {
            return new WidgetConf { Tipo = tipo, Dato = dato ?? (estilo == "tarjeta" ? "caratula" : null), Estilo = estilo, Escala = 1, Fondo = tipo == "Letra" || estilo == "apilado" ? "ninguno" : null };
        }

        // ---------- reloj apilado ----------
        UIElement CrearApilado()
        {
            var p = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            Func<TextBlock> numero = () =>
            {
                var t = Texto(96, 1); t.FontWeight = FontWeights.Bold; t.HorizontalAlignment = HorizontalAlignment.Center;
                t.LineStackingStrategy = LineStackingStrategy.BlockLineHeight; t.LineHeight = 92;
                Typography.SetNumeralAlignment(t, FontNumeralAlignment.Tabular);
                p.Children.Add(t);
                return t;
            };
            var h = numero(); var m = numero();
            // La hora lleva el color; los minutos, uno más suave.
            var tinte = Conf.Color == null ? Rgb("A9C7FF") : Rgb(Conf.Color);
            h.Foreground = new SolidColorBrush(tinte);
            if (Conf.Color != null) m.Foreground = new SolidColorBrush(Mezcla(tinte, Colors.White, 0.72));
            var s = Texto(22, 0.8); s.HorizontalAlignment = HorizontalAlignment.Center; s.FontWeight = FontWeights.Medium;
            var f = Texto(19, 0.85); f.HorizontalAlignment = HorizontalAlignment.Center; f.FontWeight = FontWeights.Medium; f.Margin = new Thickness(0, 6, 0, 0);
            if (Conf.Segundos) p.Children.Add(s);
            if (!Conf.SinFecha) p.Children.Add(f);
            reloj.Interval = TimeSpan.FromSeconds(1);
            tic = delegate { var t = DateTime.Now; h.Text = t.ToString("HH"); m.Text = t.ToString("mm"); s.Text = t.ToString("ss"); f.Text = t.ToString("dddd d", Es); };
            return p;
        }

        static Color Mezcla(Color a, Color b, double k) { return Color.FromRgb((byte)(a.R + (b.R - a.R) * k), (byte)(a.G + (b.G - a.G) * k), (byte)(a.B + (b.B - a.B) * k)); }

        // ---------- música en tarjeta ----------
        UIElement CrearTarjeta()
        {
            var m = new Musica();
            var g = new Grid { MinWidth = 252, MinHeight = 360, VerticalAlignment = VerticalAlignment.Stretch };
            g.RowDefinitions.Add(new RowDefinition()); g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            double r = ConVidrio ? HKTDesk.Vidrio.Radio / Conf.Escala : 16;
            var tapa = new Border { Margin = new Thickness(-20, -16, -20, 0), CornerRadius = new CornerRadius(r, r, 0, 0) };
            var nota = Texto(64, 0.35); nota.Text = "\uE8D6"; nota.FontFamily = Glifos; nota.HorizontalAlignment = HorizontalAlignment.Center; nota.VerticalAlignment = VerticalAlignment.Center;
            var abajo = new StackPanel { Margin = new Thickness(0, 13, 0, -4) };
            var titulo = Texto(20, 1); titulo.FontWeight = FontWeights.Bold; titulo.TextTrimming = TextTrimming.CharacterEllipsis;
            var artista = Texto(13.5, 1); artista.FontWeight = FontWeights.Medium; artista.TextTrimming = TextTrimming.CharacterEllipsis; artista.Margin = new Thickness(0, 1, 0, 6);
            // Progreso: un clic salta a ese punto.
            var barra = new Grid { Height = 16, Background = Brushes.Transparent, Cursor = Cursors.Hand };
            AutomationProperties.SetName(barra, "Progreso de la canción");
            var riel = new Border { Height = 4, CornerRadius = new CornerRadius(2), Opacity = 0.25 }; Seguir(riel, Border.BackgroundProperty);
            var lleno = new Border { Height = 4, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 }; Seguir(lleno, Border.BackgroundProperty);
            barra.Children.Add(riel); barra.Children.Add(lleno);
            var va = Texto(11.5, 0.7); var falta = Texto(11.5, 0.7); falta.HorizontalAlignment = HorizontalAlignment.Right;
            var tiempos = new Grid(); tiempos.Children.Add(va); tiempos.Children.Add(falta);
            abajo.Children.Add(titulo); abajo.Children.Add(artista); abajo.Children.Add(barra); abajo.Children.Add(tiempos);

            TextBlock gAzar, gRepetir; System.Windows.Shapes.Path x, figura;
            var bAzar = BotonGlifo("Aleatorio", "\uE8B1", out gAzar); var bRepetir = BotonGlifo("Repetir", "\uE8EE", out gRepetir);
            var bAntes = BotonMusica("Anterior", "M2,1 H4 V15 H2 Z M15,1 V15 L5,8 Z", out x); var bLuego = BotonMusica("Siguiente", "M1,1 L11,8 L1,15 Z M12,1 H14 V15 H12 Z", out x);
            var bCentro = BotonMusica("Reproducir o pausar", Musica.IconoPlay, out figura);
            bCentro.Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse("<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'><Grid Width='42' Height='42'><Ellipse Fill='{TemplateBinding Background}'/><ContentPresenter x:Name='c' HorizontalAlignment='Center' VerticalAlignment='Center'/></Grid><ControlTemplate.Triggers><Trigger Property='IsPressed' Value='True'><Setter Property='Opacity' Value='0.7'/></Trigger></ControlTemplate.Triggers></ControlTemplate>");
            System.Windows.Data.BindingOperations.ClearBinding(figura, System.Windows.Shapes.Shape.FillProperty); figura.Fill = new SolidColorBrush(Rgb("17181C"));
            var controles = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new Thickness(-8, 2, -8, 0) };
            foreach (var b in new[] { bAzar, bAntes, bCentro, bLuego, bRepetir }) { b.HorizontalAlignment = HorizontalAlignment.Center; controles.Children.Add(b); }
            if (!Conf.SinControles) abajo.Children.Add(controles);
            Grid.SetRow(abajo, 1);
            g.Children.Add(tapa); g.Children.Add(nota); g.Children.Add(abajo);

            Action<BitmapSource> vestir = b =>
            {
                tapa.Background = b == null ? null : new ImageBrush(b) { Stretch = Stretch.UniformToFill };
                nota.Visibility = b == null ? Visibility.Visible : Visibility.Collapsed;
                var base0 = Rgb(Datos.A.WidgetFondo);
                bool claro = base0.R * 0.3 + base0.G * 0.59 + base0.B * 0.11 > 140;
                var tono = b == null ? Colors.White : Musica.Dominante(b);
                var c = Conf.Color != null ? Rgb(Conf.Color) : b == null ? Rgb(Datos.A.WidgetTexto) : claro ? Mezcla(tono, Colors.Black, 0.5) : Mezcla(tono, Colors.White, 0.35);
                artista.Foreground = bCentro.Background = new SolidColorBrush(c);
                figura.Fill = new SolidColorBrush(c.R * 0.3 + c.G * 0.59 + c.B * 0.11 > 130 ? Rgb("17181C") : Colors.White);
                // El resto de la tarjeta toma un tono de la carátula sobre el color de fondo elegido.
                if (Conf.Dato == "caratula") imagen.Background = b == null ? null : new LinearGradientBrush(Mezcla(tono, base0, 0.56), Mezcla(tono, base0, 0.8), 90);
            };
            Action<double, double> avance = (pos, dur) =>
            {
                bool hay = dur > 0;
                barra.Visibility = tiempos.Visibility = hay ? Visibility.Visible : Visibility.Hidden;
                if (!hay) return;
                lleno.Width = Math.Max(0, Math.Min(1, pos / dur)) * barra.ActualWidth;
                va.Text = Reloj(pos); falta.Text = Reloj(dur);
            };
            if (muestra)
            {
                titulo.Text = "Tu canción"; artista.Text = "Tu artista"; caratula = Paisaje(); vestir(caratula);
                figura.Data = Geometry.Parse(Musica.IconoPausa); va.Text = "1:11"; falta.Text = "3:24"; lleno.Width = 88;
                return g;
            }

            bool ocupado = false, primera = true;
            Func<Task> refrescar = async delegate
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
                        caratula = m.Caratula; vestir(caratula);
                        if (Animar) { tapa.BeginAnimation(OpacityProperty, Curva(0, 1, 320)); titulo.BeginAnimation(OpacityProperty, Curva(0, 1, 260)); }
                    }
                    figura.Data = Musica.Icono(m.Sonando);
                    avance(m.Posicion, m.Duracion);
                    controles.IsEnabled = m.HaySesion; controles.Opacity = m.HaySesion ? 1 : 0.35;
                    bAzar.IsEnabled = m.PuedeAzar; gAzar.Opacity = !m.PuedeAzar ? 0.25 : m.Azar ? 1 : 0.55;
                    bRepetir.IsEnabled = m.PuedeRepetir; gRepetir.Opacity = !m.PuedeRepetir ? 0.25 : m.Repite != 0 ? 1 : 0.55; gRepetir.Text = m.Repite == 1 ? "\uE8ED" : "\uE8EE";
                }
                catch (Exception) { titulo.Text = "Sin control de música"; artista.Text = "Windows no respondió. Reintentando…"; primera = true; }
                finally { ocupado = false; }
            };
            Action<Button, Func<Task>> al = (b, f) => { b.Click += async delegate { try { await f(); await refrescar(); } catch (Exception) { } }; }; // el reproductor se cerró
            al(bAntes, m.Anterior); al(bLuego, m.Siguiente); al(bCentro, m.Alternar); al(bAzar, m.Mezclar); al(bRepetir, m.Repetir);
            barra.MouseLeftButtonDown += async (o, e) =>
            {
                e.Handled = true;
                double k = e.GetPosition(barra).X / Math.Max(1, barra.ActualWidth);
                try { await m.Saltar(k * m.Duracion); avance(k * m.Duracion, m.Duracion); } catch (Exception) { }
            };
            reloj.Interval = TimeSpan.FromSeconds(1);
            tic = delegate { refrescar(); };
            return g;
        }

        static string Reloj(double s) { var t = TimeSpan.FromSeconds(Math.Max(0, s)); return (int)t.TotalMinutes + ":" + t.Seconds.ToString("00"); }

        // ---------- letra ----------
        UIElement CrearLetra()
        {
            const double Alto = 258, Foco = 74;
            bool mano = Conf.Estilo == "manuscrita";
            var g = new Grid { Width = 354, Height = Alto, ClipToBounds = true };
            var borde = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            foreach (var q in new[] { new { C = (byte)0, P = 0.0 }, new { C = (byte)255, P = 0.2 }, new { C = (byte)255, P = 0.68 }, new { C = (byte)0, P = 1.0 } }) borde.GradientStops.Add(new GradientStop(Color.FromArgb(q.C, 0, 0, 0), q.P));
            var lienzo = new Canvas { OpacityMask = borde };
            var sube = new TranslateTransform(0, Foco);
            var hoja = new StackPanel { Width = 354, RenderTransform = sube };
            lienzo.Children.Add(hoja);
            // Sin esto la máscara se mediría solo sobre las líneas y no sobre el widget.
            lienzo.Children.Add(new System.Windows.Shapes.Rectangle { Width = 354, Height = Alto, Fill = Brushes.Transparent });
            var aviso = Texto(17, 0.7); aviso.TextWrapping = TextWrapping.Wrap; aviso.TextAlignment = TextAlignment.Center; aviso.VerticalAlignment = VerticalAlignment.Center; aviso.HorizontalAlignment = HorizontalAlignment.Center;
            g.Children.Add(lienzo); g.Children.Add(aviso);

            List<Verso> letra = null;
            var filas = new List<WrapPanel>();
            int actual = -2;
            Action<string> decir = s => { letra = null; filas.Clear(); hoja.Children.Clear(); actual = -2; aviso.Text = s; };
            Action<List<Verso>> armar = l =>
            {
                decir(""); letra = l;
                foreach (var v in l)
                {
                    var f = new WrapPanel { Margin = new Thickness(0, 0, 0, mano ? 13 : 15), Opacity = 0.3 };
                    foreach (string s in v.S.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        var t = Texto(mano ? 27 : 23, 1); t.Text = s + " "; t.FontWeight = mano ? FontWeights.SemiBold : FontWeights.Bold;
                        f.Children.Add(t);
                    }
                    hoja.Children.Add(f); filas.Add(f);
                }
                sube.BeginAnimation(TranslateTransform.YProperty, null); sube.Y = Foco;
                hoja.Measure(new Size(354, double.PositiveInfinity)); hoja.Arrange(new Rect(0, 0, 354, hoja.DesiredSize.Height));
            };
            Action<double> poner = s =>
            {
                if (letra == null) return;
                int n = letra.FindLastIndex(v => v.T <= s);
                if (n != actual)
                {
                    actual = n;
                    for (int i = 0; i < filas.Count; i++)
                    {
                        double o = i == n ? 1 : i < n ? 0.28 : Math.Max(0.2, 0.5 - 0.1 * (i - n));
                        if (Math.Abs(filas[i].Opacity - o) > 0.01) { if (Animar && !muestra && Math.Abs(i - n) < 6) filas[i].BeginAnimation(OpacityProperty, Curva(filas[i].Opacity, o, 420)); else { filas[i].BeginAnimation(OpacityProperty, null); filas[i].Opacity = o; } }
                        if (i != n) foreach (UIElement p in filas[i].Children) p.Opacity = 1;
                    }
                    double y = Foco - (n < 0 ? 0 : filas[n].TranslatePoint(new Point(0, 0), hoja).Y);
                    if (Animar && !muestra) sube.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(y, TimeSpan.FromMilliseconds(620)) { EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut } });
                    else { sube.BeginAnimation(TranslateTransform.YProperty, null); sube.Y = y; }
                }
                if (n < 0) return;
                // El servicio da el tiempo de cada línea; dentro de ella las palabras se reparten según su largo.
                double dura = Math.Min(n + 1 < letra.Count ? letra[n + 1].T - letra[n].T : 5, 0.9 + letra[n].S.Length * 0.11) * 0.92;
                double va = Math.Max(0, (s - letra[n].T) / Math.Max(0.3, dura)) * letra[n].S.Length, c = 0;
                foreach (TextBlock t in filas[n].Children)
                {
                    double k = Math.Max(0, Math.Min(1, (va - c) / Math.Max(1, t.Text.Length - 1))), o = 0.42 + 0.58 * k;
                    if (Math.Abs(t.Opacity - o) > 0.005) t.Opacity = o;
                    c += t.Text.Length;
                }
            };
            if (muestra)
            {
                armar(new List<Verso> { new Verso { T = 0, S = "Cae la tarde en la ciudad" }, new Verso { T = 4, S = "y la luz se queda aquí" }, new Verso { T = 8, S = "cada hora es un lugar" }, new Verso { T = 12, S = "cada nota va por ti" } });
                poner(5.4);
                return g;
            }

            var m = new Musica();
            bool ocupado = false, primera = true; int pedido = 0; string cancion = null; double largo = 0; var otra = DateTime.MaxValue;
            var fino = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(50) };
            fino.Tick += delegate { poner(m.Posicion + 0.2); };
            Closed += delegate { fino.Stop(); };
            Func<Task> buscar = async delegate
            {
                int este = ++pedido;
                decir("Buscando la letra…"); otra = DateTime.MaxValue;
                try
                {
                    var l = await Letras.Pedir(m.Titulo, m.Artista, m.Duracion);
                    if (este != pedido) return; // ya suena otra
                    if (l == null) decir("No encontré la letra sincronizada de esta canción"); else { armar(l); poner(m.Posicion + 0.2); }
                }
                catch (Exception) { if (este == pedido) { decir("No pude buscar la letra. Reintento en un minuto."); otra = DateTime.Now.AddMinutes(1); } }
            };
            aviso.Text = "Pon una canción y aparece su letra";
            reloj.Interval = TimeSpan.FromMilliseconds(500);
            tic = async delegate
            {
                if (ocupado) return;
                ocupado = true;
                try
                {
                    await m.Actualizar();
                    string clave = m.HaySesion && m.Titulo != "" ? m.Titulo + "|" + m.Artista : null;
                    if (clave != cancion || primera) { primera = false; cancion = clave; largo = m.Duracion; if (clave == null) { pedido++; decir("Pon una canción y aparece su letra"); } else { var nada = buscar(); } }
                    else if (clave != null && (DateTime.Now > otra || letra == null && largo <= 0 && m.Duracion > 0)) { largo = m.Duracion; var nada = buscar(); } // la duración suele llegar después del título
                    // Con un juego o video a pantalla completa, o detrás de otra ventana, no se mueve nada.
                    bool vivo = m.Sonando && letra != null && !Conexiones.PantallaCompleta() && !Tapado();
                    if (vivo != fino.IsEnabled) { if (vivo) fino.Start(); else fino.Stop(); }
                    if (!vivo) poner(m.Posicion + 0.2);
                }
                catch (Exception) { decir("Windows no respondió. Reintentando…"); primera = true; }
                finally { ocupado = false; }
            };
            return g;
        }
    }
}
