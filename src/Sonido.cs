using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;

namespace HKTDesk
{
    /// Analiza lo que suena por la salida de audio. Solo calcula niveles en memoria: no graba ni guarda sonido.
    public static class Sonido
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Enumerador { }
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IEnumerador { void _1(); void Predeterminado(int flujo, int rol, out IDispositivo d); }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDispositivo
        {
            void Activar(ref Guid id, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
            void _2();
            void Id([MarshalAs(UnmanagedType.LPWStr)] out string id);
        }
        [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ICliente
        {
            void Iniciar(int modo, int flags, long duracion, long periodo, IntPtr formato, IntPtr sesion);
            void _2(); void _3(); void _4(); void _5();
            void Formato(out IntPtr f);
            void _7();
            void Comenzar(); void Parar(); void _10(); void _11();
            void Servicio(ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        }
        [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ICaptura
        {
            void Tomar(out IntPtr datos, out uint cuadros, out uint flags, out long a, out long b);
            void Soltar(uint cuadros);
            void Siguiente(out uint cuadros);
        }

        public const int Bandas = 24;
        const int N = 2048;
        static readonly float[] niveles = new float[Bandas];
        static readonly float[] cola = new float[N];
        static int pos, usos, vuelta;
        static float pulso;
        static double picoGrave, mediaGrave;

        public static void Usar()
        {
            if (Interlocked.Increment(ref usos) != 1) return;
            int mia = Interlocked.Increment(ref vuelta);
            new Thread(() => Ciclo(mia)) { IsBackground = true, Name = "Sonido" }.Start();
        }
        public static void Dejar() { if (Interlocked.Decrement(ref usos) == 0) Interlocked.Increment(ref vuelta); }

        public static void Leer(float[] destino) { lock (niveles) Array.Copy(niveles, destino, Bandas); }

        /// Fuerza del golpe de bajo en este momento, de 0 a 1.
        public static float Pulso { get { lock (niveles) return pulso; } }

        static void Silencio() { lock (niveles) { Array.Clear(niveles, 0, Bandas); pulso = 0; } }

        static void Ciclo(int mia)
        {
            while (mia == vuelta)
            {
                try { Escuchar(mia); }
                catch (Exception) { } // salida desconectada u ocupada: se reintenta
                Silencio();
                for (int i = 0; i < 10 && mia == vuelta; i++) Thread.Sleep(100);
            }
        }

        static void Escuchar(int mia)
        {
            var en = (IEnumerador)new Enumerador();
            IDispositivo d; string id;
            en.Predeterminado(0, 1, out d);
            d.Id(out id);
            Guid gc = typeof(ICliente).GUID, gt = typeof(ICaptura).GUID;
            object o;
            d.Activar(ref gc, 23, IntPtr.Zero, out o);
            var c = (ICliente)o;
            IntPtr f;
            c.Formato(out f);
            int canales = Marshal.ReadInt16(f, 2), hz = Marshal.ReadInt32(f, 4), bits = Marshal.ReadInt16(f, 14);
            c.Iniciar(0, 0x20000, 2000000, 0, f, IntPtr.Zero); // 0x20000: escuchar la salida, no el micrófono
            Marshal.FreeCoTaskMem(f);
            if (bits != 32) throw new NotSupportedException();
            c.Servicio(ref gt, out o);
            var cap = (ICaptura)o;
            c.Comenzar();
            try
            {
                float[] bloque = new float[0];
                double pico = 0;
                int revisar = 0, quieto = 0;
                while (mia == vuelta)
                {
                    Thread.Sleep(25);
                    uint n; bool hubo = false;
                    for (cap.Siguiente(out n); n > 0; cap.Siguiente(out n))
                    {
                        IntPtr p; uint cuadros, flags; long a, b;
                        cap.Tomar(out p, out cuadros, out flags, out a, out b);
                        int total = (int)cuadros * canales;
                        if (bloque.Length < total) bloque = new float[total];
                        if ((flags & 2) != 0) Array.Clear(bloque, 0, total); else Marshal.Copy(p, bloque, 0, total);
                        cap.Soltar(cuadros);
                        for (int i = 0; i < total; i += canales)
                        {
                            float s = 0;
                            for (int k = 0; k < canales; k++) s += bloque[i + k];
                            cola[pos] = s / canales; pos = (pos + 1) % N;
                        }
                        hubo = true;
                    }
                    quieto = hubo ? 0 : quieto + 1;
                    if (hubo) Analizar(hz, ref pico);
                    else if (quieto == 6) Silencio();
                    if (++revisar % 80 == 0) // cada dos segundos: ¿cambió la salida, por ejemplo a audífonos?
                    {
                        IDispositivo ahora; string otro;
                        en.Predeterminado(0, 1, out ahora);
                        ahora.Id(out otro);
                        if (otro != id) return;
                    }
                }
            }
            finally { c.Parar(); Marshal.ReleaseComObject(cap); Marshal.ReleaseComObject(c); }
        }

        static readonly double[] re = new double[N], im = new double[N];

        static void Analizar(int hz, ref double pico)
        {
            for (int i = 0; i < N; i++) { re[i] = cola[(pos + i) % N] * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / N)); im[i] = 0; }
            Fft();
            var v = new double[Bandas];
            double max = 0;
            for (int b = 0; b < Bandas; b++)
            {
                double f0 = 45 * Math.Pow(240, (double)b / Bandas), f1 = 45 * Math.Pow(240, (b + 1.0) / Bandas);
                int k0 = Math.Max(1, (int)(f0 * N / hz)), k1 = Math.Min(N / 2 - 1, Math.Max(k0, (int)(f1 * N / hz)));
                double s = 0;
                for (int k = k0; k <= k1; k++) s = Math.Max(s, Math.Sqrt(re[k] * re[k] + im[k] * im[k]));
                v[b] = s * (1 + b * 0.12); // los agudos traen menos energía
                max = Math.Max(max, v[b]);
            }
            pico = Math.Max(max, pico * 0.995); // se adapta al volumen de la canción
            // Un golpe es un grave que sobresale de su propio promedio reciente, no un bajo sostenido.
            double g = 0;
            for (int k = Math.Max(1, 40 * N / hz); k <= 150 * N / hz; k++) g = Math.Max(g, Math.Sqrt(re[k] * re[k] + im[k] * im[k]));
            picoGrave = Math.Max(g, picoGrave * 0.996);
            double x = picoGrave < 0.05 ? 0 : g / picoGrave;
            double golpe = Math.Max(0, Math.Min(1, (x - mediaGrave) * 1.9));
            mediaGrave += (x - mediaGrave) * 0.05;
            lock (niveles)
            {
                pulso = (float)golpe;
                for (int b = 0; b < Bandas; b++) niveles[b] = pico < 0.05 ? 0 : (float)Math.Pow(v[b] / pico, 0.6);
            }
        }

        static void Fft()
        {
            for (int i = 1, j = 0; i < N; i++)
            {
                int bit = N >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i < j) { double t = re[i]; re[i] = re[j]; re[j] = t; t = im[i]; im[i] = im[j]; im[j] = t; }
            }
            for (int l = 2; l <= N; l <<= 1)
            {
                double ang = -2 * Math.PI / l, wr = Math.Cos(ang), wi = Math.Sin(ang);
                for (int i = 0; i < N; i += l)
                {
                    double cr = 1, ci = 0;
                    for (int k = 0; k < l / 2; k++)
                    {
                        int a = i + k, b = a + l / 2;
                        double xr = re[b] * cr - im[b] * ci, xi = re[b] * ci + im[b] * cr;
                        re[b] = re[a] - xr; im[b] = im[a] - xi; re[a] += xr; im[a] += xi;
                        double t = cr * wr - ci * wi; ci = cr * wi + ci * wr; cr = t;
                    }
                }
            }
        }
    }

