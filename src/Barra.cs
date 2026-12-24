using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace HKTDesk
{
    /// Carga HKTDeskBarra.dll en Explorer y le manda la apariencia de la barra de tareas.
    public static class Barra
    {
        public static string Clase = "HKTDeskBarraWnd3";
        /// Módulos de versiones anteriores, que siguen cargados hasta que Explorer se reinicie.
        static readonly string[,] Anteriores = { { "HKTDeskBarraWnd1", "normal|00000000|1|0|0" }, { "HKTDeskBarraWnd2", "normal|00000000|1|0|0|0" } };

        /// Al pasar el mouse: 0 nada, 1 se eleva el icono, 2 ola con los vecinos.
        public static int Iconos;
        static readonly Guid Clsid = new Guid("6F0B7C52-3C1B-4B0E-9A57-2D1E5A6C9E41");
        const int NoEncontrado = unchecked((int)0x80070490);

        [DllImport("Windows.UI.Xaml.dll", CharSet = CharSet.Unicode)]
        static extern int InitializeXamlDiagnosticsEx(string conexion, uint pid, string diag, string dll, Guid clsid, string datos);
        [DllImport("user32", CharSet = CharSet.Unicode)]
        static extern IntPtr FindWindowEx(IntPtr padre, IntPtr tras, string clase, string titulo);
        [DllImport("user32")]
        static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32", SetLastError = true)]
        static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, ref CopyData l, uint flags, uint ms, out IntPtr r);

        [StructLayout(LayoutKind.Sequential)]
        struct CopyData { public IntPtr Id; public int Bytes; public IntPtr Datos; }

        static IntPtr Ventana()
        {
            return FindWindowEx(new IntPtr(-3), IntPtr.Zero, Clase, null);
        }

        static void Conectar(string dll)
        {
            if (!File.Exists(dll)) throw new FileNotFoundException("Falta HKTDeskBarra3.dll junto al programa.", dll);
            IntPtr barra = FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Shell_TrayWnd", null);
            if (barra == IntPtr.Zero) throw new InvalidOperationException("No encuentro la barra de tareas.");
            uint pid;
            GetWindowThreadProcessId(barra, out pid);
            int hr = NoEncontrado;
            for (int i = 1; i <= 200 && hr == NoEncontrado; i++)
                hr = InitializeXamlDiagnosticsEx("VisualDiagConnection" + i, pid, null, dll, Clsid, null);
            if (hr < 0) throw new Win32Exception(hr, "Explorer rechazó el módulo de la barra (0x" + hr.ToString("X8") + ").");
        }

        /// Devuelve cuántas barras cambiaron (una por monitor).
        public static int Aplicar(string dll, string modo, string argb, bool linea, int radio, int margen)
        {
            IntPtr v = Ventana();
            if (v == IntPtr.Zero)
            {
                for (int i = 0; i < Anteriores.GetLength(0); i++) Apagar(Anteriores[i, 0], Anteriores[i, 1]);
                Conectar(dll);
                for (int i = 0; i < 50 && (v = Ventana()) == IntPtr.Zero; i++) Thread.Sleep(100);
                if (v == IntPtr.Zero)
                    throw new InvalidOperationException("El módulo no encontró el fondo de la barra. Puede que esta versión de Windows la dibuje de otra forma.");
                Thread.Sleep(400); // deja que termine de recorrer el árbol visual
            }
            long n = Mandar(v, string.Join("|", modo, argb, linea ? "1" : "0", radio.ToString(), margen.ToString(), Iconos.ToString()));
            if (n < 0) throw new Win32Exception((int)n, "Windows rechazó ese estilo (0x" + ((int)n).ToString("X8") + ").");
            if (n == 0) throw new InvalidOperationException("No había ninguna barra que cambiar.");
            modoPrevio = modo; argbPrevio = argb; radioPrevio = radio; margenPrevio = margen;
            return (int)n;
        }

        static long Mandar(IntPtr v, string t)
        {
            t += "\0";
            var cd = new CopyData { Id = new IntPtr(0x4C5A), Bytes = t.Length * 2, Datos = Marshal.StringToHGlobalUni(t) };
            try
            {
                IntPtr r;
                if (SendMessageTimeout(v, 0x4A, IntPtr.Zero, ref cd, 2, 4000, out r) == IntPtr.Zero)
                    throw new TimeoutException("Explorer no respondió a tiempo.");
                return r.ToInt64();
            }
            finally { Marshal.FreeHGlobal(cd.Datos); }
        }

        /// Un módulo anterior devuelve la barra a su estado para que no compita con el nuevo.
        static void Apagar(string clase, string normal)
        {
            IntPtr v = FindWindowEx(new IntPtr(-3), IntPtr.Zero, clase, null);
            if (v == IntPtr.Zero) return;
            try { Mandar(v, normal); } catch (TimeoutException) { }
        }

        static string modoPrevio, argbPrevio;
        static int radioPrevio, margenPrevio;

        /// Llega al nuevo aspecto en pasos cortos. Sin un color de partida conocido, cambia de una vez.
        public static int Transicion(string dll, string modo, string argb, bool linea, int radio, int margen)
        {
            bool puede = Ventana() != IntPtr.Zero && ConColor(modoPrevio) && ConColor(modo);
            if (puede)
            {
                uint a = Convert.ToUInt32(argbPrevio, 16), b = Convert.ToUInt32(argb, 16);
                if (modoPrevio == "transparente") a = b & 0xFFFFFF;
                if (modo == "transparente") b = a & 0xFFFFFF;
                int r0 = radioPrevio, m0 = margenPrevio;
                const int pasos = 12;
                for (int k = 1; k < pasos; k++)
                {
                    double t = 1 - Math.Pow(1 - (double)k / pasos, 3);
                    uint c = 0;
                    for (int s = 0; s < 32; s += 8)
                        c |= (uint)Math.Round((a >> s & 0xFF) + ((double)(b >> s & 0xFF) - (a >> s & 0xFF)) * t) << s;
                    Aplicar(dll, "color", c.ToString("X8"), linea, (int)(r0 + (radio - r0) * t), (int)(m0 + (margen - m0) * t));
                    Thread.Sleep(16);
                }
            }
            return Aplicar(dll, modo, argb, linea, radio, margen);
        }

        static bool ConColor(string m) { return m == "color" || m == "transparente"; }

        /// Solo toca la barra si el módulo ya está cargado.
        public static void Normal(string dll)
        {
            Iconos = 0;
            if (Ventana() != IntPtr.Zero) Aplicar(dll, "normal", "00000000", true, 0, 0);
        }
    }
}
