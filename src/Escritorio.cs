using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace HKTDesk
{
    /// Eleva los iconos del escritorio al pasar el mouse. Dibuja encima una copia que crece desde la base
    /// y tapa al original. No modifica el escritorio ni carga nada en Explorer.
    public static class Escritorio
    {
        [StructLayout(LayoutKind.Sequential)] struct Punto { public int X, Y; }
        [DllImport("user32")] static extern bool GetCursorPos(out Punto p);
        [DllImport("user32")] static extern IntPtr WindowFromPoint(Punto p);
        [DllImport("user32")] static extern bool ClientToScreen(IntPtr h, ref Punto p);
        [DllImport("user32")] static extern short GetAsyncKeyState(int t);

        static Dispatcher hilo;

        public static void Activar(bool si)
        {
            if (si == (hilo != null)) return;
            if (!si) { hilo.BeginInvokeShutdown(DispatcherPriority.Normal); hilo = null; return; }
            var listo = new ManualResetEvent(false);
            // Hilo propio: si Explorer tarda en responder, la app no se congela.
            var t = new Thread(() =>
            {
                hilo = Dispatcher.CurrentDispatcher;
                listo.Set();
                var v = new Vigia();
                Dispatcher.Run();
                v.Cerrar();
            }) { IsBackground = true, Name = "Escritorio" };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            listo.WaitOne();
        }

        class Vigia
        {
            readonly DispatcherTimer reloj = new DispatcherTimer(DispatcherPriority.Input);
            readonly List<Elevado> copias = new List<Elevado>();
            Iconos.Lectura lectura;
            DateTime leida;
            Elevado actual;
            string sobre;
            bool apretado;
            Punto antes;
            readonly double k = System.Windows.Forms.Screen.PrimaryScreen.Bounds.Width / SystemParameters.PrimaryScreenWidth;

            public Vigia()
            {
                reloj.Interval = TimeSpan.FromMilliseconds(60);
                reloj.Tick += delegate
                {
                    try { Mirar(); }
                    catch (Exception) { lectura = null; Bajar(200); reloj.Interval = TimeSpan.FromSeconds(2); } // Explorer reiniciándose
                };
                reloj.Start();
            }

            void Mirar()
            {
                Punto p;
                GetCursorPos(out p);
                IntPtr lista = Iconos.Lista();
                if (!Widget.Animar || lista == IntPtr.Zero || WindowFromPoint(p) != lista)
                {
                    Bajar(260); lectura = null;
                    reloj.Interval = TimeSpan.FromMilliseconds(60);
                    return;
                }
                reloj.Interval = TimeSpan.FromMilliseconds(15);
                if (GetAsyncKeyState(1) < 0 || GetAsyncKeyState(2) < 0) { apretado = true; Bajar(90); return; } // clic o arrastre
                if (lectura != null && !apretado && p.X == antes.X && p.Y == antes.Y) return; // mouse quieto: nada que hacer
                antes = p;
                if (lectura == null || apretado || (DateTime.Now - leida).TotalSeconds > 1.5)
                {
                    lectura = Iconos.Leer(); leida = DateTime.Now; apretado = false;
                }
                var o = new Punto();
                ClientToScreen(lista, ref o);
                int t = lectura.Tamaño, x = p.X - o.X, y = p.Y - o.Y;
                var i = lectura.Puntos.FindIndex(c => x >= c.X - 12 && x < c.X + t + 12 && y >= c.Y - 8 && y < c.Y + t + 30);
                string clave = i < 0 ? null : i + "," + lectura.Puntos[i].X + "," + lectura.Puntos[i].Y;
                if (clave == sobre) return;
                Bajar(260);
                if (i < 0) return;
                sobre = clave;
                var img = Iconos.Dibujo(i, t, 2);
                if (img == null) return;
                actual = copias.FirstOrDefault(c => !c.IsVisible);
                if (actual == null) copias.Add(actual = new Elevado());
                actual.Subir(img, (lectura.Puntos[i].X + o.X) / k, (lectura.Puntos[i].Y + o.Y) / k, t / k);
            }

            void Bajar(int ms)
            {
                sobre = null;
                if (actual != null) actual.Bajar(ms);
                actual = null;
            }

            public void Cerrar() { reloj.Stop(); foreach (var c in copias) c.Close(); }
        }

        class Elevado : Window
        {
            const double Aire = 26, Crece = 1.22;
            readonly Image dibujo = new Image { Stretch = Stretch.Fill, RenderTransformOrigin = new Point(0.5, 1) };
            readonly ScaleTransform escala = new ScaleTransform(1, 1);
            readonly DropShadowEffect sombra = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 6, Direction = 270, Opacity = 0 };

            [DllImport("user32")] static extern int GetWindowLong(IntPtr h, int i);
            [DllImport("user32")] static extern int SetWindowLong(IntPtr h, int i, int v);

            public Elevado()
            {
                Title = "HKT Desk · Icono";
                WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
                ShowInTaskbar = false; ShowActivated = false; ResizeMode = ResizeMode.NoResize; IsHitTestVisible = false;
                RenderOptions.SetBitmapScalingMode(dibujo, BitmapScalingMode.HighQuality);
                dibujo.RenderTransform = escala; dibujo.Effect = sombra;
                Content = new Grid { Children = { dibujo } };
            }

            protected override void OnSourceInitialized(EventArgs e)
            {
                base.OnSourceInitialized(e);
                IntPtr h = new WindowInteropHelper(this).Handle;
                // Los clics pasan de largo hasta el icono de verdad.
                SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x20 | 0x80 | 0x08000000);
                HwndSource.FromHwnd(h).AddHook(Widget.AlFondo);
            }

            public void Subir(BitmapSource img, double x, double y, double t)
            {
                dibujo.Source = img; dibujo.Width = dibujo.Height = t;
                Width = Height = t + 2 * Aire; Left = x - Aire; Top = y - Aire;
                // En la primera fila no hay lugar arriba: crece también hacia abajo para no cortarse.
                double sube = (Crece - 1) * t * 1.15, lugar = y - Techo(x, y, t);
                dibujo.RenderTransformOrigin = new Point(0.5, Math.Max(0.5, Math.Min(1, lugar / sube)));
                Show();
                Animar(Crece, 0.55, 280, new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.7 }, false);
            }

            static double Techo(double x, double y, double t)
            {
                double k = System.Windows.Forms.Screen.PrimaryScreen.Bounds.Width / SystemParameters.PrimaryScreenWidth;
                return System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)((x + t / 2) * k), (int)((y + t / 2) * k))).Bounds.Top / k;
            }

            public void Bajar(int ms) { Animar(1, 0, ms, new CubicEase { EasingMode = EasingMode.EaseOut }, true); }

            int vuelta;
            void Animar(double e, double s, int ms, IEasingFunction f, bool esconder)
            {
                int mia = ++vuelta;
                var d = TimeSpan.FromMilliseconds(ms);
                var a = new DoubleAnimation(e, d) { EasingFunction = f };
                if (esconder) a.Completed += delegate { if (mia == vuelta) Hide(); };
                escala.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(e, d) { EasingFunction = f });
                escala.BeginAnimation(ScaleTransform.ScaleYProperty, a);
                sombra.BeginAnimation(DropShadowEffect.OpacityProperty, new DoubleAnimation(s, d));
            }
        }
    }
}
