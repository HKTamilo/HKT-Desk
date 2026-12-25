using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Foundation;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace HKTDesk
{
    static class Asincrono
    {
        /// Permite usar await con las operaciones de WinRT sin depender de los ensamblados puente.
        public static Task<T> Tarea<T>(this IAsyncOperation<T> op)
        {
            var t = new TaskCompletionSource<T>();
            op.Completed = (o, estado) =>
            {
                if (estado == AsyncStatus.Completed) t.TrySetResult(o.GetResults());
                else if (estado == AsyncStatus.Canceled) t.TrySetCanceled();
                else t.TrySetException(o.ErrorCode ?? new InvalidOperationException());
            };
            return t.Task;
        }
    }

    /// Lo que suena en cualquier programa que use los controles multimedia de Windows.
    public class Musica
    {
        GlobalSystemMediaTransportControlsSessionManager gestor;
        GlobalSystemMediaTransportControlsSession sesion;

        public const string IconoPlay = "M3,1 L15,8 L3,15 Z", IconoPausa = "M3,1 H6.5 V15 H3 Z M9.5,1 H13 V15 H9.5 Z";
        static readonly System.Windows.Media.Geometry play = System.Windows.Media.Geometry.Parse(IconoPlay), pausa = System.Windows.Media.Geometry.Parse(IconoPausa);
        /// El botón que corresponde: pausa si está sonando.
        public static System.Windows.Media.Geometry Icono(bool sonando) { return sonando ? pausa : play; }

        public string Titulo = "", Artista = "";
        public bool Sonando, HaySesion;
        public BitmapSource Caratula;
        public bool Azar, PuedeAzar, PuedeRepetir;
        public int Repite; // 0 no, 1 la canción, 2 la lista
        public double Duracion;
        string vista;
        double desde; DateTime medido; TimeSpan cruda; DateTimeOffset sello;

        /// Segundos que van de la canción. Los programas avisan de vez en cuando; entremedio se calcula.
        public double Posicion { get { double s = Sonando ? desde + (DateTime.UtcNow - medido).TotalSeconds : desde; return Duracion > 0 ? Math.Min(Duracion, s) : s; } }
        int intentos;

        /// Devuelve true si cambió la canción o su carátula.
        public async Task<bool> Actualizar()
        {
            if (gestor == null) gestor = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().Tarea();
            sesion = gestor.GetCurrentSession();
            HaySesion = sesion != null;
            if (sesion == null)
            {
                bool habia = vista != null;
                vista = null; Titulo = Artista = ""; Caratula = null; Sonando = false; Duracion = desde = 0;
                return habia;
            }
            double iba = Posicion;
            var info = sesion.GetPlaybackInfo();
            Sonando = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            Azar = info.IsShuffleActive == true; PuedeAzar = info.Controls.IsShuffleEnabled; PuedeRepetir = info.Controls.IsRepeatEnabled;
            Repite = info.AutoRepeatMode == null ? 0 : (int)info.AutoRepeatMode.Value;
            var p = await sesion.TryGetMediaPropertiesAsync().Tarea();
            string clave = sesion.SourceAppUserModelId + "|" + p.Title + "|" + p.Artist;
            bool nueva = clave != vista;
            var l = sesion.GetTimelineProperties();
            Duracion = (l.EndTime - l.StartTime).TotalSeconds;
            if (l.Position != cruda || l.LastUpdatedTime != sello)
            {
                cruda = l.Position; sello = l.LastUpdatedTime;
                double edad = (DateTimeOffset.UtcNow - sello).TotalSeconds;
                desde = (cruda - l.StartTime).TotalSeconds + (Sonando && edad > 0 && edad < 3600 ? edad : 0);
            }
            else desde = nueva ? 0 : iba;
            medido = DateTime.UtcNow;
            if (nueva) { vista = clave; Titulo = p.Title; Artista = p.Artist; Caratula = null; intentos = 0; }
            // La carátula suele llegar un poco después que el título.
            if (Caratula == null && p.Thumbnail != null && intentos++ < 8)
            {
                Caratula = await Leer(p.Thumbnail);
                if (Caratula != null) return true;
            }
            return nueva;
        }

        static async Task<BitmapSource> Leer(IRandomAccessStreamReference r)
        {
            try
            {
                byte[] datos;
                using (var s = await r.OpenReadAsync().Tarea())
                using (var l = new DataReader(s.GetInputStreamAt(0)))
                {
                    if (s.Size == 0 || s.Size > 20000000) return null;
                    datos = new byte[await l.LoadAsync((uint)s.Size).Tarea()];
                    l.ReadBytes(datos);
                }
                using (var m = new MemoryStream(datos))
                {
                    var b = new BitmapImage();
                    b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.StreamSource = m; b.EndInit();
                    b.Freeze();
                    return b;
                }
            }
            catch (Exception) { return null; } // la canción cambió mientras se leía
        }

        /// Color más vivo de la carátula, aclarado hasta que se lea sobre el fondo oscuro.
        public static Color Dominante(BitmapSource b)
        {
            var chico = new FormatConvertedBitmap(new TransformedBitmap(b, new ScaleTransform(24.0 / b.PixelWidth, 24.0 / b.PixelHeight)), PixelFormats.Bgr32, null, 0);
            int w = chico.PixelWidth, n = chico.PixelHeight;
            var px = new byte[w * n * 4];
            chico.CopyPixels(px, w * 4, 0);
            double sr = 0, sg = 0, sb = 0, peso = 0;
            for (int i = 0; i < px.Length; i += 4)
            {
                double max = Math.Max(px[i], Math.Max(px[i + 1], px[i + 2])), min = Math.Min(px[i], Math.Min(px[i + 1], px[i + 2]));
                double p = Math.Pow((max - min) / 255, 2) * max / 255 + 0.0005;
                sb += px[i] * p; sg += px[i + 1] * p; sr += px[i + 2] * p; peso += p;
            }
            double r = sr / peso, g = sg / peso, z = sb / peso;
            double luz = (0.299 * r + 0.587 * g + 0.114 * z) / 255;
            double k = luz < 0.62 ? (0.62 - luz) / (1 - luz) : 0;
            return Color.FromRgb((byte)(r + (255 - r) * k), (byte)(g + (255 - g) * k), (byte)(z + (255 - z) * k));
        }

        public async Task Alternar() { if (sesion != null) await sesion.TryTogglePlayPauseAsync().Tarea(); }
        public async Task Mezclar() { if (sesion != null) await sesion.TryChangeShuffleActiveAsync(!Azar).Tarea(); }
        public async Task Repetir() { if (sesion != null) await sesion.TryChangeAutoRepeatModeAsync((Windows.Media.MediaPlaybackAutoRepeatMode)(Repite == 0 ? 2 : Repite == 2 ? 1 : 0)).Tarea(); }
        public async Task Saltar(double s) { if (sesion != null && await sesion.TryChangePlaybackPositionAsync((long)(s * 1e7)).Tarea()) { desde = s; medido = DateTime.UtcNow; } }
        public async Task Siguiente() { if (sesion != null) await sesion.TrySkipNextAsync().Tarea(); }
        public async Task Anterior() { if (sesion != null) await sesion.TrySkipPreviousAsync().Tarea(); }
    }
}
