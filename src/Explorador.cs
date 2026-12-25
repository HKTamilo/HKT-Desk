using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace HKTDesk
{
    /// Explorador de archivos de Windows: opciones de carpetas y fondo translúcido. No carga nada dentro de Explorer.
    public static class Explorador
    {
        public const string Clave = @"Software\Microsoft\Windows\CurrentVersion\Explorer";
        const string Menu = @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}";
        const string Servidor = Menu + @"\InprocServer32";

        // ---------- opciones ----------
        [DllImport("shell32")] static extern void SHGetSetSettings(byte[] estado, uint mascara, bool poner);

        public static void Opcion(string ruta, string nombre, int valor)
        {
            Reg.Poner(ruta, nombre, valor, RegistryValueKind.DWord);
            Refrescar();
        }

        /// Explorer guarda en memoria ocultos y extensiones: se le pasan desde el registro y se recargan las carpetas abiertas.
        public static void Refrescar()
        {
            var e = new byte[64]; // SHELLSTATE, con espacio de sobra
            if (Reg.Entero(Reg.Avanzado, "Hidden", 2) == 1) e[0] |= 1;
            if (Reg.Entero(Reg.Avanzado, "HideFileExt", 1) == 0) e[0] |= 2;
            SHGetSetSettings(e, 3, true);
            Sistema.RefrescarIconos();
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            try
            {
                foreach (dynamic w in shell.Windows())
                    try { w.Refresh(); } catch (Exception) { } // una ventana que se está cerrando
            }
            finally { Marshal.FinalReleaseComObject(shell); }
        }

        /// Una clave vacía del usuario tapa el menú nuevo de Windows 11 y aparece el completo.
        public static bool MenuCompleto
        {
            get { using (var k = Registry.CurrentUser.OpenSubKey(Servidor)) return k != null && (k.GetValue("") as string) == ""; }
        }

        public static void CambiarMenu(bool v)
        {
            Datos.Recordar("menu", "", "", () => new KeyValuePair<string, string>("bool", MenuCompleto.ToString()));
            EscribirMenu(v);
        }

        public static void EscribirMenu(bool v)
        {
            if (v) { using (var k = Registry.CurrentUser.CreateSubKey(Servidor)) k.SetValue("", ""); return; }
            Registry.CurrentUser.DeleteSubKey(Servidor, false);
            bool vacia;
            using (var k = Registry.CurrentUser.OpenSubKey(Menu)) vacia = k != null && k.SubKeyCount == 0 && k.ValueCount == 0;
            if (vacia) Registry.CurrentUser.DeleteSubKey(Menu, false);
        }

        // ---------- simplificar ----------
        const string Panel = Clave + @"\Modules\GlobalSettings\Sizer";
        public static readonly string[,] Lugares =
        {
            { "Inicio", "{f874310e-b6b7-47dc-bc84-b9e6b38f5903}" }, { "Galería", "{e88865ea-0e1c-4e20-9aa6-edcd0212c87c}" }, { "Red", "{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}" }
        };
        static string RutaLugar(int i) { return @"Software\Classes\CLSID\" + Lugares[i, 1]; }
        public static bool LugarVisible(int i) { return Reg.Entero(RutaLugar(i), "System.IsPinnedToNameSpaceTree", 1) == 1; }
        public static void MostrarLugar(int i, bool v) { Opcion(RutaLugar(i), "System.IsPinnedToNameSpaceTree", v ? 1 : 0); }

        public static bool PanelVisible
        {
            get
            {
                using (var k = Registry.CurrentUser.OpenSubKey(Panel))
                {
                    var b = k == null ? null : k.GetValue("PageSpaceControlSizer") as byte[];
                    return b == null || b.Length < 5 || b[4] != 0;
                }
            }
        }

        /// Explorer lo lee al abrir cada ventana: ancho, y si el panel izquierdo se ve.
        public static void MostrarPanel(bool v)
        {
            byte[] b = null;
            using (var k = Registry.CurrentUser.OpenSubKey(Panel)) if (k != null) b = k.GetValue("PageSpaceControlSizer") as byte[];
            if (b == null || b.Length < 16) b = new byte[] { 0xA0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0xEC, 3, 0, 0 };
            b[4] = (byte)(v ? 1 : 0);
            Reg.Poner(Panel, "PageSpaceControlSizer", b, RegistryValueKind.Binary);
        }

        /// Lo que se quita de una vez con el modo simple. El panel izquierdo se queda: sin él cuesta moverse.
        public static bool Simple
        {
            get { return Datos.A.ExploradorSinBotones && Reg.Entero(Reg.Avanzado, "ShowStatusBar", 1) == 0 && !LugarVisible(0) && !LugarVisible(1) && !LugarVisible(2); }
        }

        public static void PonerSimple(bool v)
        {
            Reg.Poner(Reg.Avanzado, "ShowStatusBar", v ? 0 : 1, RegistryValueKind.DWord);
            for (int i = 0; i < 3; i++) Reg.Poner(RutaLugar(i), "System.IsPinnedToNameSpaceTree", v ? 0 : 1, RegistryValueKind.DWord);
            Refrescar();
        }

        [StructLayout(LayoutKind.Sequential)] struct Rect { public int L, T, R, B; }
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string t);
        [DllImport("user32")] static extern bool GetWindowRect(IntPtr h, out Rect r);
        [DllImport("user32")] static extern IntPtr GetAncestor(IntPtr h, uint f);
        [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32")] static extern bool SetWindowPos(IntPtr h, IntPtr tras, int x, int y, int w, int alto, uint f);
        static readonly Evento guardadoMover = AlMover;
        static readonly Dictionary<uint, IntPtr> mover = new Dictionary<uint, IntPtr>(); // uno por proceso con carpetas abiertas
        static readonly Dictionary<uint, IntPtr> cerrar = new Dictionary<uint, IntPtr>();

        [StructLayout(LayoutKind.Sequential)] struct Punto { public int X, Y; }
        [DllImport("user32")] static extern bool GetClientRect(IntPtr h, out Rect r);
        [DllImport("user32")] static extern bool ClientToScreen(IntPtr h, ref Punto p);
        [DllImport("user32")] static extern bool RedrawWindow(IntPtr h, IntPtr r, IntPtr g, uint f);
        [DllImport("gdi32")] static extern IntPtr CreateRectRgn(int a, int b, int c, int d);
        [DllImport("user32")] static extern int GetWindowRgnBox(IntPtr h, out Rect r);
        [DllImport("user32")] static extern int SetWindowRgn(IntPtr h, IntPtr r, bool pintar);
        /// Iconos grandes en cada carpeta que se visita, una vez: si después la cambias a mano, se respeta.
        static readonly HashSet<string> vistas = new HashSet<string>();
        static void Vistas(IntPtr h)
        {
            if (!Datos.A.ExploradorIconos && Datos.A.ExploradorVistas.Count == 0) return;
            var hilo = Dispatcher.CurrentDispatcher;
            ThreadPool.QueueUserWorkItem(delegate
            {
                lock (vistas)
                    try
                    {
                        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                        try
                        {
                            foreach (dynamic w in shell.Windows())
                                try { if ((long)w.HWND == h.ToInt64()) Vista(w.Document, hilo); }
                                catch (Exception) { } // una ventana que se está cerrando o sin archivos
                        }
                        finally { Marshal.FinalReleaseComObject(shell); }
                    }
                    catch (COMException) { } // Explorer reiniciándose
            });
        }

        [ComImport, Guid("6d5140c1-7436-11ce-8034-00aa006009fa"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface Servicios { [PreserveSig] int QueryService(ref Guid s, ref Guid i, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
        [ComImport, Guid("00000114-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface VentanaOle { [PreserveSig] int GetWindow(out IntPtr h); }

        /// Todas las pestañas comparten ventana: la que está a la vista es la primera de sus listas.
        public static void EnPestana(IntPtr h, Action<dynamic> f)
        {
            IntPtr vista = FindWindowEx(h, IntPtr.Zero, "ShellTabWindowClass", null);
            var hilo = new Thread(() =>
            {
                try
                {
                    dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                    try
                    {
                        foreach (dynamic w in shell.Windows())
                            try
                            {
                                if ((long)w.HWND != h.ToInt64()) continue;
                                Guid s = new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837"), i = new Guid("00000114-0000-0000-C000-000000000046");
                                object o;
                                IntPtr suya;
                                if (((Servicios)(object)w).QueryService(ref s, ref i, out o) != 0 || ((VentanaOle)o).GetWindow(out suya) != 0 || suya != vista) continue;
                                f(w);
                                return;
                            }
                            catch (Exception) { } // una ventana que se está cerrando o sin archivos
                    }
                    finally { Marshal.FinalReleaseComObject(shell); }
                }
                catch (COMException) { } // Explorer reiniciándose
            }) { IsBackground = true };
            hilo.SetApartmentState(ApartmentState.STA); // desde otros hilos Explorer no dice qué pestaña es
            hilo.Start();
        }

        const string Portada = "::{F874310E-B6B7-47DC-BC84-B9E6B38F5903}"; // Inicio: acceso rápido, recientes, favoritos y compartidos
        static readonly Dictionary<IntPtr, DispatcherTimer> preguntas = new Dictionary<IntPtr, DispatcherTimer>();

        /// El título cambia antes de que la carpeta termine de cargar: se pregunta al tiro y dos veces más.
        static void DondeLuego(IntPtr h)
        {
            if (!Datos.A.ExploradorLateral) return;
            Donde(h);
            DispatcherTimer r;
            if (preguntas.TryGetValue(h, out r)) r.Stop();
            int vez = 0;
            r = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
            var este = r;
            r.Tick += delegate { if (++vez == 2 || !IsWindow(h)) { este.Stop(); preguntas.Remove(h); } if (IsWindow(h)) Donde(h); };
            preguntas[h] = r;
            r.Start();
        }

        static void Donde(IntPtr h)
        {
            if (!Datos.A.ExploradorLateral) return;
            var hilo = Dispatcher.CurrentDispatcher;
            EnPestana(h, w =>
            {
                string ruta = w.Document.Folder.Self.Path;
                if (ruta.StartsWith(Portada, StringComparison.OrdinalIgnoreCase)) { w.Navigate2(Lateral.Descargas()); return; }
                hilo.BeginInvoke(new Action(() => Lateral.Donde(h, ruta)));
            });
        }

        /// Con el panel propio sobra el de Windows, y las carpetas nuevas parten en Descargas y no en Inicio.
        public static void PonerLateral(bool v)
        {
            MostrarPanel(!v);
            if (v) { Reg.Poner(Reg.Avanzado, "LaunchTo", 3, RegistryValueKind.DWord); return; }
            Original antes;
            lock (Datos.Originales) antes = Datos.Originales.Find(x => x.Nombre == "LaunchTo");
            if (antes != null) Reg.Restaurar(antes);
        }

        static void Vista(dynamic d, Dispatcher hilo)
        {
            string ruta = d.Folder.Self.Path;
            if (ruta.StartsWith("::")) return; // Inicio, Este equipo y Galería tienen su propio diseño
            int modo = (int)d.CurrentViewMode, lado = (int)d.IconSize;
            string ahora = modo + "," + lado, antes;
            var a = Datos.A;
            bool conocida = a.ExploradorVistas.TryGetValue(ruta, out antes);
            var copia = new Dictionary<string, string>(a.ExploradorVistas);
            if (a.ExploradorIconos)
            {
                if (!vistas.Add(ruta) || (modo == 1 && lado >= 96) || (conocida && antes != ahora)) return;
                d.CurrentViewMode = 1; d.IconSize = 96;
                copia[ruta] = ahora;
            }
            else
            {
                if (!conocida) return;
                vistas.Remove(ruta);
                if (modo == 1 && lado == 96) { var p = antes.Split(','); d.CurrentViewMode = int.Parse(p[0]); d.IconSize = int.Parse(p[1]); }
                copia.Remove(ruta);
            }
            a.ExploradorVistas = copia;
            hilo.BeginInvoke(new Action(Datos.Guardar));
        }

        static void SoltarMover() { foreach (var g in mover.Values) UnhookWinEvent(g); foreach (var g in cerrar.Values) UnhookWinEvent(g); mover.Clear(); cerrar.Clear(); }

        static readonly Dictionary<IntPtr, int> recortadas = new Dictionary<IntPtr, int>(); // y cuánto separaba Windows la lista
        static readonly Dictionary<IntPtr, int> repuestas = new Dictionary<IntPtr, int>();

        /// Windows no deja quitar la fila de botones: se recorta la franja de arriba y la lista de archivos ocupa ese lugar.
        static void Acomodar(IntPtr h, bool sin)
        {
            IntPtr arriba = FindWindowEx(h, IntPtr.Zero, "Microsoft.UI.Content.DesktopChildSiteBridge", null), t = IntPtr.Zero;
            Rect a, r, dentro;
            if (arriba == IntPtr.Zero || !GetWindowRect(arriba, out a)) return;
            double e = GetDpiForWindow(h) / 96.0;
            int alto = a.B - a.T - (sin ? (int)(47 * e) : 0);
            if (a.B - a.T < 110 * e) return;
            int hueco;
            bool estaba = recortadas.TryGetValue(arriba, out hueco);
            int lado = cerrando ? 0 : Lateral.Ancho(h);
            bool corrida = corridas.Contains(h);
            if (!sin && !estaba && lado == 0 && !corrida) return;
            if (lado > 0) corridas.Add(h); else corridas.Remove(h);
            if (!estaba)
            {
                t = FindWindowEx(h, IntPtr.Zero, "ShellTabWindowClass", null);
                if (t == IntPtr.Zero || !GetWindowRect(t, out r)) return;
                hueco = Math.Max(0, Math.Min(6, r.T - a.B));
                t = IntPtr.Zero;
            }
            if (sin && !estaba)
            {
                recortadas[arriba] = hueco;
                repuestas[arriba] = 0;
            }
            // Mientras abre la ventana, Explorer borra el recorte. Reponerlo también avisa como movimiento: hay un tope para no girar en círculos.
            if (sin && (GetWindowRgnBox(arriba, out dentro) == 0 || dentro.B != alto) && repuestas[arriba]++ < 40) SetWindowRgn(arriba, CreateRectRgn(0, 0, 20000, alto), true);
            if (!sin) { recortadas.Remove(arriba); SetWindowRgn(arriba, IntPtr.Zero, true); }
            int techo = a.T + alto + hueco;
            GetClientRect(h, out dentro);
            var fondo = new Punto { Y = dentro.B };
            ClientToScreen(h, ref fondo);
            while ((t = FindWindowEx(h, t, "ShellTabWindowClass", null)) != IntPtr.Zero)
            {
                if (!GetWindowRect(t, out r)) continue;
                if (lado > 0 || corrida) { r.L = fondo.X + lado; r.R = fondo.X + dentro.R; }
                Rect ya;
                GetWindowRect(t, out ya);
                if ((ya.T != techo || ya.B != fondo.Y || ya.L != r.L || ya.R != r.R) && fondo.Y - techo > 60)
                {
                    SetWindowPos(t, IntPtr.Zero, r.L - a.L, techo - a.T, r.R - r.L, fondo.Y - techo, 0x114); // sin copiar lo ya dibujado
                    RedrawWindow(t, IntPtr.Zero, IntPtr.Zero, 0x485);
                    if (lado > 0) // en el hueco queda dibujado lo que había: negro es transparente para el vidrio
                    {
                        IntPtr dc = GetDC(h);
                        PatBlt(dc, 0, techo - fondo.Y + dentro.B, lado, fondo.Y - techo, 0x42);
                        ReleaseDC(h, dc);
                    }
                }
            }
        }

        [DllImport("user32")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32")] static extern bool PatBlt(IntPtr dc, int x, int y, int w, int alto, uint op);
        static readonly HashSet<IntPtr> corridas = new HashSet<IntPtr>(); // con la lista movida para dejar lugar al panel
        static bool cerrando;
        static DispatcherTimer tras;
        static readonly HashSet<IntPtr> movidas = new HashSet<IntPtr>();

        /// Al cambiar de tamaño o de pestaña, Explorer vuelve a repartir la ventana.
        static void AlMover(IntPtr g, uint e, IntPtr h, int obj, int hijo, uint hilo, uint t)
        {
            if (obj != 0 || hijo != 0) return;
            IntPtr v = GetAncestor(h, 2);
            if (!puestas.Contains(v)) return;
            if (h == v) { Cristal.Seguir(v); Lateral.Seguir(v); }
            if (e == 0x800C) { if (h == v) { Vistas(v); DondeLuego(v); } return; } // cambió el título: es otra carpeta
            if (e < 0x800B) return;
            movidas.Add(v); // se espera a que termine: a medio camino quedarían restos dibujados
            if (tras == null)
            {
                tras = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
                tras.Tick += delegate { tras.Stop(); foreach (var x in movidas) { if (IsWindow(x)) { Acomodar(x, Datos.A.ExploradorSinBotones); Lateral.Seguir(x); } if (ConCristal) Marco(x); } movidas.Clear(); };
            }
            tras.Stop(); tras.Start();
        }

        // ---------- fondo ----------
        delegate void Evento(IntPtr g, uint e, IntPtr h, int obj, int hijo, uint hilo, uint t);
        [StructLayout(LayoutKind.Sequential)] struct Margenes { public int L, R, T, B; }
        [DllImport("user32")] static extern IntPtr SetWinEventHook(uint a, uint b, IntPtr m, Evento e, uint p, uint t, uint f);
        [DllImport("user32")] static extern bool UnhookWinEvent(IntPtr g);
        delegate bool Enum(IntPtr h, IntPtr l);
        [DllImport("user32")] static extern bool EnumWindows(Enum f, IntPtr l);
        [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32")] static extern bool IsWindow(IntPtr h);
        [DllImport("user32")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32")] static extern uint GetDpiForWindow(IntPtr h);
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int n);
        [DllImport("dwmapi")] static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref Margenes m);

        static readonly Evento guardado = AlCambiar; // evita que el recolector lo libere
        static readonly HashSet<IntPtr> puestas = new HashSet<IntPtr>();
        static IntPtr mostrar, frente;

        /// En el tema claro Windows pinta las carpetas de blanco sólido y taparía el fondo.
        public static bool Oscuro { get { return Reg.Entero(Reg.Tema, "AppsUseLightTheme", 1) == 0; } }

        static bool EsCarpeta(IntPtr h)
        {
            var s = new StringBuilder(32);
            GetClassName(h, s, 32);
            return s.ToString() == "CabinetWClass";
        }

        /// Al pasar al frente o quedar atrás, Explorer vuelve a pintar sólidos el título y la dirección.
        static void Reponer()
        {
            foreach (int ms in new[] { 30, 120, 350, 800 })
            {
                var r = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
                r.Tick += delegate { r.Stop(); if (ConCristal) foreach (var x in puestas) Marco(x); };
                r.Start();
            }
        }

        static void AlCambiar(IntPtr g, uint e, IntPtr h, int obj, int hijo, uint hilo, uint t)
        {
            if (obj != 0 || hijo != 0) return;
            if (!EsCarpeta(h)) { if (e == 3 && ConCristal && puestas.Count > 0) Reponer(); return; }
            Poner(h);
            if (ConCristal) Reponer();
            // Al abrirse o pasar al frente, la ventana ajusta después su propio fondo: se repite cuando termina.
            foreach (int ms in e == 0x8002 ? new[] { 350, 1200 } : new[] { 40, 250 })
            {
                var r = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
                r.Tick += delegate
                {
                    r.Stop();
                    if (frente == IntPtr.Zero) return;
                    if (IsWindow(h)) Poner(h);
                    foreach (var x in puestas) if (x != h) Marco(x);
                };
                r.Start();
            }
        }

        static void Poner(IntPtr h)
        {
            var a = Datos.A;
            puestas.Add(h);
            uint pid;
            GetWindowThreadProcessId(h, out pid);
            if (!mover.ContainsKey(pid))
            {
                mover[pid] = SetWinEventHook(0x800B, 0x800C, IntPtr.Zero, guardadoMover, pid, 0, 2);
                cerrar[pid] = SetWinEventHook(0x8001, 0x8003, IntPtr.Zero, guardadoMover, pid, 0, 2);
            }
            Acomodar(h, a.ExploradorSinBotones);
            Lateral.Seguir(h);
            Vistas(h);
            DondeLuego(h);
            if (a.ExploradorBorde != "") { int c = Ventanas.Color(a.ExploradorBorde); DwmSetWindowAttribute(h, 34, ref c, 4); }
            if (a.ExploradorEsquinas != 0) { int q = a.ExploradorEsquinas; DwmSetWindowAttribute(h, 33, ref q, 4); }
            if (a.ExploradorFondo == 0 || !Oscuro) { Marco(h); return; }
            if (a.ExploradorFondo == 3) { int c = Ventanas.Color(Legible(a.ExploradorColor)); DwmSetWindowAttribute(h, 35, ref c, 4); }
            if (a.ExploradorFondo == 2) { Marco(h); Cristal.Seguir(h); return; }
            // Las que quedan atrás vuelven solas al fondo sólido de Windows.
            if (GetForegroundWindow() != h) { Marco(h); return; }
            var m = new Margenes { L = -1, R = -1, T = -1, B = -1 };
            DwmExtendFrameIntoClientArea(h, ref m);
            int fondo = new[] { 4, 4, 3, 1 }[a.ExploradorFondo]; // Mica, acrílico o solo el color de la ventana
            DwmSetWindowAttribute(h, 38, ref fondo, 4);
        }

        /// Windows pinta distinto lo que había bajo los botones: sin ellos, su franja llega solo hasta la dirección.
        static void Marco(IntPtr h)
        {
            if (!IsWindow(h)) return;
            if (ConCristal) { Cristal.Abrir(h); return; }
            if (!Datos.A.ExploradorSinBotones) return;
            var m = new Margenes { T = (int)(87 * GetDpiForWindow(h) / 96) };
            DwmExtendFrameIntoClientArea(h, ref m);
        }

        static void Quitar(IntPtr h, bool conBotones)
        {
            Cristal.Cerrar(h);
            Lateral.Cerrar(h);
            if (!puestas.Remove(h) || !IsWindow(h)) return;
            if (conBotones) Acomodar(h, false);
            var m = new Margenes { T = (int)(90 * GetDpiForWindow(h) / 96) }; // pestañas y barra de dirección, como lo deja Windows
            DwmExtendFrameIntoClientArea(h, ref m);
            int fondo = 4;
            DwmSetWindowAttribute(h, 38, ref fondo, 4);
            Ventanas.Repintar(h);
        }

        /// El texto de las carpetas es blanco: un color muy claro se oscurece sin cambiar de tono.
        public static string Legible(string rgb)
        {
            int c = Convert.ToInt32(rgb, 16), r = c >> 16, g = c >> 8 & 0xFF, b = c & 0xFF;
            double k = Math.Min(1, 72 / Math.Max(1, .2126 * r + .7152 * g + .0722 * b));
            return ((int)(r * k) << 16 | (int)(g * k) << 8 | (int)(b * k)).ToString("X6");
        }

        public static bool ConCristal { get { return Datos.A.ExploradorFondo == 2 && Oscuro; } }

        public static bool Activo { get { return Datos.A.ExploradorLateral || Datos.A.ExploradorIconos || Datos.A.ExploradorVistas.Count > 0 || Datos.A.ExploradorFondo != 0 || Datos.A.ExploradorBorde != "" || Datos.A.ExploradorSinBotones || Datos.A.ExploradorEsquinas != 0; } }

        /// Debe llamarse desde el hilo de la interfaz: los ganchos necesitan su cola de mensajes.
        public static void Aplicar()
        {
            // Se parte de cero para que no quede nada de la elección anterior.
            foreach (var h in new List<IntPtr>(puestas)) Quitar(h, !Datos.A.ExploradorSinBotones);
            foreach (var x in new List<IntPtr>(recortadas.Keys)) if (!IsWindow(x)) { recortadas.Remove(x); repuestas.Remove(x); }
            if (!Activo) { Cerrar(); return; }
            if (frente == IntPtr.Zero)
            {
                mostrar = SetWinEventHook(0x8002, 0x8002, IntPtr.Zero, guardado, 0, 0, 2);
                frente = SetWinEventHook(3, 3, IntPtr.Zero, guardado, 0, 0, 0); // también al pasar a la propia app
            }
            EnumWindows((h, l) => { if (IsWindowVisible(h) && EsCarpeta(h)) Poner(h); return true; }, IntPtr.Zero);
        }

        public static void Cerrar()
        {
            if (mostrar != IntPtr.Zero) UnhookWinEvent(mostrar);
            if (frente != IntPtr.Zero) UnhookWinEvent(frente);
            SoltarMover();
            mostrar = frente = IntPtr.Zero;
            cerrando = true;
            foreach (var h in new List<IntPtr>(puestas)) Quitar(h, true);
            cerrando = false;
        }
    }

    /// Vidrio propio detrás de cada carpeta, como el del Inicio: el de Windows es gris y se apaga al cambiar de ventana.
    class Cristal : Window
    {
        [StructLayout(LayoutKind.Sequential)] struct Rect4 { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] struct Detras { public uint Que; public int Si; public IntPtr Zona; public int Max; }
        [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32")] static extern bool IsWindow(IntPtr h);
        [DllImport("user32")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32")] static extern bool IsZoomed(IntPtr h);
        [DllImport("user32")] static extern IntPtr GetWindow(IntPtr h, uint c);
        [DllImport("user32")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32")] static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32")] static extern bool SetWindowPos(IntPtr h, IntPtr tras, int x, int y, int w, int alto, uint f);
        [DllImport("gdi32")] static extern IntPtr CreateRectRgn(int a, int b, int c, int d);
        [DllImport("gdi32")] static extern bool DeleteObject(IntPtr h);
        [DllImport("dwmapi")] static extern int DwmEnableBlurBehindWindow(IntPtr h, ref Detras d);
        [DllImport("dwmapi")] static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref Rect4 m);
        [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int n);
        [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out Rect4 v, int n);
        [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int n);

        static readonly Dictionary<IntPtr, Cristal> abiertos = new Dictionary<IntPtr, Cristal>();
        static DispatcherTimer reloj;
        IntPtr mia;
        string puesto = "";

        Cristal()
        {
            Title = "HKT Desk · Vidrio";
            WindowStyle = WindowStyle.None; AllowsTransparency = true; ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false; ShowActivated = false; Focusable = false; IsHitTestVisible = false;
            Left = Top = -9000; Width = Height = 10;
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            mia = new WindowInteropHelper(this).Handle;
            SetWindowLong(mia, -20, GetWindowLong(mia, -20) | 0x80 | 0x20 | 0x08000000); // sin Alt+Tab, sin clics y sin foco
        }

        /// Deja transparente la carpeta, sin el fondo de Windows: encima de este vidrio se ve lechoso.
        public static void Abrir(IntPtr h)
        {
            var d = new Detras { Que = 3, Si = 1, Zona = CreateRectRgn(0, 0, -1, -1) };
            DwmEnableBlurBehindWindow(h, ref d);
            DeleteObject(d.Zona);
            var m = new Rect4 { L = -1, T = -1, R = -1, B = -1 };
            DwmExtendFrameIntoClientArea(h, ref m);
            int nada = -2, fondo = 1;
            DwmSetWindowAttribute(h, 35, ref nada, 4);
            DwmSetWindowAttribute(h, 38, ref fondo, 4);
        }

        public static void Seguir(IntPtr h)
        {
            if (!Explorador.ConCristal) return;
            if (!IsWindow(h)) { Cerrar(h); return; }
            Cristal c;
            if (!abiertos.TryGetValue(h, out c)) { c = new Cristal(); abiertos[h] = c; c.Show(); }
            var a = Datos.A;
            Rect4 r;
            int oculta;
            DwmGetWindowAttribute(h, 9, out r, 16); // sin la sombra
            DwmGetWindowAttribute(h, 14, out oculta, 4); // en otro escritorio virtual
            bool ver = IsWindowVisible(h) && !IsIconic(h) && oculta == 0 && r.R - r.L > 4 && r.B - r.T > 4;
            string estado = !ver ? "no" : r.L + "," + r.T + "," + r.R + "," + r.B + "," + IsZoomed(h) + a.ExploradorEsquinas + a.ExploradorTinte + a.ExploradorOpacidad;
            if (estado == c.puesto && (!ver || GetWindow(h, 2) == c.mia)) return;
            if (!ver) SetWindowPos(c.mia, IntPtr.Zero, 0, 0, 0, 0, 0x97); // esconder sin mover
            else
            {
                if (estado != c.puesto)
                {
                    var t = (Color)ColorConverter.ConvertFromString("#" + Explorador.Legible(a.ExploradorTinte));
                    t.A = (byte)(a.ExploradorOpacidad * 255 / 100);
                    var ya = c.Background as SolidColorBrush;
                    if (ya == null || ya.Color != t) c.Background = new SolidColorBrush(t);
                }
                SetWindowPos(c.mia, h, r.L + 1, r.T + 1, r.R - r.L - 2, r.B - r.T - 2, 0x250);
                if (estado != c.puesto)
                {
                    Vidrio.Aplicar(c.mia, true, true);
                    int q = IsZoomed(h) || a.ExploradorEsquinas == 1 ? 1 : a.ExploradorEsquinas == 3 ? 3 : 2;
                    DwmSetWindowAttribute(c.mia, 33, ref q, 4);
                }
            }
            c.puesto = estado;
            if (reloj != null) return;
            reloj = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) }; // por si algo se cuela entre los dos
            reloj.Tick += delegate { foreach (var x in new List<IntPtr>(abiertos.Keys)) Seguir(x); };
            reloj.Start();
        }

        public static void Cerrar(IntPtr h)
        {
            Cristal c;
            if (!abiertos.TryGetValue(h, out c)) return;
            abiertos.Remove(h);
            c.Close();
            if (abiertos.Count == 0 && reloj != null) { reloj.Stop(); reloj = null; }
            if (!IsWindow(h)) return;
            var d = new Detras { Que = 1 };
            DwmEnableBlurBehindWindow(h, ref d);
            int normal = -1;
            DwmSetWindowAttribute(h, 35, ref normal, 4);
        }
    }
}
