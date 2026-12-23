using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace HKTDesk
{
    /// Desenfoque real de lo que hay detrás de una ventana propia, hecho por DWM.
    public static class Vidrio
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Politica { public int Estado, Flags; public uint Color; public int Animacion; }
        [StructLayout(LayoutKind.Sequential)]
        struct Atributo { public int Id; public IntPtr Datos; public int Tam; }
        [DllImport("user32")] static extern int SetWindowCompositionAttribute(IntPtr h, ref Atributo a);
        [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int n);

        public const int Radio = 8; // el de Windows 11, fijo

        public static void Aplicar(IntPtr h, bool si, bool redondo)
        {
            var p = new Politica { Estado = si ? 3 : 0 };
            int n = Marshal.SizeOf(typeof(Politica));
            IntPtr m = Marshal.AllocHGlobal(n);
            try
            {
                Marshal.StructureToPtr(p, m, false);
                var a = new Atributo { Id = 19, Datos = m, Tam = n };
                SetWindowCompositionAttribute(h, ref a);
            }
            finally { Marshal.FreeHGlobal(m); }
            // Las esquinas nativas son las unicas que recortan tambien el desenfoque.
            int esquina = !si ? 0 : redondo ? 2 : 1;
            DwmSetWindowAttribute(h, 33, ref esquina, 4);
        }

        public static Brush Brillo()
        {
            var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0.35, 1) };
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0x4A, 255, 255, 255), 0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0x12, 255, 255, 255), 0.4));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0x0A, 255, 255, 255), 0.75));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0x2A, 255, 255, 255), 1));
            return b;
        }

        public static Brush Borde()
        {
            var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0xD0, 255, 255, 255), 0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0x38, 255, 255, 255), 0.4));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0x28, 255, 255, 255), 0.65));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0x90, 255, 255, 255), 1));
            return b;
        }
    }

    /// Ventana desenfocada que sigue a una barra de tareas, justo detrás de ella.
    class VidrioBarra : Window
    {
        [StructLayout(LayoutKind.Sequential)] struct Rect4 { public int L, T, R, B; }
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string t);
        [DllImport("user32")] static extern bool GetWindowRect(IntPtr h, out Rect4 r);
        [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32")] static extern IntPtr GetWindow(IntPtr h, uint c);
        [DllImport("user32")] static extern uint GetDpiForWindow(IntPtr h);
        [DllImport("user32")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32")] static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32")] static extern bool SetWindowPos(IntPtr h, IntPtr tras, int x, int y, int w, int hh, uint f);

        static readonly Dictionary<IntPtr, VidrioBarra> abiertas = new Dictionary<IntPtr, VidrioBarra>();
        static DispatcherTimer reloj;

        IntPtr h;
        string puesto = "";

        VidrioBarra()
        {
            Title = "HKT Desk · Vidrio";
            WindowStyle = WindowStyle.None; AllowsTransparency = true; ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false; ShowActivated = false; Focusable = false; IsHitTestVisible = false;
            Left = Top = -9000; Width = Height = 10;
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            h = new WindowInteropHelper(this).Handle;
            SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x80 | 0x20 | 0x08000000); // sin Alt+Tab, sin clics y sin foco
        }

        void Seguir(IntPtr barra)
        {
            Rect4 r;
            if (!GetWindowRect(barra, out r)) return;
            double e = GetDpiForWindow(barra) / 96.0;
            var a = Datos.A;
            int mx = (int)(a.BarraMargen * e), my = a.BarraMargen > 0 ? (int)(2 * e) : 0;
            int w = r.R - r.L - 2 * mx, alto = r.B - r.T - 2 * my;
            bool ver = IsWindowVisible(barra) && w > 0 && alto > 0;
            string estado = r.L + "," + r.T + "," + w + "," + alto + "," + a.BarraRadio + "," + ver;
            bool detras = GetWindow(barra, 2) == h;
            if (estado == puesto && detras) return;
            SetWindowPos(h, barra, r.L + mx, r.T + my, Math.Max(1, w), Math.Max(1, alto), 0x10u | (ver ? 0x40u : 0x80u));
            if (estado != puesto) Vidrio.Aplicar(h, true, a.BarraRadio > 0);
            puesto = estado;
        }

        public static void Cerrar()
        {
            if (reloj != null) { reloj.Stop(); reloj = null; }
            foreach (var v in abiertas.Values) v.Close();
            abiertas.Clear();
        }

        public static void Actualizar()
        {
            if (!Datos.A.Vidrio) { Cerrar(); return; }
            if (reloj == null)
            {
                reloj = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
                reloj.Tick += delegate { Actualizar(); };
                reloj.Start();
            }
            var barras = new List<IntPtr>();
            foreach (var c in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
                for (IntPtr b = IntPtr.Zero; (b = FindWindowEx(IntPtr.Zero, b, c, null)) != IntPtr.Zero;) barras.Add(b);
            foreach (var viejo in abiertas.Keys.Except(barras).ToList()) { abiertas[viejo].Close(); abiertas.Remove(viejo); }
            bool claro = Reg.Entero(Reg.Tema, "SystemUsesLightTheme", 1) == 1;
            foreach (var b in barras)
            {
                VidrioBarra v;
                if (!abiertas.TryGetValue(b, out v)) { v = new VidrioBarra(); v.Show(); abiertas[b] = v; }
                var tinte = claro ? Color.FromArgb(0x55, 255, 255, 255) : Color.FromArgb(0x40, 0x10, 0x12, 0x18);
                var actual = v.Background as SolidColorBrush;
                if (actual == null || actual.Color != tinte) v.Background = new SolidColorBrush(tinte);
                v.Seguir(b);
            }
        }
    }
}
