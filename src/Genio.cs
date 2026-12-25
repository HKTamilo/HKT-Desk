using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Threading;
using WF = System.Windows.Forms;

namespace HKTDesk
{
    /// Efecto genio: al minimizar, la ventana se estira y entra en su icono de la barra.
    /// Una miniatura del compositor de Windows mantiene la ventana a la vista mientras se copia su imagen, y esa
    /// imagen se deforma línea por línea con bordes suavizados. No carga nada en otros programas.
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
        [StructLayout(LayoutKind.Sequential)] struct Par { public int X, Y; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] struct Mezcla { public byte Op, Flags, Alfa, Formato; }
        [StructLayout(LayoutKind.Sequential)] struct Cabecera { public int Tam, Ancho, Alto; public short Planos, Bits; public int Compresion, Bytes, X, Y, Usados, Importantes; }
        [DllImport("user32")] static extern bool UpdateLayeredWindow(IntPtr h, IntPtr dc, ref Par pos, ref Par tam, IntPtr de, ref Par origen, int color, ref Mezcla m, int f);
        [DllImport("gdi32")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32")] static extern IntPtr CreateDIBSection(IntPtr dc, ref Cabecera c, uint uso, out IntPtr bits, IntPtr s, uint o);
        [DllImport("gdi32")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [DllImport("gdi32")] static extern bool DeleteObject(IntPtr o);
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

        const int Duracion = 430;
        static Dispatcher hilo;

        // Todo lo de abajo se usa solo en el hilo del efecto.
        static IntPtr tela, lienzo, ventana, mini;
        static Rect4 marco, entera;        // la parte visible de la ventana y la ventana con sus bordes invisibles
        static volatile object destino;    // Rect4 del icono en la barra, buscado aparte
        static bool calmada;
        static DispatcherTimer limpieza;
        static bool volando;               // al esperar a los otros hilos pueden entrar avisos: durante el vuelo se ignoran
        static Aviso alAviso;
        public static int Vuelos;
        public static double UltimoRetraso, UltimosCuadros, UltimaCopia;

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
                lienzo = CreateWindowEx(0x80 | 0x8 | 0x20 | 0x80000 | 0x08000000, "Static", "HKT Desk · Genio", 0x80000000, 0, 0, 10, 10, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                alAviso = AlAviso;
                IntPtr a = SetWinEventHook(3, 3, IntPtr.Zero, alAviso, 0, 0, 0), b = SetWinEventHook(0x16, 0x17, IntPtr.Zero, alAviso, 0, 0, 0);
                var reloj = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
                limpieza = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                limpieza.Tick += delegate { limpieza.Stop(); Sobrante.Soltar(); };
                reloj.Tick += delegate { Repasar(); };
                reloj.Start();
                listo.Set();
                Dispatcher.Run();
                reloj.Stop();
                UnhookWinEvent(a); UnhookWinEvent(b);
                Soltar();
                DestroyWindow(tela); DestroyWindow(lienzo);
            }) { IsBackground = true, Name = "Genio", Priority = ThreadPriority.AboveNormal };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            listo.WaitOne();
        }

        static void AlAviso(IntPtr g, uint ev, IntPtr h, int o, int c, uint t, uint hora)
        {
            if (o != 0 || volando) return;
            try
            {
                if (ev == 0x16 && h == ventana) Volar((Environment.TickCount - (int)hora));
                else if (ev != 0x16) Seguir();
            }
            catch (Exception) { Soltar(); }
        }

