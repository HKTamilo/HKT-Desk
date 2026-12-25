using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace HKTDesk
{
    /// Dibuja carpetas de otro color y las pone en las que elijas.
    public static class Carpetas
    {
        static readonly int[] Tamaños = { 256, 96, 64, 48, 32, 24, 20, 16 };

        [DllImport("shell32", CharSet = CharSet.Unicode)]
        static extern int SHDefExtractIcon(string f, int i, uint b, out IntPtr grande, IntPtr chico, uint tam);
        [DllImport("user32")] static extern bool DestroyIcon(IntPtr h);

        // ---------- dibujo ----------
        /// estilo: "windows" tiñe la carpeta original; "mac" dibuja una propia.
        public static Bitmap Dibujar(string rgb, string estilo, int t)
        {
            var c = ColorTranslator.FromHtml("#" + rgb);
            return estilo == "mac" ? Mac(c, t) : Teñir(c, t);
        }

        static Bitmap Teñir(Color c, int t)
        {
            string dll = Path.Combine(Environment.SystemDirectory, "imageres.dll");
            IntPtr h;
            int hr = SHDefExtractIcon(dll, 3, 0, out h, IntPtr.Zero, (uint)t);
            if (hr != 0 || h == IntPtr.Zero) return Mac(c, t);
            Bitmap b;
            try { using (var i = Icon.FromHandle(h)) b = i.ToBitmap(); } finally { DestroyIcon(h); }
            var d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            var px = new byte[d.Stride * b.Height];
            Marshal.Copy(d.Scan0, px, 0, px.Length);
            // El amarillo de Windows tiene una luz cercana a 0,8: lo más claro va hacia blanco y lo más oscuro hacia negro.
            for (int k = 0; k < px.Length; k += 4)
            {
                if (px[k + 3] == 0) continue;
                double l = (px[k + 2] * .299 + px[k + 1] * .587 + px[k] * .114) / 255 - .8;
                px[k + 2] = Luz(c.R, l); px[k + 1] = Luz(c.G, l); px[k] = Luz(c.B, l);
            }
            Marshal.Copy(px, 0, d.Scan0, px.Length);
            b.UnlockBits(d);
            return b;
        }

        static byte Luz(byte v, double l)
        {
            double r = l > 0 ? v + (255 - v) * Math.Min(1, l * 2.2) : v * Math.Max(0, 1 + l * 1.15);
            return (byte)Math.Max(0, Math.Min(255, r));
        }

        static Color Mezcla(Color a, Color b, double k)
        {
            return Color.FromArgb((int)(a.R + (b.R - a.R) * k), (int)(a.G + (b.G - a.G) * k), (int)(a.B + (b.B - a.B) * k));
        }

        static GraphicsPath Redondo(RectangleF r, float q)
        {
            var p = new GraphicsPath();
            float d = q * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        static Bitmap Mac(Color c, int t)
        {
            var b = new Bitmap(t, t, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                float e = t / 256f, q = 18 * e;
                Color atras = Mezcla(c, Color.Black, .16), arriba = Mezcla(c, Color.White, .30);
                using (var s = new SolidBrush(atras))
                {
                    using (var p = Redondo(new RectangleF(14 * e, 38 * e, 104 * e, 70 * e), q)) g.FillPath(s, p);
                    using (var p = Redondo(new RectangleF(14 * e, 58 * e, 228 * e, 120 * e), q)) g.FillPath(s, p);
                }
                var frente = new RectangleF(14 * e, 80 * e, 228 * e, 142 * e);
                using (var p = Redondo(frente, q))
                using (var s = new LinearGradientBrush(new RectangleF(frente.X, frente.Y - 1, frente.Width, frente.Height + 2), arriba, c, 90f)) g.FillPath(s, p);
                if (t >= 48)
                    using (var l = new Pen(Color.FromArgb(120, 255, 255, 255), Math.Max(1, 2.5f * e)))
                        g.DrawLine(l, 34 * e, 82 * e, 222 * e, 82 * e);
            }
            return b;
        }

        static void Guardar(string archivo, string rgb, string estilo)
        {
            var datos = new List<byte[]>();
            foreach (int t in Tamaños)
                using (var b = Dibujar(rgb, estilo, t))
                using (var m = new MemoryStream()) { b.Save(m, ImageFormat.Png); datos.Add(m.ToArray()); }
            using (var w = new BinaryWriter(File.Create(archivo)))
            {
                w.Write((short)0); w.Write((short)1); w.Write((short)Tamaños.Length);
                int pos = 6 + 16 * Tamaños.Length;
                for (int k = 0; k < Tamaños.Length; k++)
                {
                    byte n = (byte)(Tamaños[k] == 256 ? 0 : Tamaños[k]);
                    w.Write(n); w.Write(n); w.Write((short)0); w.Write((short)1); w.Write((short)32);
                    w.Write(datos[k].Length); w.Write(pos);
                    pos += datos[k].Length;
                }
                foreach (var d in datos) w.Write(d);
            }
        }

        /// Pinta una sola carpeta. El icono anterior queda anotado para poder volver.
        public static void Pintar(string ruta, string rgb, string estilo)
        {
            if (string.Equals(Path.GetPathRoot(ruta), ruta, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Elige una carpeta, no un disco completo.");
            string dir = Path.Combine(Datos.Carpeta, "iconos");
            Directory.CreateDirectory(dir);
            string f = Path.Combine(dir, "carpeta-" + estilo + "-" + rgb + ".ico");
            if (!File.Exists(f)) Guardar(f, rgb, estilo);
            Iconos.PonerEnCarpeta(ruta, f + ",0");
            Avisar(ruta);
        }

        public static List<string> Cambiadas()
        {
            lock (Datos.Originales) return Datos.Originales.Where(o => o.Tipo == "carpeta" && Directory.Exists(o.Ruta)).Select(o => o.Ruta).ToList();
        }

        public static void Volver(string ruta)
        {
            Original o;
            lock (Datos.Originales) o = Datos.Originales.FirstOrDefault(x => x.Tipo == "carpeta" && x.Ruta == ruta);
            if (o == null) return;
            Iconos.EscribirCarpeta(ruta, o.Valor);
            lock (Datos.Originales) Datos.Originales.Remove(o);
            Datos.GuardarOriginales();
            Avisar(ruta);
        }

        /// Las ventanas abiertas no notan solas el icono nuevo.
        static void Avisar(string ruta)
        {
            Sistema.RefrescarIcono(ruta);
            Explorador.Refrescar();
        }
    }
}
