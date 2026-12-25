using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HKTDesk
{
    /// Aplicaciones del Inicio con sus iconos ya achicados. Las reúne un proceso aparte que se cierra al terminar:
    /// pedirle iconos a Windows deja unos 30 MB de sus componentes cargados mientras el programa siga abierto.
    static class Catalogo
    {
        public class Ficha { public string Nombre, Id; public byte[] Png = new byte[0]; }

        const int Marca = 0x314B5448;
        static string Archivo { get { return Path.Combine(Datos.Carpeta, "inicio.dat"); } }

        /// Lo guardado, o null si no hay o es para otro tamaño de icono.
        public static List<Ficha> Leer(int lado)
        {
            try
            {
                using (var r = new BinaryReader(new FileStream(Archivo, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)))
                {
                    if (r.ReadInt32() != Marca || r.ReadInt32() != lado) return null;
                    var l = new List<Ficha>();
                    for (int n = r.ReadInt32(); n > 0; n--) l.Add(new Ficha { Nombre = r.ReadString(), Id = r.ReadString(), Png = r.ReadBytes(r.ReadInt32()) });
                    return l;
                }
            }
            catch (IOException) { return null; } // todavía no existe o quedó a medias
            catch (UnauthorizedAccessException) { return null; }
        }

        /// Escribe aparte y cambia al final: nadie lee un archivo a medias. Devuelve si cambió algo.
        static bool Escribir(int lado, List<Ficha> l)
        {
            var m = new MemoryStream();
            var w = new BinaryWriter(m);
            w.Write(Marca); w.Write(lado); w.Write(l.Count);
            foreach (var f in l) { w.Write(f.Nombre); w.Write(f.Id); w.Write(f.Png.Length); w.Write(f.Png); }
            var datos = m.ToArray();
            if (File.Exists(Archivo) && File.ReadAllBytes(Archivo).SequenceEqual(datos)) return false;
            Directory.CreateDirectory(Datos.Carpeta);
            string nuevo = Archivo + ".nuevo";
            File.WriteAllBytes(nuevo, datos);
            if (File.Exists(Archivo)) File.Replace(nuevo, Archivo, null); else File.Move(nuevo, Archivo);
            return true;
        }

        public static List<Ficha> Reunir(int lado, List<Ficha> previas, Action<List<Ficha>> nombres)
        {
            var l = new List<Ficha>();
            dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            foreach (dynamic i in sh.NameSpace("shell:AppsFolder").Items()) l.Add(new Ficha { Nombre = i.Name, Id = i.Path });
            l = l.OrderBy(x => x.Nombre, StringComparer.CurrentCultureIgnoreCase).ToList();
            if (nombres != null) nombres(l);
            var antes = previas.GroupBy(x => x.Id + "|" + x.Nombre).ToDictionary(x => x.Key, x => x.First().Png);
            string yo = System.Reflection.Assembly.GetExecutingAssembly().Location;
            foreach (var x in l)
            {
                byte[] ya;
                if (antes.TryGetValue(x.Id + "|" + x.Nombre, out ya) && ya.Length > 0) { x.Png = ya; continue; }
                var b = Achicar(x.Id.Equals(yo, StringComparison.OrdinalIgnoreCase) ? Principal.IconoApp() as BitmapSource : Iconos.DeApp(x.Id, 256), lado);
                if (b == null) continue;
                var c = new PngBitmapEncoder();
                c.Frames.Add(BitmapFrame.Create(b));
                using (var m = new MemoryStream()) { c.Save(m); x.Png = m.ToArray(); }
            }
            return l;
        }

        /// Lo que hace el proceso aparte: 0 si todo sigue igual, 1 si cambió, 2 si falló.
        public static int Crear(int lado, bool todo)
        {
            try
            {
                Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal;
                var previas = Leer(lado);
                // La primera vez los iconos tardan unos segundos: los nombres van antes.
                Action<List<Ficha>> nombres = null;
                if (previas == null) nombres = l => Escribir(lado, l);
                return Escribir(lado, Reunir(lado, todo || previas == null ? new List<Ficha>() : previas, nombres)) || previas == null ? 1 : 0;
            }
            catch (Exception) { return 2; }
        }

        /// Lanza el proceso y lo espera. avance se llama cada tanto mientras trabaja.
        public static int Actualizar(int lado, bool todo, Action avance)
        {
            try
            {
                using (var p = Process.Start(new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location, "--catalogo " + lado + (todo ? " todo" : "")) { UseShellExecute = false, CreateNoWindow = true }))
                {
                    for (int i = 0; i < 240; i++) { if (p.WaitForExit(250)) return p.ExitCode; avance(); }
                    p.Kill();
                }
            }
            catch (System.ComponentModel.Win32Exception) { } // un antivirus no lo dejó partir
            catch (InvalidOperationException) { } // terminó justo antes de cerrarlo
            return 2;
        }

        /// El dibujo grande llevado una sola vez al doble del tamaño en que se ve: nítido, también al crecer.
        public static BitmapSource Achicar(BitmapSource i, int lado)
        {
            if (i == null) return null;
            double e = Math.Min((double)lado / i.PixelWidth, (double)lado / i.PixelHeight), w = i.PixelWidth * e, h = i.PixelHeight * e;
            var v = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality);
            using (var d = v.RenderOpen()) d.DrawImage(i, new System.Windows.Rect((lado - w) / 2, (lado - h) / 2, w, h));
            var r = new RenderTargetBitmap(lado, lado, 96, 96, PixelFormats.Pbgra32);
            r.Render(v);
            r.Freeze();
            return r;
        }
    }

    static class Sobrante
    {
        /// Devuelve a Windows lo que quedó libre después de algo pesado, como el efecto genio.
        public static void Soltar()
        {
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect();
        }
    }
}
