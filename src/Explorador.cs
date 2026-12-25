using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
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

        // ---------- fondo ----------
        delegate void Evento(IntPtr g, uint e, IntPtr h, int obj, int hijo, uint hilo, uint t);
        [StructLayout(LayoutKind.Sequential)] struct Margenes { public int L, R, T, B; }
        [DllImport("user32")] static extern IntPtr SetWinEventHook(uint a, uint b, IntPtr m, Evento e, uint p, uint t, uint f);
        [DllImport("user32")] static extern bool UnhookWinEvent(IntPtr g);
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

        static void AlCambiar(IntPtr g, uint e, IntPtr h, int obj, int hijo, uint hilo, uint t)
        {
            if (obj != 0 || hijo != 0 || !EsCarpeta(h)) return;
            Poner(h);
            // Al abrirse o pasar al frente, la ventana ajusta después su propio fondo: se repite cuando termina.
            foreach (int ms in e == 0x8002 ? new[] { 350, 1200 } : new[] { 40, 250 })
            {
                var r = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
                r.Tick += delegate { r.Stop(); if (frente != IntPtr.Zero) Poner(h); };
                r.Start();
            }
        }

        static void Poner(IntPtr h)
        {
            // Las que quedan atrás vuelven solas al fondo sólido de Windows.
            if (!IsWindow(h) || GetForegroundWindow() != h) return;
            if (!Oscuro) { Quitar(h); return; }
            var m = new Margenes { L = -1, R = -1, T = -1, B = -1 };
            DwmExtendFrameIntoClientArea(h, ref m);
            int fondo = Datos.A.ExploradorFondo == 2 ? 3 : 4; // acrílico o Mica
            DwmSetWindowAttribute(h, 38, ref fondo, 4);
            puestas.Add(h);
        }

        static void Quitar(IntPtr h)
        {
            if (!puestas.Remove(h) || !IsWindow(h)) return;
            var m = new Margenes { T = (int)(90 * GetDpiForWindow(h) / 96) }; // pestañas y barra de dirección, como lo deja Windows
            DwmExtendFrameIntoClientArea(h, ref m);
            int fondo = 4;
            DwmSetWindowAttribute(h, 38, ref fondo, 4);
        }

        /// Debe llamarse desde el hilo de la interfaz: los ganchos necesitan su cola de mensajes.
        public static void Aplicar()
        {
            if (Datos.A.ExploradorFondo == 0) { Cerrar(); return; }
            if (frente == IntPtr.Zero)
            {
                mostrar = SetWinEventHook(0x8002, 0x8002, IntPtr.Zero, guardado, 0, 0, 2);
                frente = SetWinEventHook(3, 3, IntPtr.Zero, guardado, 0, 0, 2);
            }
            puestas.RemoveWhere(h => !IsWindow(h));
            IntPtr actual = GetForegroundWindow();
            if (EsCarpeta(actual)) Poner(actual);
        }

        public static void Cerrar()
        {
            if (mostrar != IntPtr.Zero) UnhookWinEvent(mostrar);
            if (frente != IntPtr.Zero) UnhookWinEvent(frente);
            mostrar = frente = IntPtr.Zero;
            foreach (var h in new List<IntPtr>(puestas)) Quitar(h);
        }
    }
}
