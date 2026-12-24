using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Threading;
using WF = System.Windows.Forms;

namespace HKTDesk
{
    /// Efecto genio: al minimizar, la ventana se estira y entra en su icono de la barra.
    /// La dibuja el compositor de Windows con miniaturas en franjas. No carga nada en otros programas.
    public static class Genio
    {
        [StructLayout(LayoutKind.Sequential)] public struct Rect4 { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] struct Miniatura { public int Flags; public Rect4 Destino, Origen; public byte Opacidad; public int Visible, SoloCliente; }
        [StructLayout(LayoutKind.Sequential)] struct Medida { public int W, H; }
        delegate void Aviso(IntPtr g, uint ev, IntPtr h, int o, int c, uint t, uint hora);
        [DllImport("user32")] static extern IntPtr SetWinEventHook(uint a, uint b, IntPtr m, Aviso f, uint p, uint t, uint modo);
        [DllImport("user32")] static extern bool UnhookWinEvent(IntPtr g);
        [DllImport("user32")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32")] static extern IntPtr GetAncestor(IntPtr h, uint q);
        [DllImport("user32")] static extern bool GetWindowRect(IntPtr h, out Rect4 r);
        [DllImport("user32")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint p);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string t);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowEx(uint ex, string clase, string t, uint est, int x, int y, int w, int h, IntPtr p, IntPtr m, IntPtr i, IntPtr l);
        [DllImport("user32")] static extern bool DestroyWindow(IntPtr h);
        [DllImport("user32")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint color, byte alfa, uint f);
        [DllImport("user32")] static extern bool SetWindowPos(IntPtr h, IntPtr tras, int x, int y, int w, int a, uint f);
        [DllImport("dwmapi")] static extern int DwmRegisterThumbnail(IntPtr destino, IntPtr origen, out IntPtr m);
        [DllImport("dwmapi")] static extern int DwmUnregisterThumbnail(IntPtr m);
        [DllImport("dwmapi")] static extern int DwmUpdateThumbnailProperties(IntPtr m, ref Miniatura p);
        [DllImport("dwmapi")] static extern int DwmQueryThumbnailSourceSize(IntPtr m, out Medida s);
        [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out Rect4 r, int n);
        [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int n);
        [DllImport("dwmapi")] static extern int DwmFlush();
        [DllImport("kernel32")] static extern IntPtr OpenProcess(uint a, bool h, uint p);
        [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr p, int f, StringBuilder s, ref int n);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern int GetApplicationUserModelId(IntPtr p, ref int n, StringBuilder s);

        const int Franjas = 110, Duracion = 430;
        static Dispatcher hilo;

        // Todo lo de abajo se usa solo en el hilo del efecto.
        static IntPtr tela, ventana;
        static readonly IntPtr[] minis = new IntPtr[Franjas];
        static Rect4 marco, entera;        // la parte visible de la ventana y la ventana con sus bordes invisibles
        static volatile object destino;    // Rect4 del icono en la barra, buscado aparte
        static bool calmada;
        static Aviso alAviso;
        public static int Vuelos;
        public static double UltimoRetraso, UltimosCuadros;