    /// Dibujo que sigue el sonido. Solo consume mientras hay música o le queda movimiento.
    public abstract class Vivo : FrameworkElement
    {
        public static readonly DependencyProperty PincelProperty = DependencyProperty.Register("Pincel", typeof(Brush), typeof(Vivo),
            new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));
        public Brush Pincel { get { return (Brush)GetValue(PincelProperty); } set { SetValue(PincelProperty, value); } }

        TimeSpan ultimo;
        bool sonando, enlazada, usando, dormida = true;

        public bool Sonando { get { return sonando; } set { if (sonando == value) return; sonando = value; Revisar(); } }

        protected Vivo()
        {
            IsHitTestVisible = false;
            Loaded += delegate { enlazada = true; Revisar(); };
            Unloaded += delegate { enlazada = false; Revisar(); Dormir(); };
        }

        void Revisar()
        {
            bool debe = sonando && enlazada && Widget.Animar;
            if (debe != usando) { usando = debe; if (debe) Sonido.Usar(); else Sonido.Dejar(); }
            if (debe && dormida) { dormida = false; CompositionTarget.Rendering += Cuadro; }
        }

        void Dormir() { if (!dormida) { dormida = true; CompositionTarget.Rendering -= Cuadro; } }

        void Cuadro(object s, EventArgs e)
        {
            var ahora = ((RenderingEventArgs)e).RenderingTime;
            double dt = (ahora - ultimo).TotalSeconds;
            if (dt < 0.015) return; // hasta 60 cuadros por segundo, también en monitores más rápidos
            ultimo = ahora;
            bool sigue = Paso(Math.Min(dt, 0.1), usando);
            InvalidateVisual();
            if (!usando && !sigue) Dormir();
        }

