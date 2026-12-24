using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace HKTDesk
{
    /// Galería de widgets: cada tarjeta muestra el widget tal como queda, con tus colores.
    public partial class Principal
    {
        class Modelo { public string Tipo, Estilo, Nombre, Detalle; public bool Unico; }

        static readonly Modelo[] Modelos =
        {
            new Modelo { Tipo = "Reloj", Nombre = "Reloj digital", Detalle = "La hora en grande y la fecha." },
            new Modelo { Tipo = "Reloj", Estilo = "apilado", Nombre = "Reloj apilado", Detalle = "La hora sobre los minutos, en letra gruesa." },
            new Modelo { Tipo = "Música", Estilo = "tarjeta", Nombre = "Música, tarjeta", Detalle = "Carátula grande, progreso y controles.", Unico = true },
            new Modelo { Tipo = "Letra", Nombre = "Letra", Detalle = "La letra de lo que suena, a su ritmo.", Unico = true },
            new Modelo { Tipo = "Letra", Estilo = "manuscrita", Nombre = "Letra manuscrita", Detalle = "La misma, como escrita a mano.", Unico = true },
            new Modelo { Tipo = "Reloj", Estilo = "analogo", Nombre = "Reloj análogo", Detalle = "Con agujas y segundero." },
            new Modelo { Tipo = "Música", Nombre = "Música", Detalle = "La carátula late con los golpes de bajo.", Unico = true },
            new Modelo { Tipo = "Música", Estilo = "vinilo", Nombre = "Música, vinilo", Detalle = "La carátula gira en un disco.", Unico = true },
            new Modelo { Tipo = "Clima", Nombre = "Clima", Detalle = "Ahora y los próximos días en tu ciudad." },
            new Modelo { Tipo = "Calendario", Nombre = "Calendario", Detalle = "El mes, con el día de hoy marcado." },
            new Modelo { Tipo = "Tareas", Nombre = "Tareas", Detalle = "Una lista para ir marcando.", Unico = true },
            new Modelo { Tipo = "Notas", Nombre = "Notas", Detalle = "Escribe directo en el escritorio.", Unico = true },
            new Modelo { Tipo = "Temporizador", Nombre = "Temporizador", Detalle = "Para concentrarte. Avisa al terminar." },
            new Modelo { Tipo = "Cuenta regresiva", Nombre = "Cuenta regresiva", Detalle = "Los días que faltan para una fecha." },
            new Modelo { Tipo = "Horas del mundo", Nombre = "Horas del mundo", Detalle = "Nueva York, Madrid y Tokio." },
            new Modelo { Tipo = "Año", Nombre = "Año", Detalle = "Un punto por día y cuántos quedan." },
            new Modelo { Tipo = "Sistema", Nombre = "Sistema", Detalle = "Procesador, memoria y disco." },
            new Modelo { Tipo = "Red", Nombre = "Red", Detalle = "Velocidad de bajada y de subida." },
            new Modelo { Tipo = "Claude", Nombre = "Uso de Claude", Detalle = "Cuánto llevas de tu plan." },
            new Modelo { Tipo = "GitHub", Nombre = "GitHub", Detalle = "Tus repositorios públicos recientes." },
            new Modelo { Tipo = "Foto", Nombre = "Foto", Detalle = "Una imagen tuya en el escritorio." }
        };

        static readonly Dictionary<Modelo, BitmapSource> vistas = new Dictionary<Modelo, BitmapSource>();
        readonly Dictionary<Modelo, Image> cuadros = new Dictionary<Modelo, Image>();
        DispatcherTimer pintor;

        UIElement Galeria()
        {
            var w = new WrapPanel { Width = 632, Margin = new Thickness(0, 0, -12, 6), HorizontalAlignment = HorizontalAlignment.Left };
            if (indexando < 0) cuadros.Clear();
            foreach (var x in Modelos)
            {
                var m = x;
                if (indexando >= 0) { indice.Add(new Hallazgo { Id = indexando, Nombre = m.Nombre, Texto = Llano(m.Nombre) }); continue; }
                bool puesto = m.Unico && a.Widgets.Any(q => q.Tipo == m.Tipo && q.Estilo == m.Estilo);
                var img = new Image { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(12) };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                BitmapSource ya;
                if (vistas.TryGetValue(m, out ya)) img.Source = ya;
                cuadros[m] = img;
                var fondo = new LinearGradientBrush(Color.FromRgb(0x7D, 0xB9, 0xF5), Color.FromRgb(0x7D, 0x4F, 0xD8), 25);
                fondo.GradientStops.Insert(1, new GradientStop(Color.FromRgb(0x3E, 0x6F, 0xE6), 0.55));
                var s = new StackPanel();
                s.Children.Add(new Border { Width = 280, Height = 180, CornerRadius = new CornerRadius(10), Background = fondo, Child = img });
                var pie = new DockPanel { Margin = new Thickness(4, 9, 4, 3) };
                var accion = new TextBlock { Text = puesto ? "En el escritorio" : "Agregar", FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = Pincel(puesto ? "Tenue" : "Acento"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8, 1, 0, 0) };
                DockPanel.SetDock(accion, Dock.Right);
                var t = new StackPanel();
                t.Children.Add(new TextBlock { Text = m.Nombre, FontWeight = FontWeights.SemiBold });
                t.Children.Add(new TextBlock { Text = m.Detalle, FontSize = 12, Foreground = Pincel("Tenue"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0) });
                pie.Children.Add(accion); pie.Children.Add(t);
                s.Children.Add(pie);
                var b = new Button { Content = s, Style = (Style)Resources["Tarjeta"], Width = 304 };
                AutomationProperties.SetName(b, puesto ? m.Nombre + ", en el escritorio" : "Agregar " + m.Nombre);
                b.Click += delegate { Elegir(m); };
                var borde = new Border { Child = b, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 12, 12) };
                if (m.Nombre == destacar && destacada == null) destacada = borde;
                w.Children.Add(borde);
            }
            if (indexando < 0) PintarGaleria(60);
            return w;
        }

        /// Dibuja las vistas de a una, para que la página abra al instante.
        void PintarGaleria(int espera)
        {
            if (pintor != null) pintor.Stop();
            var faltan = new Queue<Modelo>(Modelos);
            var t = pintor = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(espera) };
            t.Tick += delegate
            {
                t.Interval = TimeSpan.FromMilliseconds(10);
                if (faltan.Count == 0 || actual != 6) { t.Stop(); return; }
                var m = faltan.Dequeue();
                Image i;
                if (cuadros.TryGetValue(m, out i)) i.Source = vistas[m] = Widget.Vista(m.Tipo, m.Estilo, 1.25);
            };
            t.Start();
        }

        void Elegir(Modelo m)
        {
            if (m.Unico)
            {
                var w = Widget.Abiertos.FirstOrDefault(x => x.Conf.Tipo == m.Tipo);
                if (w != null)
                {
                    if (w.Conf.Estilo == m.Estilo) Aviso(m.Nombre + " ya está en el escritorio.", false);
                    else { w.Estilar(m.Estilo); Aviso(m.Nombre + " en el escritorio", false); }
                    return;
                }
            }
            Action<string> poner = dato => { Widget.Agregar(m.Tipo, dato, m.Estilo); Aviso(m.Nombre + " en el escritorio", false); };
            if (m.Tipo == "Foto") { string f = Archivo("Imágenes|*.jpg;*.jpeg;*.png;*.bmp"); if (f != null) poner(f); }
            else if (m.Tipo == "GitHub" && a.GitHub == "") Pedir("¿Cuál es tu usuario de GitHub?", "Solo se consultan sus repositorios públicos.", "Agregar", "Usuario", "", s => { a.GitHub = s; poner(s); });
            else if (m.Tipo == "GitHub") poner(a.GitHub);
            else if (m.Tipo == "Clima" || m.Tipo == "Cuenta regresiva") Configurar(m.Tipo, null, poner);
            else poner(null);
        }

        /// Pide la ciudad o la fecha, al agregar el widget o al cambiarlo con clic derecho.
        internal void Configurar(string tipo, string dato, Action<string> f)
        {
            if (tipo == "Clima")
            {
                Pedir("¿De qué ciudad?", "El nombre se envía a Open-Meteo, el servicio del pronóstico.", dato == null ? "Agregar" : "Cambiar", "Ciudad", dato ?? "", f);
                return;
            }
            DateTime dia; string nombre;
            if (!Widget.LeerCuenta(dato, out dia, out nombre)) dia = new DateTime(DateTime.Today.Year + 1, 1, 1);
            var n = new TextBox { Text = nombre, MaxLength = 40 };
            var d = new TextBox { Text = dia.ToString("dd-MM-yyyy"), MaxLength = 10 };
            var es = new CultureInfo("es-CL");
            Hoja("¿Qué estás esperando?", "Escribe la fecha como día, mes y año.", dato == null ? "Agregar" : "Cambiar", new[] { Campo("Nombre", n), Campo("Fecha", d) }, n, () =>
            {
                if (n.Text.Trim() == "") return "Ponle un nombre.";
                return DateTime.TryParseExact(d.Text.Trim().Replace('/', '-').Replace('.', '-'), new[] { "d-M-yyyy", "d-M-yy" }, es, DateTimeStyles.None, out dia) ? null : "Esa fecha no existe. Ejemplo: 31-12-2027.";
            }, () => f(dia.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "|" + n.Text.Trim()));
        }

        UIElement Campo(string nombre, TextBox t)
        {
            var s = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            s.Children.Add(new TextBlock { Text = nombre, FontSize = 12, Foreground = Pincel("Tenue"), Margin = new Thickness(2, 0, 0, 4) });
            AutomationProperties.SetName(t, nombre);
            s.Children.Add(t);
            return s;
        }

        internal void Pedir(string titulo, string texto, string accion, string nombre, string valor, Action<string> f)
        {
            var t = new TextBox { Text = valor, MaxLength = 60 };
            Hoja(titulo, texto, accion, new[] { Campo(nombre, t) }, t, () => t.Text.Trim() == "" ? "Escribe algo para continuar." : null, () => f(t.Text.Trim()));
        }

        public void Notificar(string titulo, string texto) { if (bandeja != null) bandeja.ShowBalloonTip(8000, titulo, texto, System.Windows.Forms.ToolTipIcon.None); }
    }
}
