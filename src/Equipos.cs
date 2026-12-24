using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;

namespace HKTDesk
{
    /// Lo que la persona cambió de un dispositivo: nombre, tipo o foto.
    public class EquipoConf
    {
        public string Id { get; set; }
        public string Nombre { get; set; }
        public string Tipo { get; set; }
        public string Foto { get; set; }
    }

    public class Equipo
    {
        public string Id, Nombre, Tipo, Via;
        public int? Bateria;
        public bool Cargando, Conectado = true;
        public DeviceInformation Bluetooth;
    }

    /// Encuentra mouse, teclados, audífonos y controles, por USB, receptor o Bluetooth. Solo lee.
    static class Equipos
    {
        [StructLayout(LayoutKind.Sequential)] struct Interfaz { public int Tam; public Guid Clase; public int Marcas; public IntPtr r; }
        [StructLayout(LayoutKind.Sequential)] struct Nodo { public int Tam; public Guid Clase; public int Inst; public IntPtr r; }
        [StructLayout(LayoutKind.Sequential)] struct Atributos { public int Tam; public ushort Vid, Pid, Ver; }
        [StructLayout(LayoutKind.Sequential)] struct Capacidad { public ushort Uso, Pagina, Entrada, Salida, Rasgo; [MarshalAs(UnmanagedType.ByValArray, SizeConst = 27)] public ushort[] r; }
        [StructLayout(LayoutKind.Sequential)] struct Clave { public Guid G; public int N; public Clave(string g, int n) { G = new Guid(g); N = n; } }
        [DllImport("hid")] static extern void HidD_GetHidGuid(out Guid g);
        [DllImport("hid")] static extern bool HidD_GetAttributes(SafeFileHandle h, ref Atributos a);
        [DllImport("hid")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr p);
        [DllImport("hid")] static extern bool HidD_FreePreparsedData(IntPtr p);
        [DllImport("hid")] static extern int HidP_GetCaps(IntPtr p, out Capacidad c);
        [DllImport("hid", CharSet = CharSet.Unicode)] static extern bool HidD_GetProductString(SafeFileHandle h, StringBuilder s, int n);
        [DllImport("setupapi", CharSet = CharSet.Unicode)] static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr w, int f);
        [DllImport("setupapi", CharSet = CharSet.Unicode)] static extern IntPtr SetupDiGetClassDevs(IntPtr g, IntPtr e, IntPtr w, int f);
        [DllImport("setupapi")] static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, int i, ref Interfaz o);
        [DllImport("setupapi")] static extern bool SetupDiEnumDeviceInfo(IntPtr s, int i, ref Nodo o);
        [DllImport("setupapi", CharSet = CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref Interfaz i, IntPtr d, int n, out int r, ref Nodo x);
        [DllImport("setupapi", CharSet = CharSet.Unicode)] static extern bool SetupDiGetDevicePropertyW(IntPtr s, ref Nodo d, ref Clave c, out int tipo, byte[] b, int n, out int r, int f);
        [DllImport("setupapi")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern SafeFileHandle CreateFile(string n, uint a, uint c, IntPtr s, uint m, uint f, IntPtr t);

        class Grupo { public ushort Vid, Pid; public string Id, Producto = "", Largo; public bool Mouse, Teclado, Audio, Control; }

        static readonly object turno = new object();
        static readonly Dictionary<string, Equipo> logitech = new Dictionary<string, Equipo>(); // última lectura: un mouse dormido no contesta
        static readonly Dictionary<string, DateTime> revisado = new Dictionary<string, DateTime>();

        static Guid Contenedor(IntPtr s, ref Nodo n)
        {
            var c = new Clave("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c", 2);
            var b = new byte[16]; int t, r;
            return SetupDiGetDevicePropertyW(s, ref n, ref c, out t, b, 16, out r, 0) ? new Guid(b) : Guid.Empty;
        }

        /// Dispositivos por cable o receptor. Tarda un poco: se llama fuera del hilo de la ventana.
        public static List<Equipo> Leer()
        {
            lock (turno)
            {
                var grupos = new Dictionary<string, Grupo>();
                Guid g; HidD_GetHidGuid(out g);
                var s = SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, 0x12);
                try
                {
                    for (int i = 0; ; i++)
                    {
                        var o = new Interfaz(); o.Tam = Marshal.SizeOf(o);
                        if (!SetupDiEnumDeviceInterfaces(s, IntPtr.Zero, ref g, i, ref o)) break;
                        var nodo = new Nodo(); nodo.Tam = Marshal.SizeOf(nodo);
                        int n; SetupDiGetDeviceInterfaceDetail(s, ref o, IntPtr.Zero, 0, out n, ref nodo);
                        if (n <= 0) continue;
                        var m = Marshal.AllocHGlobal(n);
                        string ruta = null;
                        try { Marshal.WriteInt32(m, 8); if (SetupDiGetDeviceInterfaceDetail(s, ref o, m, n, out n, ref nodo)) ruta = Marshal.PtrToStringUni(m + 4); }
                        finally { Marshal.FreeHGlobal(m); }
                        // Los de Bluetooth se listan aparte.
                        if (ruta == null || ruta.IndexOf("{00001124-", StringComparison.OrdinalIgnoreCase) >= 0 || ruta.IndexOf("{00001812-", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        using (var h = CreateFile(ruta, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero)) // sin permiso de lectura: no ve lo que escribes
                        {
                            if (h.IsInvalid) continue;
                            var a = new Atributos(); a.Tam = Marshal.SizeOf(a);
                            IntPtr p; Capacidad c;
                            if (!HidD_GetAttributes(h, ref a) || !HidD_GetPreparsedData(h, out p)) continue;
                            HidP_GetCaps(p, out c); HidD_FreePreparsedData(p);
                            string clave = a.Vid.ToString("X4") + ":" + a.Pid.ToString("X4") + ":" + Contenedor(s, ref nodo).ToString("N").Substring(0, 8);
                            Grupo x;
                            if (!grupos.TryGetValue(clave, out x)) grupos[clave] = x = new Grupo { Vid = a.Vid, Pid = a.Pid, Id = clave };
                            if (c.Pagina == 1) { x.Mouse |= c.Uso == 2; x.Teclado |= c.Uso == 6; x.Control |= c.Uso == 4 || c.Uso == 5; }
                            x.Audio |= c.Pagina == 0x0B;
                            if (a.Vid == 0x046D && c.Pagina >= 0xFF00 && c.Salida == 20 && c.Entrada == 20) x.Largo = ruta;
                            if (x.Producto == "") { var q = new StringBuilder(127); if (HidD_GetProductString(h, q, 254)) x.Producto = q.ToString().Trim(); }
                        }
                    }
                }
                finally { SetupDiDestroyDeviceInfoList(s); }

                var l = new List<Equipo>();
                foreach (var x in grupos.Values)
                {
                    if (!(x.Mouse || x.Teclado || x.Control || x.Audio)) continue; // luces, ventiladores y otros
                    if (x.Largo != null)
                    {
                        var suyos = Logitech(x);
                        if (suyos.Count > 0) { l.AddRange(suyos); continue; }
                        l.Add(new Equipo { Id = x.Id, Nombre = "Logitech inalámbrico", Tipo = "Receptor", Via = "Receptor USB, apagado o dormido" });
                        continue;
                    }
                    bool receptor = x.Producto == "" || x.Producto.IndexOf("receiver", StringComparison.OrdinalIgnoreCase) >= 0 || x.Producto.IndexOf("dongle", StringComparison.OrdinalIgnoreCase) >= 0;
                    // Muchos teclados y mouse se anuncian como ambas cosas: ahí no se adivina.
                    string tipo = x.Audio ? "Audio" : x.Control ? "Control" : x.Mouse && x.Teclado ? "Receptor" : x.Mouse ? "Mouse" : "Teclado";
                    if (tipo == "Receptor" && !receptor) tipo = Adivinar(x.Producto, "Teclado");
                    if (tipo == "Audio") tipo = Adivinar(x.Producto, "Audífonos");
                    l.Add(new Equipo { Id = x.Id, Nombre = receptor ? "Inalámbrico 2.4G" : x.Producto, Tipo = tipo, Via = receptor ? "Receptor USB" : "USB" });
                }
                return l;
            }
        }

        internal static string Adivinar(string nombre, string si)
        {
            string n = (nombre ?? "").ToLowerInvariant();
            Func<string, bool> hay = lista => lista.Split(' ').Any(n.Contains);
            return hay("quadcast solocast yeti snowball microphone micrófono") ? "Micrófono" : hay("keyboard teclado keys") ? "Teclado" : hay("mouse mice") ? "Mouse" : hay("controller gamepad dualsense dualshock xbox joy-con") ? "Control" : hay("headset headphone buds airpods audífono earphone") ? "Audífonos" : hay("phone iphone galaxy") ? "Teléfono" : si;
        }

        // ---------- Logitech (HID++ 2.0): nombre y batería ----------
        class Charla : IDisposable
        {
            readonly FileStream f; byte[] b; IAsyncResult leyendo;
            public int Espera = 350;
            public Charla(SafeFileHandle h) { f = new FileStream(h, FileAccess.ReadWrite, 20, true); }
            public void Dispose() { try { f.Dispose(); } catch (IOException) { } }

            public byte[] Pedir(byte equipo, byte rasgo, byte funcion, params byte[] p)
            {
                var m = new byte[20]; m[0] = 0x11; m[1] = equipo; m[2] = rasgo; m[3] = (byte)(funcion << 4 | 0x0D);
                p.CopyTo(m, 4);
                f.Write(m, 0, 20); f.Flush();
                var fin = DateTime.UtcNow.AddMilliseconds(Espera);
                while (true)
                {
                    int queda = (int)(fin - DateTime.UtcNow).TotalMilliseconds;
                    if (queda <= 0) return null;
                    if (leyendo == null) { b = new byte[20]; leyendo = f.BeginRead(b, 0, 20, null, null); }
                    if (!leyendo.AsyncWaitHandle.WaitOne(queda)) return null; // la lectura pendiente sirve para la próxima pregunta
                    var r = b; f.EndRead(leyendo); leyendo = null;
                    if (r[1] != equipo) continue;
                    if (r[2] == rasgo && r[3] == m[3]) return r;
                    if (r[2] == 0xFF && r[3] == rasgo && r[4] == m[3]) return null;
                }
            }

            public byte Rasgo(byte equipo, int id) { var r = Pedir(equipo, 0, 0, (byte)(id >> 8), (byte)id); return r == null ? (byte)0 : r[4]; }
        }

        static List<Equipo> Logitech(Grupo x)
        {
            DateTime antes;
            // Recorrer los seis lugares del receptor es lento; después de la primera vez basta con los conocidos.
            bool todos = !revisado.TryGetValue(x.Id, out antes) || (DateTime.UtcNow - antes).TotalMinutes > 2;
            try
            {
                var h = CreateFile(x.Largo, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero);
                if (!h.IsInvalid) using (var c = new Charla(h))
                {
                    bool alguno = false;
                    // Dormido no contesta la primera pregunta, pero con ella despierta: por eso se repite.
                    if (c.Rasgo(1, 0x0005) == 0) Thread.Sleep(120);
                    foreach (byte n in new byte[] { 1, 2, 3, 4, 5, 6, 0xFF })
                    {
                        string id = x.Id + ":" + n;
                        if (n == 0xFF ? alguno || !todos && !logitech.ContainsKey(id) : !todos && !logitech.ContainsKey(id)) continue;
                        c.Espera = n == 1 || logitech.ContainsKey(id) ? 350 : 120; // los lugares vacíos no contestan
                        byte nombre = c.Rasgo(n, 0x0005);
                        c.Espera = 350;
                        if (nombre == 0) continue;
                        alguno = true;
                        Equipo e;
                        if (!logitech.TryGetValue(id, out e))
                        {
                            var l = c.Pedir(n, nombre, 0); var t = c.Pedir(n, nombre, 2);
                            string s = "";
                            while (l != null && s.Length < l[4])
                            {
                                var z = c.Pedir(n, nombre, 1, (byte)s.Length);
                                if (z == null) break;
                                s += Encoding.ASCII.GetString(z, 4, Math.Min(16, l[4] - s.Length));
                            }
                            if (s == "" || t == null) continue;
                            int k = t[4];
                            logitech[id] = e = new Equipo { Id = id, Nombre = s.IndexOf("logi", StringComparison.OrdinalIgnoreCase) >= 0 ? s : "Logitech " + s, Tipo = k == 0 || k == 2 ? "Teclado" : k == 3 || k == 5 ? "Mouse" : k == 8 ? "Audífonos" : Adivinar(s, "Otro"), Via = n == 0xFF ? "USB" : "Inalámbrico" };
                        }
                        byte u; byte[] b;
                        if ((u = c.Rasgo(n, 0x1004)) != 0) { b = c.Pedir(n, u, 1); if (b != null) { e.Bateria = b[4]; e.Cargando = b[6] >= 1 && b[6] <= 3; } }
                        else if ((u = c.Rasgo(n, 0x1000)) != 0) { b = c.Pedir(n, u, 0); if (b != null) { e.Bateria = b[4]; e.Cargando = b[6] >= 1 && b[6] <= 4; } }
                    }
                    if (alguno) revisado[x.Id] = DateTime.UtcNow;
                }
            }
            catch (IOException) { } // se desconectó a mitad de la lectura
            return logitech.Values.Where(e => e.Id.StartsWith(x.Id + ":")).ToList();
        }

        // ---------- Bluetooth ----------
        const string Protocolos = "(System.Devices.Aep.ProtocolId:=\"{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}\" OR System.Devices.Aep.ProtocolId:=\"{bb7bb05e-5972-42b5-94fc-76eaa7084d49}\")";
        static readonly string[] Datos = { "System.Devices.Aep.IsConnected", "System.Devices.Aep.IsPaired", "System.Devices.Aep.ContainerId", "System.Devices.Aep.Category" };

        static object Dato(DeviceInformation d, string n) { object v; return d.Properties.TryGetValue(n, out v) ? v : null; }

        static string TipoDe(DeviceInformation d)
        {
            var c = Dato(d, "System.Devices.Aep.Category") as string[];
            string s = c == null ? "" : string.Join(" ", c).ToLowerInvariant();
            return s.Contains("mouse") ? "Mouse" : s.Contains("keyboard") ? "Teclado" : s.Contains("gaming") || s.Contains("gamepad") ? "Control" : s.Contains("headset") || s.Contains("headphone") || s.Contains("audio") ? "Audífonos" : s.Contains("phone") ? "Teléfono" : Adivinar(d.Name, "Otro");
        }

        static Equipo De(DeviceInformation d)
        {
            var c = Dato(d, "System.Devices.Aep.ContainerId");
            return new Equipo { Id = "bt:" + (c is Guid ? ((Guid)c).ToString("N") : d.Id), Nombre = d.Name, Tipo = TipoDe(d), Via = "Bluetooth", Conectado = true.Equals(Dato(d, "System.Devices.Aep.IsConnected")), Bluetooth = d };
        }

        public static async Task<bool> BluetoothEncendido()
        {
            var r = (await Radio.GetRadiosAsync().Tarea()).FirstOrDefault(x => x.Kind == RadioKind.Bluetooth);
            return r != null && r.State == RadioState.On;
        }

        /// Los ya emparejados, conectados o no.
        public static async Task<List<Equipo>> Emparejados()
        {
            var l = new List<Equipo>();
            var todos = await DeviceInformation.FindAllAsync(Protocolos + " AND System.Devices.Aep.IsPaired:=System.StructuredQueryType.Boolean#True", Datos, DeviceInformationKind.AssociationEndpoint).Tarea();
            foreach (var d in todos)
            {
                if (string.IsNullOrWhiteSpace(d.Name)) continue;
                var e = De(d); var ya = l.FirstOrDefault(x => x.Id == e.Id);
                if (ya == null) l.Add(e); else ya.Conectado |= e.Conectado; // el mismo aparato por Bluetooth clásico y LE
            }
            if (l.Any(x => x.Conectado))
            {
                var b = await Task.Run(() => Baterias());
                foreach (var e in l) { int v; if (e.Conectado && b.TryGetValue(e.Id, out v)) e.Bateria = v; }
            }
            return l;
        }

        /// La batería que Windows conoce de cada aparato Bluetooth.
        static Dictionary<string, int> Baterias()
        {
            var r = new Dictionary<string, int>();
            var s = SetupDiGetClassDevs(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 6);
            var clave = new Clave("104ea319-6ee2-4701-bd47-8ddbf425bbe5", 2);
            var n = new Nodo(); n.Tam = Marshal.SizeOf(n);
            var b = new byte[4]; int t, k;
            for (int i = 0; SetupDiEnumDeviceInfo(s, i, ref n); i++)
                if (SetupDiGetDevicePropertyW(s, ref n, ref clave, out t, b, 4, out k, 0) && k == 1 && b[0] <= 100) r["bt:" + Contenedor(s, ref n).ToString("N")] = b[0];
            SetupDiDestroyDeviceInfoList(s);
            return r;
        }

        /// Busca aparatos cercanos en modo de emparejamiento. Devuelve cómo detener la búsqueda.
        public static Action Buscar(Action<Equipo> aparece, Action<string> desaparece)
        {
            var w = DeviceInformation.CreateWatcher(Protocolos + " AND System.Devices.Aep.IsPaired:=System.StructuredQueryType.Boolean#False", Datos, DeviceInformationKind.AssociationEndpoint);
            var vistos = new Dictionary<string, DeviceInformation>();
            Action<DeviceInformation> ver = d => { if (!string.IsNullOrWhiteSpace(d.Name) && d.Pairing.CanPair) aparece(De(d)); };
            w.Added += (s, d) => { lock (vistos) vistos[d.Id] = d; ver(d); };
            w.Updated += (s, u) => { DeviceInformation d; lock (vistos) if (!vistos.TryGetValue(u.Id, out d)) return; d.Update(u); ver(d); }; // el nombre suele llegar después
            w.Removed += (s, u) => { lock (vistos) vistos.Remove(u.Id); desaparece(u.Id); };
            w.Start();
            return () => { if (w.Status == DeviceWatcherStatus.Started || w.Status == DeviceWatcherStatus.EnumerationCompleted) w.Stop(); };
        }

        /// pin(código, responder): responder es null si solo hay que escribirlo en el teclado que se conecta.
        public static async Task<bool> Conectar(Equipo e, Action<string, Action<bool>> pin)
        {
            var c = e.Bluetooth.Pairing.Custom;
            c.PairingRequested += (s, a) =>
            {
                if (a.PairingKind == DevicePairingKinds.ConfirmOnly) a.Accept(); // ya lo pidió al apretar Conectar
                else if (a.PairingKind == DevicePairingKinds.DisplayPin) { pin(a.Pin, null); a.Accept(); }
                else if (a.PairingKind == DevicePairingKinds.ConfirmPinMatch) { var espera = a.GetDeferral(); pin(a.Pin, si => { if (si) a.Accept(); espera.Complete(); }); }
            };
            var r = await c.PairAsync(DevicePairingKinds.ConfirmOnly | DevicePairingKinds.DisplayPin | DevicePairingKinds.ConfirmPinMatch).Tarea();
            return r.Status == DevicePairingResultStatus.Paired || r.Status == DevicePairingResultStatus.AlreadyPaired;
        }
    }
}
