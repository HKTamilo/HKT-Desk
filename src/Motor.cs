using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace HKTDesk
{
    public class WidgetConf
    {
        public string Tipo { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Escala { get; set; }
        public string Dato { get; set; }
        public string Estilo { get; set; }   // null es el original
    }

    public class Ajustes
    {
        public bool BarraActiva { get; set; }
        public string BarraModo { get; set; }
        public string BarraColor { get; set; }
        public int BarraOpacidad { get; set; }
        public bool BarraLinea { get; set; }
        public int BarraRadio { get; set; }
        public int BarraMargen { get; set; }
        public bool IconosElevan { get; set; }
        public bool IconosOla { get; set; }   // los vecinos también crecen
        public bool EscritorioEleva { get; set; }
        public bool Isla { get; set; }
        public bool Genio { get; set; }
        public string AccesoDe { get; set; } // programa al que apunta el acceso del menú Inicio

        /// Menú Inicio propio, y cuántas veces se abrió cada aplicación desde él.
        public bool InicioMac { get; set; }
        public Dictionary<string, int> InicioUsos { get; set; }
        public int InicioIcono { get; set; }
        public int InicioColumnas { get; set; }
        public int InicioFilas { get; set; }
        public int InicioRadio { get; set; }
        public int InicioOpacidad { get; set; }
        public string InicioTema { get; set; }   // auto, claro, oscuro o color
        public string InicioColor { get; set; }
        public bool InicioAbajo { get; set; }
        public bool InicioSinNombres { get; set; }
        public bool InicioSinUsadas { get; set; }
        public List<string> InicioFijas { get; set; }
        public List<string> InicioOcultas { get; set; }
        public Dictionary<string, string> InicioImagenes { get; set; }

        public void InicioOriginal()
        {
            InicioIcono = 52; InicioColumnas = 7; InicioFilas = 4; InicioRadio = 26; InicioOpacidad = 60;
            InicioTema = "auto"; InicioColor = "1E1E22"; InicioAbajo = InicioSinNombres = InicioSinUsadas = false;
        }

        /// Liquid Glass: reemplaza el fondo de la barra y de los widgets.
        public bool Vidrio { get; set; }

        public bool VentanasActivas { get; set; }
        public string VentanaTitulo { get; set; }
        public string VentanaTexto { get; set; }
        public string VentanaBorde { get; set; }
        public int VentanaEsquinas { get; set; }

        public string WidgetFondo { get; set; }
        public string WidgetTexto { get; set; }
        public int WidgetOpacidad { get; set; }
        public bool WidgetFijos { get; set; }
        public List<WidgetConf> Widgets { get; set; }

        /// Colores que había antes de usar los del fondo, para poder volver.
        public Dictionary<string, string> ColoresAntes { get; set; }

        public string Notas { get; set; }
        public string GitHub { get; set; }
        public bool TemaAuto { get; set; }
        public int HoraDia { get; set; }
        public int HoraNoche { get; set; }
        public List<Perfil> Perfiles { get; set; }

        public Ajustes()
        {
            BarraModo = "normal"; BarraColor = "101820"; BarraOpacidad = 60; BarraLinea = true;
            VentanaTitulo = ""; VentanaTexto = ""; VentanaBorde = "";
            WidgetFondo = "15181E"; WidgetTexto = "FFFFFF"; WidgetOpacidad = 70;
            Widgets = new List<WidgetConf>();
            Notas = ""; GitHub = ""; HoraDia = 7; HoraNoche = 20;
            Perfiles = new List<Perfil>();
            InicioUsos = new Dictionary<string, int>();
            InicioFijas = new List<string>(); InicioOcultas = new List<string>(); InicioImagenes = new Dictionary<string, string>();
            InicioOriginal();
        }
    }

    /// Valor que había antes de que HKT Desk tocara algo.
    public class Original
    {
        public string Tipo { get; set; }
        public string Ruta { get; set; }
        public string Nombre { get; set; }
        public string Valor { get; set; }
        public string Clase { get; set; }
    }

    public static class Datos
    {
        public static readonly string Base = AppDomain.CurrentDomain.BaseDirectory;
        public static readonly string Carpeta = Path.Combine(Base, "datos");
        public static readonly string Dll = Path.Combine(Base, "HKTDeskBarra3.dll");
        static string ArchAjustes { get { return Path.Combine(Carpeta, "ajustes.json"); } }
        static string ArchOriginal { get { return Path.Combine(Carpeta, "original.json"); } }
        static readonly object candado = new object();

        public static Ajustes A = new Ajustes();
        public static List<Original> Originales = new List<Original>();

        static T Leer<T>(string f) where T : new()
        {
            if (!File.Exists(f)) return new T();
            try { return new JavaScriptSerializer().Deserialize<T>(File.ReadAllText(f, Encoding.UTF8)); }
            catch (Exception)
            {
                // No se pisa un archivo dañado: puede contener los valores originales.
                File.Copy(f, f + ".dañado-" + DateTime.Now.ToString("yyyyMMddHHmmss"), true);
                return new T();
            }
        }

        static void Escribir(string f, object o)
        {
            lock (candado)
            {
                Directory.CreateDirectory(Carpeta);
                string tmp = f + ".tmp";
                File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(o), Encoding.UTF8);
                if (File.Exists(f)) File.Replace(tmp, f, null); else File.Move(tmp, f);
            }
        }

        public static void Cargar()
        {
            A = Leer<Ajustes>(ArchAjustes) ?? new Ajustes();
            if (A.Widgets == null) A.Widgets = new List<WidgetConf>();
            if (A.Perfiles == null) A.Perfiles = new List<Perfil>();
            if (A.InicioUsos == null) A.InicioUsos = new Dictionary<string, int>();
            Originales = Leer<List<Original>>(ArchOriginal) ?? new List<Original>();
        }

        public static void Guardar() { Escribir(ArchAjustes, A); }
        public static void GuardarOriginales() { lock (Originales) Escribir(ArchOriginal, Originales); }

        /// Guarda el valor previo solo la primera vez, y lo escribe a disco antes del cambio.
        public static void Recordar(string tipo, string ruta, string nombre, Func<KeyValuePair<string, string>> valor)
        {
            lock (Originales)
            {
                if (Originales.Any(o => o.Tipo == tipo && o.Ruta == ruta && o.Nombre == nombre)) return;
                var v = valor();
                Originales.Add(new Original { Tipo = tipo, Ruta = ruta, Nombre = nombre, Clase = v.Key, Valor = v.Value });
                Escribir(ArchOriginal, Originales);
            }
        }
    }

    public static class Reg
    {
        public const string Avanzado = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        public const string Tema = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        public const string Busqueda = @"Software\Microsoft\Windows\CurrentVersion\Search";
        public const string Escritorio = @"Control Panel\Desktop";
        public const string Inicio = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static int Entero(string ruta, string nombre, int defecto)
        {
            using (var k = Registry.CurrentUser.OpenSubKey(ruta))
            {
                object v = k == null ? null : k.GetValue(nombre);
                return v is int ? (int)v : defecto;
            }
        }

        public static void Poner(string ruta, string nombre, object valor, RegistryValueKind clase)
        {
            Datos.Recordar("reg", ruta, nombre, () =>
            {
                using (var k = Registry.CurrentUser.OpenSubKey(ruta))
                {
                    object v = k == null ? null : k.GetValue(nombre, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                    if (v == null) return new KeyValuePair<string, string>("", "");
                    return new KeyValuePair<string, string>(k.GetValueKind(nombre).ToString(), v.ToString());
                }
            });
            using (var k = Registry.CurrentUser.CreateSubKey(ruta)) k.SetValue(nombre, valor, clase);
        }

        public static void Restaurar(Original o)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(o.Ruta))
            {
                if (o.Clase == "") { k.DeleteValue(o.Nombre, false); return; }
                var c = (RegistryValueKind)Enum.Parse(typeof(RegistryValueKind), o.Clase);
                k.SetValue(o.Nombre, c == RegistryValueKind.DWord ? (object)int.Parse(o.Valor) : o.Valor, c);
            }
        }
    }

    public static class Sistema
    {
        [DllImport("user32", CharSet = CharSet.Unicode)]
        static extern IntPtr SendMessageTimeout(IntPtr h, uint m, IntPtr w, string l, uint f, uint ms, out IntPtr r);
        [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool SystemParametersInfo(uint a, uint b, string c, uint d);
        [DllImport("shell32")]
        static extern IntPtr SHAppBarMessage(uint m, ref AppBar d);
        [DllImport("shell32")]
        static extern void SHChangeNotify(int e, uint f, IntPtr a, IntPtr b);
        [DllImport("uxtheme", EntryPoint = "GetUserColorPreference")]
        static extern int LeerAcento(out Acento a, bool recargar);
        [DllImport("uxtheme", EntryPoint = "#122")]
        static extern int PonerAcento(ref Acento a, bool forzar);

        [StructLayout(LayoutKind.Sequential)]
        struct Acento { public uint Inicio, Color; }
        [StructLayout(LayoutKind.Sequential)]
        struct AppBar { public int Tam; public IntPtr H; public uint Msg, Borde; public int L, T, R, B; public IntPtr Param; }

        public static void Difundir(string tema)
        {
            IntPtr r;
            SendMessageTimeout(new IntPtr(0xFFFF), 0x1A, IntPtr.Zero, tema, 2, 150, out r);
        }

        public static void RefrescarIconos() { SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); }

        // ---------- tema ----------
        public static void Tema(string nombre, bool valor)
        {
            Reg.Poner(Reg.Tema, nombre, valor ? 1 : 0, RegistryValueKind.DWord);
            Difundir("ImmersiveColorSet");
        }

        public static string AcentoActual()
        {
            Acento a;
            if (LeerAcento(out a, true) < 0) return "0078D4";
            uint c = a.Color;
            return ((c & 0xFF) << 16 | (c & 0xFF00) | (c >> 16 & 0xFF)).ToString("X6");
        }

        static void EscribirAcento(string rgb)
        {
            uint c = Convert.ToUInt32(rgb, 16);
            c = 0xFF000000 | (c & 0xFF) << 16 | (c & 0xFF00) | (c >> 16 & 0xFF);
            var a = new Acento { Inicio = c, Color = c };
            int hr = PonerAcento(ref a, true);
            if (hr < 0) Marshal.ThrowExceptionForHR(hr);
            Difundir("ImmersiveColorSet");
        }

        public static void CambiarAcento(string rgb)
        {
            Datos.Recordar("acento", "", "", () => new KeyValuePair<string, string>("rgb", AcentoActual()));
            Reg.Poner(Reg.Escritorio, "AutoColorization", 0, RegistryValueKind.DWord);
            EscribirAcento(rgb);
        }

        // ---------- barra ----------
        public static void OpcionBarra(string ruta, string nombre, int valor)
        {
            Reg.Poner(ruta, nombre, valor, RegistryValueKind.DWord);
            Difundir("TraySettings");
        }

        static AppBar NuevaAppBar() { return new AppBar { Tam = Marshal.SizeOf(typeof(AppBar)) }; }

        public static bool AutoOcultar
        {
            get { var d = NuevaAppBar(); return ((long)SHAppBarMessage(4, ref d) & 1) == 1; }
        }

        static void EscribirAutoOcultar(bool v)
        {
            var d = NuevaAppBar();
            d.Param = new IntPtr(v ? 1 : 0);
            SHAppBarMessage(10, ref d);
        }

        public static void CambiarAutoOcultar(bool v)
        {
            Datos.Recordar("autoocultar", "", "", () => new KeyValuePair<string, string>("bool", AutoOcultar.ToString()));
            EscribirAutoOcultar(v);
        }

        // ---------- fondo ----------
        public static bool WallpaperEngine
        {
            get { return Process.GetProcesses().Any(p => p.ProcessName == "wallpaper32" || p.ProcessName == "wallpaper64"); }
        }

        public static void Fondo(string archivo, int estilo)
        {
            Reg.Poner(Reg.Escritorio, "WallpaperStyle", estilo.ToString(), RegistryValueKind.String);
            Reg.Poner(Reg.Escritorio, "TileWallpaper", "0", RegistryValueKind.String);
            Datos.Recordar("fondo", "", "", () =>
            {
                using (var k = Registry.CurrentUser.OpenSubKey(Reg.Escritorio))
                    return new KeyValuePair<string, string>("ruta", (string)k.GetValue("WallPaper", ""));
            });
            EscribirFondo(archivo);
        }

        static void EscribirFondo(string archivo)
        {
            if (!SystemParametersInfo(20, 0, archivo, 3)) throw new System.ComponentModel.Win32Exception();
        }

        // ---------- inicio con Windows ----------
        public static bool IniciaConWindows
        {
            get { using (var k = Registry.CurrentUser.OpenSubKey(Reg.Inicio)) return k != null && k.GetValue("HKTDesk") != null; }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(Reg.Inicio))
                    if (value) k.SetValue("HKTDesk", "\"" + System.Reflection.Assembly.GetExecutingAssembly().Location + "\" --oculto");
                    else k.DeleteValue("HKTDesk", false);
            }
        }

        // ---------- restaurar ----------
        /// Deshace todo lo registrado. Devuelve los errores; lo que falla queda guardado para reintentar.
        public static List<string> RestaurarTodo()
        {
            var errores = new List<string>();
            var lista = Datos.Originales.ToList();
            // El fondo va al final: necesita que su estilo ya esté repuesto en el registro.
            foreach (var o in lista.OrderBy(x => x.Tipo == "fondo" ? 1 : 0))
            {
                try
                {
                    switch (o.Tipo)
                    {
                        case "reg": Reg.Restaurar(o); break;
                        case "acento": EscribirAcento(o.Valor); break;
                        case "autoocultar": EscribirAutoOcultar(o.Valor == "True"); break;
                        case "fondo": EscribirFondo(o.Valor); break;
                        case "lnk": Iconos.EscribirAcceso(o.Ruta, o.Valor); break;
                        case "carpeta": Iconos.EscribirCarpeta(o.Ruta, o.Valor); break;
                        case "tamaño": Iconos.EscribirTamaño(int.Parse(o.Valor)); break;
                        case "ocultos": Iconos.Visibles = o.Valor == "True"; break;
                    }
                    lock (Datos.Originales) Datos.Originales.Remove(o);
                }
                catch (Exception e) { errores.Add(o.Tipo + " " + o.Ruta + ": " + e.Message); }
            }
            Datos.GuardarOriginales();
            Difundir("ImmersiveColorSet");
            Difundir("TraySettings");
            RefrescarIconos();
            return errores;
        }
    }

    public class IconoItem
    {
        public string Nombre { get; set; }
        public string Tipo { get; set; }   // sistema, lnk, carpeta
        public string Ruta { get; set; }
    }

    public static class Iconos
    {
        const string RutaClsid = @"Software\Microsoft\Windows\CurrentVersion\Explorer\CLSID\";

        [DllImport("user32", CharSet = CharSet.Unicode)]
        static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string t);
        [DllImport("user32")]
        static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32")]
        static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
        [DllImport("shell32", CharSet = CharSet.Unicode)]
        static extern int SHGetSetFolderCustomSettings(ref CarpetaConf c, string ruta, uint modo);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct CarpetaConf
        {
            public uint Tam, Mascara;
            public IntPtr Vid, Plantilla; public uint PlantillaN; public IntPtr PlantillaVersion;
            public IntPtr Info; public uint InfoN;
            public IntPtr Clsid; public uint Flags;
            public IntPtr Icono; public uint IconoN; public int Indice;
            public IntPtr Logo; public uint LogoN;
        }

        public static List<IconoItem> Listar()
        {
            var l = new List<IconoItem>
            {
                new IconoItem { Nombre = "Este equipo", Tipo = "sistema", Ruta = "{20D04FE0-3AEA-1069-A2D8-08002B30309D}" },
                new IconoItem { Nombre = "Papelera de reciclaje", Tipo = "sistema", Ruta = "{645FF040-5081-101B-9F08-00AA002F954E}" },
                new IconoItem { Nombre = "Carpeta de usuario", Tipo = "sistema", Ruta = "{59031A47-3F72-44A7-89C5-5595FE6B30EE}" },
                new IconoItem { Nombre = "Red", Tipo = "sistema", Ruta = "{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}" }
            };
            foreach (var d in new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory })
            {
                string c = Environment.GetFolderPath(d);
                if (!Directory.Exists(c)) continue;
                foreach (var f in Directory.GetFiles(c, "*.lnk"))
                    l.Add(new IconoItem { Nombre = Path.GetFileNameWithoutExtension(f), Tipo = "lnk", Ruta = f });
                foreach (var f in Directory.GetDirectories(c))
                    if ((File.GetAttributes(f) & FileAttributes.Hidden) == 0)
                        l.Add(new IconoItem { Nombre = Path.GetFileName(f), Tipo = "carpeta", Ruta = f });
            }
            return l;
        }

        public static void Cambiar(IconoItem i, string imagen)
        {
            string ico = Preparar(imagen);
            if (i.Tipo == "sistema")
            {
                string r = RutaClsid + i.Ruta + @"\DefaultIcon";
                Reg.Poner(r, "", ico + ",0", RegistryValueKind.String);
                if (i.Ruta.StartsWith("{645FF040"))
                {
                    Reg.Poner(r, "empty", ico + ",0", RegistryValueKind.String);
                    Reg.Poner(r, "full", ico + ",0", RegistryValueKind.String);
                }
            }
            else if (i.Tipo == "lnk")
            {
                Datos.Recordar("lnk", i.Ruta, "", () => new KeyValuePair<string, string>("icono", LeerAcceso(i.Ruta)));
                EscribirAcceso(i.Ruta, ico + ",0");
            }
            else
            {
                Datos.Recordar("carpeta", i.Ruta, "", () => new KeyValuePair<string, string>("icono", LeerCarpeta(i.Ruta)));
                EscribirCarpeta(i.Ruta, ico + ",0");
            }
            Sistema.RefrescarIconos();
        }

        static dynamic Acceso(string ruta)
        {
            dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            return sh.CreateShortcut(ruta);
        }
        /// Deja la app en el menú Inicio, para encontrarla al buscarla. Si después borras el acceso, no lo repone,
        /// salvo que el programa haya cambiado de carpeta.
        public static void RegistrarApp()
        {
            string exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
            if (exe.Equals(Datos.A.AccesoDe, StringComparison.OrdinalIgnoreCase)) return;
            dynamic a = Acceso(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "HKT Desk.lnk"));
            a.TargetPath = exe;
            a.WorkingDirectory = Path.GetDirectoryName(exe);
            a.IconLocation = exe + ",0";
            a.Description = "Personaliza la barra, los iconos y el escritorio";
            a.Save();
            Datos.A.AccesoDe = exe;
            Datos.Guardar();
        }

        static string LeerAcceso(string ruta) { return (string)Acceso(ruta).IconLocation; }
        public static void EscribirAcceso(string ruta, string icono)
        {
            if (!File.Exists(ruta)) return; // el acceso directo ya no existe
            dynamic a = Acceso(ruta);
            a.IconLocation = icono;
            try { a.Save(); }
            catch (UnauthorizedAccessException)
            {
                throw new UnauthorizedAccessException("Ese acceso directo es de todos los usuarios. Para cambiarlo, abre HKT Desk como administrador.");
            }
        }

        static string LeerCarpeta(string ruta)
        {
            var c = new CarpetaConf { Mascara = 0x10, IconoN = 1024, Icono = Marshal.AllocHGlobal(2048) };
            c.Tam = (uint)Marshal.SizeOf(typeof(CarpetaConf));
            Marshal.WriteInt16(c.Icono, 0);
            try
            {
                if (SHGetSetFolderCustomSettings(ref c, ruta, 1) < 0) return "";
                string s = Marshal.PtrToStringUni(c.Icono);
                return string.IsNullOrEmpty(s) ? "" : s + "," + c.Indice;
            }
            finally { Marshal.FreeHGlobal(c.Icono); }
        }

        public static void EscribirCarpeta(string ruta, string icono)
        {
            if (!Directory.Exists(ruta)) return;
            var c = new CarpetaConf { Mascara = 0x10 };
            c.Tam = (uint)Marshal.SizeOf(typeof(CarpetaConf));
            int coma = icono.LastIndexOf(',');
            if (coma > 0)
            {
                c.Icono = Marshal.StringToHGlobalUni(icono.Substring(0, coma));
                c.Indice = int.Parse(icono.Substring(coma + 1));
            }
            try
            {
                int hr = SHGetSetFolderCustomSettings(ref c, ruta, 2);
                if (hr < 0) Marshal.ThrowExceptionForHR(hr);
            }
            finally { Marshal.FreeHGlobal(c.Icono); }
        }

        /// Copia el .ico, o convierte una imagen a .ico con varios tamaños.
        public static string Preparar(string archivo)
        {
            string dir = Path.Combine(Datos.Carpeta, "iconos");
            Directory.CreateDirectory(dir);
            string destino = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".ico");
            if (Path.GetExtension(archivo).ToLowerInvariant() == ".ico") { File.Copy(archivo, destino); return destino; }
            int[] tam = { 256, 64, 48, 32, 16 };
            var png = new List<byte[]>();
            using (var img = Image.FromFile(archivo))
                foreach (int t in tam)
                    using (var b = new Bitmap(t, t, PixelFormat.Format32bppArgb))
                    using (var g = Graphics.FromImage(b))
                    using (var m = new MemoryStream())
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        float e = Math.Min((float)t / img.Width, (float)t / img.Height);
                        float w = img.Width * e, h = img.Height * e;
                        g.DrawImage(img, (t - w) / 2, (t - h) / 2, w, h);
                        b.Save(m, ImageFormat.Png);
                        png.Add(m.ToArray());
                    }
            using (var w = new BinaryWriter(File.Create(destino)))
            {
                w.Write((short)0); w.Write((short)1); w.Write((short)tam.Length);
                int pos = 6 + 16 * tam.Length;
                for (int k = 0; k < tam.Length; k++)
                {
                    w.Write((byte)(tam[k] == 256 ? 0 : tam[k])); w.Write((byte)(tam[k] == 256 ? 0 : tam[k]));
                    w.Write((short)0); w.Write((short)1); w.Write((short)32);
                    w.Write(png[k].Length); w.Write(pos);
                    pos += png[k].Length;
                }
                foreach (var p in png) w.Write(p);
            }
            return destino;
        }

        // ---------- iconos del escritorio ----------
        static IntPtr Vista()
        {
            IntPtr v = FindWindowEx(FindWindowEx(IntPtr.Zero, IntPtr.Zero, "Progman", null), IntPtr.Zero, "SHELLDLL_DefView", null);
            IntPtr w = IntPtr.Zero;
            while (v == IntPtr.Zero && (w = FindWindowEx(IntPtr.Zero, w, "WorkerW", null)) != IntPtr.Zero)
                v = FindWindowEx(w, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (v == IntPtr.Zero) throw new InvalidOperationException("No encuentro el escritorio.");
            return v;
        }

        public static bool Visibles
        {
            get { return IsWindowVisible(FindWindowEx(Vista(), IntPtr.Zero, "SysListView32", null)); }
            set { if (Visibles != value) SendMessage(Vista(), 0x111, new IntPtr(0x7402), IntPtr.Zero); }
        }

        public static void Mostrar(bool v)
        {
            Datos.Recordar("ocultos", "", "", () => new KeyValuePair<string, string>("bool", Visibles.ToString()));
            Visibles = v;
        }

        [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IProveedor { [PreserveSig] int QueryService(ref Guid s, ref Guid i, [MarshalAs(UnmanagedType.IUnknown)] out object o); }

        [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface INavegador
        {
            void _1(); void _2(); void _3(); void _4(); void _5(); void _6(); void _7(); void _8(); void _9(); void _10(); void _11(); void _12();
            [PreserveSig] int QueryActiveShellView([MarshalAs(UnmanagedType.IUnknown)] out object v);
        }

        [ComImport, Guid("1AF3A467-214F-4298-908E-06B03E0B39F9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IVista2
        {
            void _1(); void _2(); void _3();
            void Item(int i, out IntPtr pidl);
            void ItemCount(uint que, out int n);
            void _6(); void _7(); void _8();
            void GetItemPosition(IntPtr pidl, out System.Drawing.Point p);
            void _10();
            void _11(); void _12(); void _13(); void _14(); void _15(); void _16(); void _17(); void _18(); void _19(); void _20();
            void _21(); void _22(); void _23(); void _24(); void _25(); void _26();
            void GetItem(int i, ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object o);
            void _28(); void _29(); void _30();
            void _31(); void _32();
            [PreserveSig] int SetViewModeAndIconSize(int modo, int tam);
            [PreserveSig] int GetViewModeAndIconSize(out int modo, out int tam);
        }

        static IVista2 VistaCom()
        {
            dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            object ventanas = sh.Windows();
            var args = new object[] { 0, Type.Missing, 8, 0, 1 };
            var mod = new System.Reflection.ParameterModifier(5);
            mod[3] = true;
            object esc = ventanas.GetType().InvokeMember("FindWindowSW", System.Reflection.BindingFlags.InvokeMethod,
                null, ventanas, args, new[] { mod }, null, null);
            Guid s = new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837"), i = typeof(INavegador).GUID;
            object nav, vista;
            Marshal.ThrowExceptionForHR(((IProveedor)esc).QueryService(ref s, ref i, out nav));
            Marshal.ThrowExceptionForHR(((INavegador)nav).QueryActiveShellView(out vista));
            return (IVista2)vista;
        }

        // ---------- lectura para la animación ----------
        public class Lectura { public int Tamaño; public List<System.Drawing.Point> Puntos = new List<System.Drawing.Point>(); }

        /// La lista de iconos, o cero si están ocultos.
        public static IntPtr Lista()
        {
            IntPtr l = FindWindowEx(Vista(), IntPtr.Zero, "SysListView32", null);
            return IsWindowVisible(l) ? l : IntPtr.Zero;
        }

        [ThreadStatic] static IVista2 vista;

        public static Lectura Leer()
        {
            var r = new Lectura();
            int n, modo;
            try { vista = vista ?? VistaCom(); vista.ItemCount(2, out n); }
            catch (Exception) { vista = null; throw; }
            vista.GetViewModeAndIconSize(out modo, out r.Tamaño);
            for (int i = 0; i < n; i++)
            {
                IntPtr id;
                System.Drawing.Point p;
                vista.Item(i, out id);
                try { vista.GetItemPosition(id, out p); } finally { Marshal.FreeCoTaskMem(id); }
                p.Offset(0, 5); // la lista deja ese margen sobre el dibujo
                r.Puntos.Add(p);
            }
            return r;
        }

        [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFabricaImagen { [PreserveSig] int GetImage(System.Drawing.Size t, int flags, out IntPtr hbm); }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct InfoArchivo
        {
            public IntPtr Icono; public int Indice; public uint Atributos;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Nombre;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string Tipo;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct MapaBits { public int Tipo, Ancho, Alto, Fila; public short Planos, Bits; public IntPtr Datos; }
        [DllImport("shell32", CharSet = CharSet.Unicode)] static extern IntPtr SHGetFileInfo(IntPtr pidl, uint a, ref InfoArchivo i, int n, uint f);
        [DllImport("shell32")] static extern int SHGetImageList(int cual, ref Guid id, out IntPtr l);
        [DllImport("comctl32")] static extern IntPtr ImageList_GetIcon(IntPtr l, int i, int f);
        [DllImport("user32")] static extern bool DestroyIcon(IntPtr h);
        [DllImport("gdi32")] static extern int GetObject(IntPtr h, int n, out MapaBits b);
        [DllImport("gdi32")] static extern bool DeleteObject(IntPtr h);
        [StructLayout(LayoutKind.Sequential)]
        struct CabeceraBits { public int Tam, Ancho, Alto; public short Planos, Bits; public int Compresion, Bytes, X, Y, Usados, Importantes; }
        [DllImport("gdi32")] static extern int GetDIBits(IntPtr dc, IntPtr h, uint desde, uint filas, [Out] byte[] px, ref CabeceraBits c, uint uso);
        [DllImport("user32")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32")] static extern int ReleaseDC(IntPtr h, IntPtr dc);

        /// El icono tal como se ve en el escritorio, con su flecha de acceso directo. Con nitidez 2 sirve para agrandarlo.
        public static System.Windows.Media.Imaging.BitmapSource Dibujo(int i, int lado, int nitidez)
        {
            object o;
            int t = lado * nitidez;
            Guid g = typeof(IFabricaImagen).GUID;
            vista.GetItem(i, ref g, out o);
            IntPtr h;
            if (((IFabricaImagen)o).GetImage(new System.Drawing.Size(t, t), 0, out h) < 0) return null;
            var img = Mapa(h);
            if (img == null) return null;

            var v = new System.Windows.Media.DrawingVisual();
            using (var d = v.RenderOpen())
            {
                // Las miniaturas no siempre son cuadradas.
                d.DrawImage(img, new System.Windows.Rect((t - img.PixelWidth) / 2, (t - img.PixelHeight) / 2, img.PixelWidth, img.PixelHeight));
                var flecha = Flecha(i);
                if (flecha != null) d.DrawImage(flecha, new System.Windows.Rect(0, t - flecha.PixelHeight * nitidez, flecha.PixelWidth * nitidez, flecha.PixelHeight * nitidez));
            }
            var r = new System.Windows.Media.Imaging.RenderTargetBitmap(t, t, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            r.Render(v);
            r.Freeze();
            return r;
        }

        static System.Windows.Media.Imaging.BitmapSource Mapa(IntPtr h)
        {
            System.Windows.Media.Imaging.BitmapSource img;
            try
            {
                MapaBits b;
                GetObject(h, Marshal.SizeOf(typeof(MapaBits)), out b);
                if (b.Bits != 32 || b.Datos == IntPtr.Zero) return null;
                // Los iconos vienen de abajo hacia arriba y las miniaturas al revés: se piden siempre de arriba hacia abajo (alto negativo).
                var c = new CabeceraBits { Tam = 40, Ancho = b.Ancho, Alto = -b.Alto, Planos = 1, Bits = 32 };
                var px = new byte[b.Ancho * b.Alto * 4];
                IntPtr dc = GetDC(IntPtr.Zero);
                int filas;
                try { filas = GetDIBits(dc, h, 0, (uint)b.Alto, px, ref c, 0); } finally { ReleaseDC(IntPtr.Zero, dc); }
                if (filas == 0) return null;
                // Según el icono, el color ya viene multiplicado por la transparencia o no. Si algún color la supera, no lo está.
                bool directo = false, vacio = true;
                for (int j = 0; j < px.Length; j += 4)
                {
                    if (px[j + 3] != 0) vacio = false;
                    if (px[j] > px[j + 3] || px[j + 1] > px[j + 3] || px[j + 2] > px[j + 3]) directo = true;
                }
                var formato = vacio ? System.Windows.Media.PixelFormats.Bgr32 : directo ? System.Windows.Media.PixelFormats.Bgra32 : System.Windows.Media.PixelFormats.Pbgra32;
                img = System.Windows.Media.Imaging.BitmapSource.Create(b.Ancho, b.Alto, 96, 96, formato, null, px, b.Ancho * 4);
            }
            finally { DeleteObject(h); }
            return img;
        }

        [DllImport("shell32", CharSet = CharSet.Unicode)] static extern int SHCreateItemFromParsingName(string n, IntPtr bc, ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object o);

        /// Icono de una aplicación del menú Inicio, o null si no tiene.
        public static System.Windows.Media.Imaging.BitmapSource DeApp(string app, int t)
        {
            object o;
            Guid g = typeof(IFabricaImagen).GUID;
            if (SHCreateItemFromParsingName(@"shell:AppsFolder\" + app, IntPtr.Zero, ref g, out o) < 0) return null;
            IntPtr h;
            if (((IFabricaImagen)o).GetImage(new System.Drawing.Size(t, t), 4, out h) < 0) return null; // 4: solo el icono
            var img = Mapa(h);
            if (img != null && t > 48 && Enmarcado(img)) return DeApp(app, 48);
            if (img != null) img.Freeze();
            return img;
        }

        /// Si solo hay un icono pequeño, Windows lo centra en un marco vacío. Se nota porque alrededor del centro no hay nada.
        static bool Enmarcado(System.Windows.Media.Imaging.BitmapSource i)
        {
            var c = new System.Windows.Media.Imaging.FormatConvertedBitmap(i, System.Windows.Media.PixelFormats.Bgra32, null, 0);
            int w = c.PixelWidth, h = c.PixelHeight;
            var px = new byte[w * h * 4];
            c.CopyPixels(px, w * 4, 0);
            int a = w / 20, b = w * 3 / 10; // franja entre el marco y el centro
            for (int y = a; y < h - a; y++)
                for (int x = a; x < w - a; x++)
                    if ((x < b || x >= w - b || y < b || y >= h - b) && px[(y * w + x) * 4 + 3] > 60) return false;
            return true;
        }

        static System.Windows.Media.Imaging.BitmapSource Flecha(int i)
        {
            IntPtr id;
            vista.Item(i, out id);
            var f = new InfoArchivo();
            // 0x100 icono, 0x40 índice de superposición, 0x8 por PIDL
            try { SHGetFileInfo(id, 0, ref f, Marshal.SizeOf(typeof(InfoArchivo)), 0x100 | 0x40 | 0x8); }
            finally { Marshal.FreeCoTaskMem(id); }
            if (f.Icono != IntPtr.Zero) DestroyIcon(f.Icono);
            int capa = (int)((uint)f.Indice >> 24);
            if (capa == 0) return null;
            Guid g = typeof(IListaImagenes).GUID;
            IntPtr l;
            if (SHGetImageList(0, ref g, out l) < 0) return null;
            int n = -1;
            try { ((IListaImagenes)Marshal.GetObjectForIUnknown(l)).GetOverlayImage(capa, out n); } finally { Marshal.Release(l); }
            IntPtr h = n < 0 ? IntPtr.Zero : ImageList_GetIcon(l, n, 1);
            if (h == IntPtr.Zero) return null;
            try { return Imaging(h); } finally { DestroyIcon(h); }
        }

        static System.Windows.Media.Imaging.BitmapSource Imaging(IntPtr icono)
        {
            return System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(icono, System.Windows.Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
        }

        [ComImport, Guid("46EB5926-582E-4017-9FDF-E8998DAA0950"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IListaImagenes
        {
            void _1(); void _2(); void _3(); void _4(); void _5(); void _6(); void _7(); void _8(); void _9(); void _10();
            void _11(); void _12(); void _13(); void _14(); void _15(); void _16(); void _17(); void _18(); void _19(); void _20();
            void _21(); void _22(); void _23(); void _24(); void _25(); void _26(); void _27(); void _28();
            void GetOverlayImage(int capa, out int i);
        }

        public static int Tamaño
        {
            get { int m, t; Marshal.ThrowExceptionForHR(VistaCom().GetViewModeAndIconSize(out m, out t)); return t; }
        }
        public static void EscribirTamaño(int t) { Marshal.ThrowExceptionForHR(VistaCom().SetViewModeAndIconSize(1, t)); }
        public static void CambiarTamaño(int t)
        {
            Datos.Recordar("tamaño", "", "", () => new KeyValuePair<string, string>("px", Tamaño.ToString()));
            EscribirTamaño(t);
        }
    }

    /// Color de título, borde y esquinas de las ventanas de otros programas, vía DWM.
    public static class Ventanas
    {
        delegate void Evento(IntPtr g, uint e, IntPtr h, int obj, int hijo, uint hilo, uint t);
        delegate bool Enum(IntPtr h, IntPtr l);
        [DllImport("user32")] static extern IntPtr SetWinEventHook(uint a, uint b, IntPtr m, Evento e, uint p, uint t, uint f);
        [DllImport("user32")] static extern bool UnhookWinEvent(IntPtr g);
        [DllImport("user32")] static extern bool EnumWindows(Enum f, IntPtr l);
        [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32")] static extern IntPtr GetAncestor(IntPtr h, uint f);
        [DllImport("user32")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int n);

        static readonly Evento guardado = AlMostrar; // evita que el recolector lo libere
        static IntPtr gancho;
        public static IntPtr Propia; // la ventana de HKT Desk lleva sus propios colores

        static void AlMostrar(IntPtr g, uint e, IntPtr h, int obj, int hijo, uint hilo, uint t)
        {
            if (obj == 0 && hijo == 0 && Datos.A.VentanasActivas) Pintar(h, false);
        }

        static int Color(string rgb)
        {
            if (string.IsNullOrEmpty(rgb)) return -1; // DWMWA_COLOR_DEFAULT
            int c = Convert.ToInt32(rgb, 16);
            return (c & 0xFF) << 16 | (c & 0xFF00) | (c >> 16 & 0xFF);
        }

        static void Pintar(IntPtr h, bool original)
        {
            if (h == Propia || !IsWindowVisible(h) || GetAncestor(h, 2) != h || (GetWindowLong(h, -16) & 0xC00000) != 0xC00000) return;
            var a = Datos.A;
            int[] v = original ? new[] { 0, -1, -1, -1 }
                : new[] { a.VentanaEsquinas, Color(a.VentanaBorde), Color(a.VentanaTitulo), Color(a.VentanaTexto) };
            for (int i = 0; i < 4; i++) DwmSetWindowAttribute(h, 33 + i, ref v[i], 4);
        }

        /// Debe llamarse desde el hilo de la interfaz: el gancho necesita su cola de mensajes.
        public static void Aplicar()
        {
            bool si = Datos.A.VentanasActivas;
            if (si && gancho == IntPtr.Zero) gancho = SetWinEventHook(0x8002, 0x8002, IntPtr.Zero, guardado, 0, 0, 2);
            if (!si) Soltar();
            EnumWindows((h, l) => { Pintar(h, !si); return true; }, IntPtr.Zero);
        }

        public static void Soltar()
        {
            if (gancho != IntPtr.Zero) { UnhookWinEvent(gancho); gancho = IntPtr.Zero; }
        }
    }
}