        public static void Activar(bool si)
        {
            if (si == (hilo != null)) return;
            if (!si) { hilo.BeginInvokeShutdown(DispatcherPriority.Send); hilo = null; return; }
            var listo = new ManualResetEvent(false);
            var t = new Thread(() =>
            {
                hilo = Dispatcher.CurrentDispatcher;
                // Sin superficie propia: solo se ven las miniaturas, y los clics pasan de largo.
                tela = CreateWindowEx(0x00200000 | 0x80 | 0x8 | 0x20 | 0x80000 | 0x08000000, "Static", "HKT Desk · Genio", 0x80000000, 0, 0, 10, 10, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                SetLayeredWindowAttributes(tela, 0, 255, 2); // una ventana en capas no se ve hasta fijar esto
                alAviso = AlAviso;
                IntPtr a = SetWinEventHook(3, 3, IntPtr.Zero, alAviso, 0, 0, 0), b = SetWinEventHook(0x16, 0x17, IntPtr.Zero, alAviso, 0, 0, 0);
                var reloj = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
                reloj.Tick += delegate { try { Seguir(); } catch (Exception) { Soltar(); } };
                reloj.Start();
                listo.Set();
                Dispatcher.Run();
                reloj.Stop();
                UnhookWinEvent(a); UnhookWinEvent(b);
                Soltar();
                DestroyWindow(tela);
            }) { IsBackground = true, Name = "Genio", Priority = ThreadPriority.AboveNormal };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            listo.WaitOne();
        }

        static void AlAviso(IntPtr g, uint ev, IntPtr h, int o, int c, uint t, uint hora)
        {
            if (o != 0) return;
            try
            {
                if (ev == 0x16 && h == ventana) Volar((Environment.TickCount - (int)hora));
                else if (ev != 0x16) Seguir();
            }
            catch (Exception) { Soltar(); }
        }

        static bool Sirve(IntPtr h)
        {
            if (h == IntPtr.Zero || !IsWindowVisible(h) || IsIconic(h) || GetAncestor(h, 2) != h) return false;
            if ((GetWindowLong(h, -16) & 0x20000) == 0 || (GetWindowLong(h, -20) & 0x80) != 0) return false; // sin botón de minimizar
            Rect4 r;
            GetWindowRect(h, out r);
            var m = WF.Screen.FromHandle(h).Bounds;
            // Un juego o video en pantalla completa se deja tranquilo.
            return !(r.L == m.Left && r.T == m.Top && r.R == m.Right && r.B == m.Bottom);
        }

        /// Deja preparada la ventana que está al frente, y nada más que esa.
        static void Seguir()
        {
            // Al minimizar, el cambio de ventana activa puede avisar antes que el propio minimizado.
            if (ventana != IntPtr.Zero && IsIconic(ventana)) { Volar(0); return; }
            IntPtr h = GetForegroundWindow();
            if (!Widget.Animar || !Sirve(h)) { if (h != ventana || !IsIconic(h)) Soltar(); return; }
            if (h != ventana)
            {
                Soltar();
                // Si Windows no deja quitarle su animación (programas de administrador), se queda con la de siempre.
                int no = 1;
                if (DwmSetWindowAttribute(h, 3, ref no, 4) != 0) return;
                ventana = h; calmada = true; destino = null;
                for (int i = 0; i < Franjas; i++) if (DwmRegisterThumbnail(tela, h, out minis[i]) != 0) { Soltar(); return; }
            }
            Rect4 e, w;
            if (DwmGetWindowAttribute(h, 9, out e, 16) != 0 || !GetWindowRect(h, out w)) return;
            bool movida = !e.Equals(marco) || destino == null;
            marco = e; entera = w;
            if (movida || Environment.TickCount % 10 == 0) { var hh = h; var ee = e; ThreadPool.QueueUserWorkItem(delegate { try { var d = Icono(hh, ee); if (ventana == hh) destino = d; } catch (Exception) { } }); }
        }

        static void Soltar()
        {
            for (int i = 0; i < Franjas; i++) if (minis[i] != IntPtr.Zero) { DwmUnregisterThumbnail(minis[i]); minis[i] = IntPtr.Zero; }
            int si = 0;
            if (calmada) DwmSetWindowAttribute(ventana, 3, ref si, 4); // devuelve la animación de Windows
            calmada = false; ventana = IntPtr.Zero;
        }

        static double Suave(double x) { x = Math.Max(0, Math.Min(1, x)); return x * x * (3 - 2 * x); }

        static void Volar(int retraso)
        {
            Medida s;
            if (minis[0] == IntPtr.Zero || DwmQueryThumbnailSourceSize(minis[0], out s) != 0 || s.W < 2 || s.H < 2) { Soltar(); return; }
            var p = WF.Screen.FromRectangle(System.Drawing.Rectangle.FromLTRB(marco.L, marco.T, marco.R, marco.B)).Bounds;
            Rect4 d = destino is Rect4 ? (Rect4)destino : new Rect4 { L = p.Left + p.Width / 2 - 22, R = p.Left + p.Width / 2 + 22, T = p.Bottom - 48, B = p.Bottom };
            // La miniatura puede incluir los bordes invisibles de la ventana.
            bool conBorde = Math.Abs(s.W - (entera.R - entera.L)) <= 2 && Math.Abs(s.W - (marco.R - marco.L)) > 2;
            int ox = conBorde ? marco.L - entera.L : 0, oy = conBorde ? marco.T - entera.T : 0;
            int ow = conBorde ? marco.R - marco.L : s.W, oh = conBorde ? marco.B - marco.T : s.H;
            double alto = marco.B - marco.T, fin = d.T + 8, camino = Math.Max(1, fin - marco.T);
            double il = d.L + 8, ir = d.R - 8;
            var reloj = Stopwatch.StartNew();
            int cuadros = 0;
            for (bool primero = true; ; primero = false)
            {
                double t = Math.Min(1, reloj.Elapsed.TotalMilliseconds / Duracion);
                double dobla = Suave(t / 0.48), x = Math.Max(0, (t - 0.12) / 0.88), baja = x * x * camino;
                for (int i = 0; i < Franjas; i++)
                {
                    double y1 = marco.T + alto * i / Franjas + baja, y2 = marco.T + alto * (i + 1) / Franjas + baja;
                    var m = new Miniatura { Flags = 1 | 2 | 4 | 8, Opacidad = 255 };
                    m.Visible = t < 1 && y1 < fin ? 1 : 0;
                    if (m.Visible == 1)
                    {
                        // El ancho depende de la altura en que va: por eso se angosta como en un embudo.
                        double c = Suave((y1 - marco.T) / camino) * dobla;
                        m.Destino = new Rect4 { L = (int)Math.Round(marco.L + (il - marco.L) * c) - p.Left, R = (int)Math.Round(marco.R + (ir - marco.R) * c) - p.Left, T = (int)Math.Round(y1) - p.Top, B = (int)Math.Round(Math.Min(fin, y2)) - p.Top };
                        m.Origen = new Rect4 { L = ox, R = ox + ow, T = oy + oh * i / Franjas, B = oy + oh * (i + 1) / Franjas };
                        if (m.Destino.R <= m.Destino.L || m.Destino.B <= m.Destino.T) m.Visible = 0;
                    }
                    DwmUpdateThumbnailProperties(minis[i], ref m);
                }
                if (primero) { SetWindowPos(tela, new IntPtr(-1), p.Left, p.Top, p.Width, p.Height, 0x50); UltimoRetraso = retraso + reloj.Elapsed.TotalMilliseconds; }
                cuadros++;
                if (t >= 1) break;
                DwmFlush(); // espera al siguiente cuadro de la pantalla
            }
            SetWindowPos(tela, IntPtr.Zero, 0, 0, 0, 0, 0x97);
            Vuelos++; UltimosCuadros = cuadros;
            Soltar();
        }

        // ---------- a qué icono va ----------
        static Rect4 Icono(IntPtr h, Rect4 e)
        {
            uint pid;
            GetWindowThreadProcessId(h, out pid);
            string ruta = "", app = "";
            IntPtr pr = OpenProcess(0x1000, false, pid);
            if (pr != IntPtr.Zero)
            {
                var s = new StringBuilder(1024); int n = 1024;
                if (QueryFullProcessImageName(pr, 0, s, ref n)) ruta = s.ToString();
                s.Length = 0; n = 1024;
                if (GetApplicationUserModelId(pr, ref n, s) == 0) app = s.ToString();
                CloseHandle(pr);
            }
            string exe = ruta == "" ? "?" : Path.GetFileName(ruta), corto = Path.GetFileNameWithoutExtension(exe);
            var clase = new StringBuilder(64);
            GetClassName(h, clase, 64);
            if (clase.ToString() == "CabinetWClass") app = "Microsoft.Windows.Explorer";
            string titulo = AutomationElement.FromHandle(h).Current.Name;
            var pantalla = WF.Screen.FromRectangle(System.Drawing.Rectangle.FromLTRB(e.L, e.T, e.R, e.B));
            foreach (var c in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
                for (IntPtr b = IntPtr.Zero; (b = FindWindowEx(IntPtr.Zero, b, c, null)) != IntPtr.Zero;)
                {
                    if (!WF.Screen.FromHandle(b).Equals(pantalla)) continue;
                    AutomationElement mejor = null; int puntos = 0;
                    foreach (AutomationElement x in AutomationElement.FromHandle(b).FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ClassNameProperty, "Taskbar.TaskListButtonAutomationPeer")))
                    {
                        string id = x.Current.AutomationId.Replace("Appid: ", ""), nombre = x.Current.Name;
                        int v = app != "" && id.Equals(app, StringComparison.OrdinalIgnoreCase) || id.Equals(ruta, StringComparison.OrdinalIgnoreCase) ? 5
                            : id.EndsWith("\\" + exe, StringComparison.OrdinalIgnoreCase) ? 4
                            : titulo != "" && nombre.StartsWith(titulo, StringComparison.OrdinalIgnoreCase) ? 3
                            : id.IndexOf(corto, StringComparison.OrdinalIgnoreCase) >= 0 || nombre.IndexOf(corto, StringComparison.OrdinalIgnoreCase) >= 0 ? 2 : 0;
                        if (v > puntos) { puntos = v; mejor = x; }
                    }
                    if (mejor == null) break;
                    var q = mejor.Current.BoundingRectangle;
                    if (!q.IsEmpty) return new Rect4 { L = (int)q.Left, T = (int)q.Top, R = (int)q.Right, B = (int)q.Bottom };
                }
            var m = pantalla.Bounds;
            return new Rect4 { L = m.Left + m.Width / 2 - 22, R = m.Left + m.Width / 2 + 22, T = m.Bottom - 48, B = m.Bottom };
        }
    }
}
