using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using WF = System.Windows.Forms;

namespace HKTDesk
{
    /// Espacios predefinidos del escritorio: cada widget ocupa casillas completas y nunca encima de otro.
    public static class Rejilla
    {
        const double Paso = 102, Separa = 14;

        class Zona { public Rect Area; public double X, Y; public int Columnas, Filas; }

        static Zona Crear(WF.Screen s)
        {
            double k = WF.Screen.PrimaryScreen.Bounds.Width / SystemParameters.PrimaryScreenWidth;
            var r = s.WorkingArea;
            var z = new Zona { Area = new Rect(r.X / k, r.Y / k, r.Width / k, r.Height / k) };
            z.Columnas = (int)((z.Area.Width - Separa) / Paso); z.Filas = (int)((z.Area.Height - Separa) / Paso);
            // El sobrante se reparte a ambos lados.
            z.X = z.Area.X + Math.Round((z.Area.Width - z.Columnas * Paso + Separa) / 2);
            z.Y = z.Area.Y + Math.Round((z.Area.Height - z.Filas * Paso + Separa) / 2);
            return z;
        }

        static int Casillas(double largo) { return Math.Max(1, (int)Math.Ceiling((largo + Separa - 1) / Paso)); }

        /// Agranda una medida hasta completar casillas.
        public static Size Completar(Size s) { return new Size(Casillas(s.Width) * Paso - Separa, Casillas(s.Height) * Paso - Separa); }

        static IEnumerable<Rect> Libres(Zona z, Size s, List<Rect> ocupados)
        {
            for (int c = z.Columnas - Casillas(s.Width); c >= 0; c--)
                for (int f = 0; f <= z.Filas - Casillas(s.Height); f++)
                {
                    var r = new Rect(new Point(z.X + c * Paso, z.Y + f * Paso), s);
                    var holgura = Rect.Inflate(r, -2, -2);
                    if (!ocupados.Any(o => o.IntersectsWith(holgura))) yield return r;
                }
        }

        /// El espacio libre más cercano, primero en el monitor donde está el centro del widget.
        public static Rect? Cercano(Rect w, List<Rect> ocupados)
        {
            var centro = new Point(w.X + w.Width / 2, w.Y + w.Height / 2);
            foreach (var z in WF.Screen.AllScreens.Select(Crear).OrderBy(z => Fuera(z.Area, centro)))
            {
                var l = Libres(z, w.Size, ocupados).OrderBy(r => (r.TopLeft - w.TopLeft).LengthSquared).Take(1).ToList();
                if (l.Count > 0) return l[0];
            }
            return null;
        }

        /// Para cambiar de tamaño sin saltar a otra parte: el espacio nuevo contiene al anterior, o queda dentro de él.
        public static Rect? Junto(Rect antes, Size s, List<Rect> ocupados)
        {
            var centro = new Point(antes.X + antes.Width / 2, antes.Y + antes.Height / 2);
            var z = WF.Screen.AllScreens.Select(Crear).OrderBy(x => Fuera(x.Area, centro)).First();
            var grande = Rect.Inflate(antes, 1, 1);
            var l = Libres(z, s, ocupados).Where(r => grande.Contains(r) || Rect.Inflate(r, 1, 1).Contains(antes))
                .OrderBy(r => (r.TopLeft - antes.TopLeft).LengthSquared).Take(1).ToList();
            return l.Count > 0 ? l[0] : (Rect?)null;
        }

        /// Para un widget nuevo: monitor principal, por columnas desde la derecha.
        public static Rect? Primero(Size s, List<Rect> ocupados)
        {
            var l = Libres(Crear(WF.Screen.PrimaryScreen), s, ocupados).Take(1).ToList();
            return l.Count > 0 ? l[0] : (Rect?)null;
        }

        static double Fuera(Rect r, Point p)
        {
            double x = Math.Max(0, Math.Max(r.Left - p.X, p.X - r.Right)), y = Math.Max(0, Math.Max(r.Top - p.Y, p.Y - r.Bottom));
            return x * x + y * y;
        }
    }

    /// Marca dónde va a quedar el widget mientras se arrastra.
    class Guia : Window
    {
        public Guia()
        {
            Title = "HKT Desk · Guía";
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            ShowInTaskbar = false; ShowActivated = false; ResizeMode = ResizeMode.NoResize; IsHitTestVisible = false;
            Content = new Border
            {
                CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(2),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0xC0, 255, 255, 255)), Background = new SolidColorBrush(Color.FromArgb(0x38, 255, 255, 255))
            };
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            HwndSource.FromHwnd(new WindowInteropHelper(this).Handle).AddHook(Widget.AlFondo);
        }

        public void Poner(Rect r) { Left = r.X; Top = r.Y; Width = r.Width; Height = r.Height; }
    }
}
