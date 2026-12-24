using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace HKTDesk
{
    /// Paleta sacada de lo que se ve de fondo en el escritorio, también con Wallpaper Engine.
    public class Paleta
    {
        public string Acento, Oscuro, Claro, TextoOscuro, TextoClaro;

        [StructLayout(LayoutKind.Sequential)] struct Rect4 { public int L, T, R, B; }
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string t);
        [DllImport("user32")] static extern bool GetWindowRect(IntPtr h, out Rect4 r);
        [DllImport("user32")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);

        const int Lado = 96;

        /// Lo que hay detrás de los iconos, aunque esté tapado por ventanas. Solo se usa para contar colores.
        static Bitmap Escritorio()
        {
            IntPtr p = FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Progman", null);
            IntPtr h = FindWindowEx(p, IntPtr.Zero, "WorkerW", null);
            Rect4 r;
            if (h == IntPtr.Zero || !GetWindowRect(h, out r) || r.R - r.L < 100 || r.B - r.T < 100) return null;
            using (var b = new Bitmap(r.R - r.L, r.B - r.T))
            {
                using (var g = Graphics.FromImage(b))
                {
                    IntPtr dc = g.GetHdc();
                    try { if (!PrintWindow(h, dc, 2)) return null; } finally { g.ReleaseHdc(dc); }
                }
                return Chico(b);
            }
        }

        static Bitmap Chico(Image i)
        {
            var c = new Bitmap(Lado, Lado);
            using (var g = Graphics.FromImage(c)) { g.InterpolationMode = InterpolationMode.HighQualityBilinear; g.DrawImage(i, 0, 0, Lado, Lado); }
            return c;
        }

        static bool Liso(Bitmap b)
        {
            var v = new HashSet<int>();
            for (int i = 0; i < Lado; i += 7) for (int j = 0; j < Lado; j += 7) v.Add(b.GetPixel(i, j).ToArgb());
            return v.Count < 6;
        }

        public static Paleta DelFondo()
        {
            var b = Escritorio();
            if (b == null || Liso(b))
            {
                if (b != null) b.Dispose();
                string f;
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(Reg.Escritorio)) f = (string)k.GetValue("WallPaper", "");
                if (!File.Exists(f)) throw new InvalidOperationException("No pude leer el fondo del escritorio.");
                using (var i = Image.FromFile(f)) b = Chico(i);
            }
            using (b) return De(b);
        }

        /// Reúne los tonos en doce familias y elige la que más pesa entre cantidad y viveza.
        public static Paleta De(Bitmap b)
        {
            var peso = new double[12]; var x = new double[12]; var y = new double[12]; var sat = new double[12];
            for (int i = 0; i < b.Width; i++)
                for (int j = 0; j < b.Height; j++)
                {
                    var c = b.GetPixel(i, j);
                    double max = Math.Max(c.R, Math.Max(c.G, c.B)) / 255.0, min = Math.Min(c.R, Math.Min(c.G, c.B)) / 255.0;
                    double viveza = max - min;
                    if (viveza < 0.12) continue; // grises
                    double t = c.GetHue(), p = viveza * viveza;
                    int k = (int)(((t + 15) % 360) / 30);
                    peso[k] += p; x[k] += Math.Cos(t * Math.PI / 180) * p; y[k] += Math.Sin(t * Math.PI / 180) * p; sat[k] += viveza * p;
                }
            int m = Array.IndexOf(peso, peso.Max());
            double tono, viva;
            if (peso[m] < b.Width * b.Height * 0.0008) { tono = 215; viva = 0.12; } // un fondo sin color queda en gris azulado
            else { tono = (Math.Atan2(y[m], x[m]) * 180 / Math.PI + 360) % 360; viva = Math.Max(0.45, Math.Min(0.88, sat[m] / peso[m] + 0.1)); }
            double leve = Math.Min(viva, 0.3);
            return new Paleta
            {
                Acento = Hsl(tono, viva, 0.5), Oscuro = Hsl(tono, leve, 0.09), Claro = Hsl(tono, leve, 0.94),
                TextoOscuro = Hsl(tono, Math.Min(1, viva + 0.1), 0.8), TextoClaro = Hsl(tono, leve, 0.16)
            };
        }

        static string Hsl(double h, double s, double l)
        {
            double a = s * Math.Min(l, 1 - l);
            Func<int, string> f = n =>
            {
                double k = (n + h / 30) % 12;
                return ((int)Math.Round(255 * (l - a * Math.Max(-1, Math.Min(k - 3, Math.Min(9 - k, 1)))))).ToString("X2");
            };
            return f(0) + f(8) + f(4);
        }
    }
}