        static void Repasar()
        {
            if (volando) return;
            try { Seguir(); } catch (Exception) { Soltar(); }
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
                if (DwmRegisterThumbnail(tela, h, out mini) != 0) { Soltar(); return; }
            }
            Rect4 e, w;
            if (DwmGetWindowAttribute(h, 9, out e, 16) != 0 || !GetWindowRect(h, out w)) return;
            bool movida = !e.Equals(marco) || destino == null;
            marco = e; entera = w;
            if (movida || Environment.TickCount % 10 == 0) { var hh = h; var ee = e; ThreadPool.QueueUserWorkItem(delegate { try { var d = Icono(hh, ee); if (ventana == hh) destino = d; } catch (Exception) { } }); }
        }

        static void Soltar()
        {
            if (mini != IntPtr.Zero) { DwmUnregisterThumbnail(mini); mini = IntPtr.Zero; }
            int si = 0;
            if (calmada) DwmSetWindowAttribute(ventana, 3, ref si, 4); // devuelve la animación de Windows
            calmada = false; ventana = IntPtr.Zero;
        }

        static double Suave(double x) { x = Math.Max(0, Math.Min(1, x)); return x * x * (3 - 2 * x); }

        static void Volar(int retraso)
        {
            Medida s;
            if (mini == IntPtr.Zero || DwmQueryThumbnailSourceSize(mini, out s) != 0 || s.W < 2 || s.H < 2) { Soltar(); return; }
            var p = WF.Screen.FromRectangle(System.Drawing.Rectangle.FromLTRB(marco.L, marco.T, marco.R, marco.B)).Bounds;
            Rect4 d = destino is Rect4 ? (Rect4)destino : new Rect4 { L = p.Left + p.Width / 2 - 22, R = p.Left + p.Width / 2 + 22, T = p.Bottom - 48, B = p.Bottom };
            // La miniatura puede incluir los bordes invisibles de la ventana.
            bool conBorde = Math.Abs(s.W - (entera.R - entera.L)) <= 2 && Math.Abs(s.W - (marco.R - marco.L)) > 2;
            int ox = conBorde ? marco.L - entera.L : 0, oy = conBorde ? marco.T - entera.T : 0;
            int W = marco.R - marco.L, H = marco.B - marco.T;
            IntPtr dc = IntPtr.Zero, mapa = IntPtr.Zero, viejo = IntPtr.Zero;
            var reloj = Stopwatch.StartNew();
            volando = true;
            try
            {
                // 1. La ventana sigue a la vista, quieta, mientras se copia.
                var m = new Miniatura { Flags = 1 | 2 | 4 | 8, Opacidad = 255, Visible = 1 };
                m.Destino = new Rect4 { L = marco.L - p.Left, T = marco.T - p.Top, R = marco.R - p.Left, B = marco.B - p.Top };
                m.Origen = new Rect4 { L = ox, T = oy, R = conBorde ? ox + W : s.W, B = conBorde ? oy + H : s.H };
                DwmUpdateThumbnailProperties(mini, ref m);
                SetWindowPos(tela, new IntPtr(-1), p.Left, p.Top, p.Width, p.Height, 0x50);
                UltimoRetraso = retraso + reloj.Elapsed.TotalMilliseconds;
                DwmFlush(); DwmFlush();
                int[] de = Copiar(W, H);

                // 2. Se dibuja encima, cuadro a cuadro.
                var c = new Cabecera { Tam = 40, Ancho = p.Width, Alto = -p.Height, Planos = 1, Bits = 32 };
                IntPtr bits;
                dc = CreateCompatibleDC(IntPtr.Zero);
                mapa = CreateDIBSection(dc, ref c, 0, out bits, IntPtr.Zero, 0);
                if (mapa == IntPtr.Zero) return;
                viejo = SelectObject(dc, mapa);
                double fin = d.T + 8, camino = Math.Max(1, fin - marco.T), il = d.L + 8, ir = d.R - 8;
                int cuadros = 0, techo = marco.T - p.Top, piso = Math.Min(p.Height, (int)fin - p.Top);
                var desde = new int[p.Height]; var hasta = new int[p.Height]; // lo pintado en cada línea, para limpiarlo
                var pos = new Par { X = p.Left, Y = p.Top }; var tam = new Par { X = p.Width, Y = p.Height }; var cero = new Par();
                var mezcla = new Mezcla { Alfa = 255, Formato = 1 };
                UltimaCopia = reloj.Elapsed.TotalMilliseconds;
                reloj.Restart();
                while (true)
                {
                    double t = cuadros == 0 ? 0 : Math.Min(1, reloj.Elapsed.TotalMilliseconds / Duracion);
                    double dobla = Suave(t / 0.48), x = Math.Max(0, (t - 0.12) / 0.88);
                    int arriba = techo + (int)Math.Round(x * x * camino);
                    Parallel.For(Math.Max(0, techo), piso, () => new int[p.Width], (y, estado, linea) =>
                    {
                        int fila = y - arriba, a = 0, b = 0;
                        if (t < 1 && fila >= 0 && fila < H)
                        {
                            // El ancho depende de la altura en que va: por eso se angosta como en un embudo.
                            double k = Suave((y - techo) / camino) * dobla;
                            Linea(de, fila * W, W, linea, marco.L + (il - marco.L) * k - p.Left, marco.R + (ir - marco.R) * k - p.Left, out a, out b);
                        }
                        int a0 = desde[y], b0 = hasta[y], u = b0 > a0 ? (b > a ? Math.Min(a, a0) : a0) : a, v = b0 > a0 ? (b > a ? Math.Max(b, b0) : b0) : b;
                        if (v > u)
                        {
                            for (int q = u; q < v; q++) if (q < a || q >= b) linea[q] = 0;
                            Marshal.Copy(linea, u, new IntPtr(bits.ToInt64() + ((long)y * p.Width + u) * 4), v - u);
                        }
                        desde[y] = a; hasta[y] = b;
                        return linea;
                    }, linea => { });
                    UpdateLayeredWindow(lienzo, IntPtr.Zero, ref pos, ref tam, dc, ref cero, 0, ref mezcla, 2);
                    if (cuadros == 0) SetWindowPos(lienzo, new IntPtr(-1), 0, 0, 0, 0, 0x53);
                    cuadros++;
                    if (t >= 1) break;
                    DwmFlush(); // espera al siguiente cuadro de la pantalla
                    if (cuadros == 1) { DwmFlush(); SetWindowPos(tela, IntPtr.Zero, 0, 0, 0, 0, 0x97); reloj.Restart(); }
                }
                Vuelos++; UltimosCuadros = cuadros;
            }
            finally
            {
                SetWindowPos(tela, IntPtr.Zero, 0, 0, 0, 0, 0x97);
                SetWindowPos(lienzo, IntPtr.Zero, 0, 0, 0, 0, 0x97);
                if (viejo != IntPtr.Zero) SelectObject(dc, viejo);
                if (mapa != IntPtr.Zero) DeleteObject(mapa);
                if (dc != IntPtr.Zero) DeleteDC(dc);
                Soltar();
                volando = false;
                limpieza.Stop(); limpieza.Start(); // la copia de la ventana pesa varios MB
                Dispatcher.CurrentDispatcher.BeginInvoke(new Action(Repasar)); // prepara la ventana que quedó al frente
            }
        }

        /// Imagen de la ventana tal como se ve, con las esquinas redondeadas ya recortadas.
        static int[] Copiar(int W, int H)
        {
            var px = new int[W * H];
            using (var b = new System.Drawing.Bitmap(W, H, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
            {
                using (var g = System.Drawing.Graphics.FromImage(b)) g.CopyFromScreen(marco.L, marco.T, 0, 0, b.Size);
                var l = b.LockBits(new System.Drawing.Rectangle(0, 0, W, H), System.Drawing.Imaging.ImageLockMode.ReadOnly, b.PixelFormat);
                Marshal.Copy(l.Scan0, px, 0, px.Length);
                b.UnlockBits(l);
            }
            for (int i = 0; i < px.Length; i++) px[i] |= unchecked((int)0xFF000000);
            var z = WF.Screen.FromHandle(ventana).WorkingArea;
            int r = W >= z.Width && H >= z.Height ? 0 : 8; // maximizada no lleva esquinas
            if (W > 2 * r && H > 2 * r)
                for (int y = 0; y < r; y++)
                    for (int x = 0; x < r; x++)
                    {
                        double f = Math.Max(0, Math.Min(1, r + 0.5 - Math.Sqrt((r - x - 0.5) * (r - x - 0.5) + (r - y - 0.5) * (r - y - 0.5))));
                        if (f >= 1) continue;
                        foreach (int i in new[] { y * W + x, y * W + W - 1 - x, (H - 1 - y) * W + x, (H - 1 - y) * W + W - 1 - x })
                        {
                            int v = px[i];
                            px[i] = (int)(255 * f) << 24 | (int)((v >> 16 & 255) * f) << 16 | (int)((v >> 8 & 255) * f) << 8 | (int)((v & 255) * f);
                        }
                    }
            return px;
        }

        /// Una línea de la ventana llevada al ancho pedido. Cada píxel promedia todo lo que cubre, y en los bordes
        /// queda a medio tono: por eso no se ven escalones.
        static void Linea(int[] de, int o, int W, int[] a, double izq, double der, out int x0, out int x1)
        {
            x0 = Math.Max(0, (int)Math.Floor(izq)); x1 = Math.Min(a.Length, (int)Math.Ceiling(der));
            if (x1 <= x0) { x0 = x1 = 0; return; }
            if (der - izq == W && izq == Math.Floor(izq)) { Array.Copy(de, o + x0 - (int)izq, a, x0, x1 - x0); return; }
            float paso = (float)(W / Math.Max(1, der - izq)), inv = 1f / paso;
            for (int x = x0; x < x1; x++)
            {
                float u = (float)((x - izq) * paso), v = Math.Min(W, u + paso);
                if (u < 0) u = 0;
                float ca = 0, cr = 0, cg = 0, cb = 0;
                for (int i = (int)u; i < v; i++)
                {
                    float w = Math.Min(i + 1, v) - Math.Max(i, u);
                    int c = de[o + i];
                    ca += (c >> 24 & 255) * w; cr += (c >> 16 & 255) * w; cg += (c >> 8 & 255) * w; cb += (c & 255) * w;
                }
                a[x] = (int)(ca * inv + 0.5f) << 24 | (int)(cr * inv + 0.5f) << 16 | (int)(cg * inv + 0.5f) << 8 | (int)(cb * inv + 0.5f);
            }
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