        /// Avanza la animación. Devuelve si todavía queda movimiento.
        protected abstract bool Paso(double dt, bool activo);

        /// Suavizado que no depende de los cuadros por segundo.
        protected static double Hacia(double v, double meta, double dt, double subida, double bajada)
        {
            return v + (meta - v) * (1 - Math.Exp(-dt * (meta > v ? subida : bajada)));
        }
    }

    /// El dibujo que acompaña a la canción.
    public abstract class Arte : Vivo
    {
        protected ImageSource imagen;
        public ImageSource Imagen { get { return imagen; } set { imagen = value; InvalidateVisual(); } }
        protected Arte() { Width = Height = 116; }
    }

    /// Un vinilo con la carátula al centro. Gira mientras suena y se detiene de a poco.
    public class Vinilo : Arte
    {
        const double Radio = 50;
        double giro, velocidad, golpe;
        double brazo; // 0 levantado, 1 sobre el disco

        protected override bool Paso(double dt, bool activo)
        {
            velocidad = Hacia(velocidad, activo ? 1 : 0, dt, 2.2, 1.6);
            brazo = Hacia(brazo, activo ? 1 : 0, dt, 5, 5);
            golpe = Hacia(golpe, activo ? Sonido.Pulso : 0, dt, 45, 9);
            giro = (giro + 120 * velocidad * dt) % 360;
            return velocidad > 0.01 || brazo > 0.01 || golpe > 0.005;
        }

        static readonly Brush Negro = Quieto(new SolidColorBrush(Color.FromRgb(0x12, 0x12, 0x14)));
        static readonly Pen Surco = new Pen(Quieto(new SolidColorBrush(Color.FromArgb(0x20, 255, 255, 255))), 0.7);
        static readonly Brush Luz = CrearLuz();
        static Brush Quieto(Brush b) { b.Freeze(); return b; }

        static Brush CrearLuz()
        {
            var b = new LinearGradientBrush { StartPoint = new Point(0.1, 0), EndPoint = new Point(0.9, 1) };
            foreach (var p in new[] { new { O = 0.0, A = 0x46 }, new { O = 0.32, A = 0 }, new { O = 0.68, A = 0 }, new { O = 1.0, A = 0x32 } })
                b.GradientStops.Add(new GradientStop(Color.FromArgb((byte)p.A, 255, 255, 255), p.O));
            return Quieto(b);
        }

        protected override void OnRender(DrawingContext dc)
        {
            var c = new Point(ActualWidth / 2 - 3, ActualHeight / 2 + 1);
            dc.PushOpacity(0.12 + 0.4 * golpe); dc.DrawEllipse(Pincel, null, c, Radio + 2 + 5 * golpe, Radio + 2 + 5 * golpe); dc.Pop();
            dc.DrawEllipse(Negro, null, c, Radio, Radio);
            for (double r = 27; r < Radio - 1; r += 3.2) dc.DrawEllipse(null, Surco, c, r, r);
            dc.DrawEllipse(Luz, null, c, Radio, Radio); // el reflejo no gira, como en uno de verdad
            dc.PushTransform(new RotateTransform(giro, c.X, c.Y));
            if (imagen != null) dc.DrawEllipse(new ImageBrush(imagen) { Stretch = Stretch.UniformToFill }, null, c, 23, 23);
            else
            {
                dc.DrawEllipse(Pincel, null, c, 23, 23);
                dc.DrawLine(new Pen(Negro, 1.5), new Point(c.X + 8, c.Y), new Point(c.X + 17, c.Y)); // para que se note el giro
            }
            dc.Pop();
            dc.DrawEllipse(Negro, null, c, 2.6, 2.6);
            var eje = new Point(ActualWidth - 9, 10);
            dc.PushTransform(new RotateTransform(-24 + 26 * brazo, eje.X, eje.Y));
            var linea = new Pen(Pincel, 2.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            dc.DrawLine(linea, eje, new Point(eje.X - 4, 48));
            dc.DrawLine(new Pen(Pincel, 4.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, new Point(eje.X - 4, 48), new Point(eje.X - 9, 57));
            dc.DrawEllipse(Pincel, null, eje, 5, 5);
            dc.Pop();
        }
    }

    /// La carátula hecha pelota: se infla con cada golpe de bajo y suelta un anillo.
    public class Pelota : Arte
    {
        const double Radio = 38;
        readonly double[] anillos = { 1, 1, 1 }; // avance de cada anillo; 1 es terminado
        double tamaño, antes, descanso;

        protected override bool Paso(double dt, bool activo)
        {
            double golpe = activo ? Sonido.Pulso : 0;
            descanso -= dt;
            if (golpe > 0.3 && antes <= 0.3 && descanso <= 0)
            {
                descanso = 0.2;
                for (int i = 0; i < anillos.Length; i++) if (anillos[i] >= 1) { anillos[i] = 0; break; }
            }
            antes = golpe;
            tamaño = Hacia(tamaño, golpe, dt, 45, 9); // sube de golpe y baja con calma
            bool queda = tamaño > 0.005;
            for (int i = 0; i < anillos.Length; i++) if (anillos[i] < 1) { anillos[i] = Math.Min(1, anillos[i] + dt / 0.55); queda = true; }
            return queda;
        }

        protected override void OnRender(DrawingContext dc)
        {
            var c = new Point(ActualWidth / 2, ActualHeight / 2);
            double r = Radio * (1 + 0.24 * tamaño);
            foreach (double a in anillos)
            {
                if (a >= 1) continue;
                double sale = 1 - Math.Pow(1 - a, 2);
                dc.PushOpacity(0.7 * (1 - a));
                dc.DrawEllipse(null, new Pen(Pincel, 2.5 * (1 - a) + 0.5), c, Radio + 19 * sale, Radio + 19 * sale);
                dc.Pop();
            }
            dc.PushOpacity(0.16 + 0.3 * tamaño); dc.DrawEllipse(Pincel, null, c, r + 3 + 4 * tamaño, r + 3 + 4 * tamaño); dc.Pop();
            if (imagen != null)
                dc.DrawEllipse(new ImageBrush(imagen) { Stretch = Stretch.UniformToFill }, null, c, r, r);
            else
            {
                dc.PushOpacity(0.9); dc.DrawEllipse(Pincel, null, c, r, r); dc.Pop();
            }
            // Brillo arriba a la izquierda, para que se vea como esfera.
            dc.DrawEllipse(Esfera, null, c, r, r);
        }

        static readonly Brush Esfera = CrearEsfera();
        static Brush CrearEsfera()
        {
            var b = new RadialGradientBrush { GradientOrigin = new Point(0.32, 0.24), Center = new Point(0.45, 0.42), RadiusX = 0.62, RadiusY = 0.62 };
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0x70, 255, 255, 255), 0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 255, 255, 255), 0.45));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0, 0, 0), 0.65));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0x78, 0, 0, 0), 1));
            b.Freeze();
            return b;
        }
    }

    /// Onda simétrica: graves al centro, agudos hacia los lados.
    public class Onda : Vivo
    {
        readonly float[] meta = new float[Sonido.Bandas];
        readonly double[] v = new double[Sonido.Bandas];
        double t;

        /// Una onda quieta para la vista previa.
        public void Ejemplo() { for (int i = 0; i < v.Length; i++) v[i] = Math.Exp(-i * 0.09) * (0.55 + 0.4 * Math.Abs(Math.Sin(i * 1.9))); }

        protected override bool Paso(double dt, bool activo)
        {
            t += dt;
            if (activo) Sonido.Leer(meta); else Array.Clear(meta, 0, meta.Length);
            double suma = 0;
            for (int i = 0; i < v.Length; i++) { v[i] = Hacia(v[i], meta[i], dt, 21, 5.3); suma += v[i]; }
            return suma > 0.02;
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (ActualWidth < 4 || ActualHeight < 4) return;
            dc.PushOpacity(0.3); dc.DrawGeometry(Pincel, null, Figura(1, 0)); dc.Pop();
            dc.DrawGeometry(Pincel, null, Figura(0.55, 1.7));
        }

        Geometry Figura(double escala, double fase)
        {
            int n = v.Length, total = 2 * n - 1;
            var arriba = new Point[total];
            double w = ActualWidth, medio = ActualHeight / 2;
            for (int i = 0; i < total; i++)
            {
                int b = Math.Abs(i - (n - 1));
                double x = (double)i / (total - 1);
                double y = v[b] * (0.78 + 0.22 * Math.Sin(i * 0.8 - t * 4 + fase)) * Math.Sin(Math.PI * x);
                arriba[i] = new Point(x * w, 0.75 + y * escala * (medio - 1));
            }
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(new Point(0, medio - arriba[0].Y), true, true);
                Trazar(c, arriba, medio, -1, false);
                c.LineTo(new Point(w, medio + arriba[total - 1].Y), false, true);
                Trazar(c, arriba, medio, 1, true);
            }
            g.Freeze();
            return g;
        }

        static void Trazar(StreamGeometryContext c, Point[] p, double medio, int signo, bool alReves)
        {
            int n = p.Length;
            Func<int, Point> q = i => { i = Math.Max(0, Math.Min(n - 1, i)); var o = p[alReves ? n - 1 - i : i]; return new Point(o.X, medio + signo * o.Y); };
            for (int i = 0; i < n - 1; i++)
            {
                Point a = q(i - 1), b = q(i), d = q(i + 1), e = q(i + 2);
                c.BezierTo(b + (d - a) / 6, d - (e - b) / 6, d, false, true);
            }
        }
    }
}
