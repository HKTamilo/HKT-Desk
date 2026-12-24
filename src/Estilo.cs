using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace HKTDesk
{
    /// Un look completo. Los campos en null dejan lo que el usuario ya tiene.
    public class Estilo
    {
        public string Nombre, Detalle;
        public bool? Oscuro;          // null: respeta el tema actual
        public string Acento;
        public string BarraModo, BarraColor;
        public int BarraOpacidad, BarraRadio;
        public bool BarraLinea, Dock, Izquierda;
        public bool? Vidrio;
        public string Titulo = "", TextoTitulo = "", Borde = "";
        public int Esquinas;
        public string WidgetFondo, WidgetTexto;
        public int WidgetOpacidad;

        public static readonly Estilo[] Todos =
        {
            new Estilo { Nombre = "Apple", Detalle = "Dock flotante, ventanas redondeadas y azul de macOS. Respeta tu tema claro u oscuro.",
                Acento = "007AFF", BarraModo = "color", BarraColor = "1C1C1E", BarraOpacidad = 60, BarraRadio = 16, Dock = true, Esquinas = 2 },
            new Estilo { Nombre = "Sora", Detalle = "Negro y naranjo, con dock flotante y borde encendido en las ventanas.",
                Oscuro = true, Acento = "E84A1C", BarraModo = "color", BarraColor = "0F0F10", BarraOpacidad = 80, BarraRadio = 16, Dock = true,
                Titulo = "0F0F10", TextoTitulo = "FF7A4D", Borde = "E84A1C", Esquinas = 2, WidgetFondo = "0F0F10", WidgetTexto = "FF7A4D", WidgetOpacidad = 80 },
            new Estilo { Nombre = "Hacker", Detalle = "Negro y verde, esquinas rectas y todo alineado a la izquierda.",
                Oscuro = true, Acento = "00A844", BarraModo = "color", BarraColor = "000000", BarraOpacidad = 88, BarraLinea = true, Izquierda = true, Vidrio = false,
                Titulo = "000000", TextoTitulo = "33FF77", Borde = "00A844", Esquinas = 1, WidgetFondo = "000000", WidgetTexto = "33FF77", WidgetOpacidad = 85 },
            new Estilo { Nombre = "Minimalista", Detalle = "Barra transparente, sin línea ni botones de más, y widgets apenas marcados.",
                Oscuro = true, Acento = "6B7280", BarraModo = "transparente", BarraColor = "000000", Vidrio = false,
                WidgetFondo = "000000", WidgetTexto = "FFFFFF", WidgetOpacidad = 45 }
        };

        static Brush Pincel(string rgb, int opacidad)
        {
            var c = Widget.Rgb(rgb);
            c.A = (byte)(opacidad * 255 / 100);
            return new SolidColorBrush(c);
        }

        static void Poner(Canvas c, FrameworkElement e, double x, double y, double w, double h)
        {
            e.Width = w; e.Height = h;
            Canvas.SetLeft(e, x); Canvas.SetTop(e, y);
            c.Children.Add(e);
        }

        /// Escritorio en miniatura dibujado con los mismos valores que se aplican.
        public UIElement VistaPrevia(double w, double h)
        {
            var c = new Canvas { Width = w, Height = h, Clip = new RectangleGeometry(new Rect(0, 0, w, h), 9, 9) };
            var fondo = new LinearGradientBrush(Color.FromRgb(0x7F, 0xB8, 0xF5), Color.FromRgb(0x7A, 0x4F, 0xD8), 35);
            fondo.GradientStops.Insert(1, new GradientStop(Color.FromRgb(0x3F, 0x6F, 0xE8), 0.55));
            Poner(c, new Border { Background = fondo }, 0, 0, w, h);

            double r = Esquinas == 1 ? 0 : 6;
            var ventana = new DockPanel();
            var titulo = new Border { Height = 15, Background = Pincel(Titulo == "" ? "2A2D33" : Titulo, 100), CornerRadius = new CornerRadius(r, r, 0, 0) };
            titulo.Child = new Border { Width = 34, Height = 3, CornerRadius = new CornerRadius(1.5), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(8, 0, 0, 0), Background = Pincel(TextoTitulo == "" ? "C9CED6" : TextoTitulo, 100) };
            DockPanel.SetDock(titulo, System.Windows.Controls.Dock.Top);
            ventana.Children.Add(titulo);
            var cuerpo = new Border { Background = Pincel("1B1E23", 100), CornerRadius = new CornerRadius(0, 0, r, r) };
            cuerpo.Child = new Border { Width = 40, Height = 9, CornerRadius = new CornerRadius(Esquinas == 1 ? 0 : 3), Background = Pincel(Acento, 100), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(9) };
            ventana.Children.Add(cuerpo);
            Poner(c, new Border { Child = ventana, CornerRadius = new CornerRadius(r), BorderThickness = new Thickness(1), BorderBrush = Pincel(Borde == "" ? "4A505A" : Borde, 100) }, 22, 14, w * 0.5, h - 54);

            string texto = WidgetTexto ?? "FFFFFF";
            var hora = new TextBlock { Text = "17:20", FontSize = 17, FontWeight = FontWeights.Light, Foreground = Pincel(texto, 100), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            Poner(c, new Border { Child = hora, CornerRadius = new CornerRadius(6), Background = Pincel(WidgetFondo ?? "15181E", WidgetFondo == null ? 70 : WidgetOpacidad) }, w - 84, 14, 66, 34);

            double margen = Dock ? w * 0.27 : 0, alto = 20, y = h - alto - (Dock ? 5 : 0);
            Poner(c, new Border
            {
                CornerRadius = new CornerRadius(BarraRadio * 0.45), Background = Pincel(BarraColor, BarraModo == "transparente" ? 0 : BarraOpacidad),
                BorderThickness = new Thickness(0, BarraLinea ? 1 : 0, 0, 0), BorderBrush = Pincel("FFFFFF", 25)
            }, margen, y, w - 2 * margen, alto);
            double x = Izquierda ? 8 : w / 2 - 36;
            for (int i = 0; i < 5; i++)
                Poner(c, new Border { CornerRadius = new CornerRadius(2.5), Background = i == 0 ? Pincel(Acento, 100) : Pincel("E6E9ED", 85) }, x + i * 15, y + 5, 10, 10);
            return c;
        }
    }
}
