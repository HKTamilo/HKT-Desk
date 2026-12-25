using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using WF = System.Windows.Forms;

[assembly: AssemblyTitle("HKT Desk")]
[assembly: AssemblyVersion("1.13.0.0")]

namespace HKTDesk
{
    static class Programa
    {
        [DllImport("user32")] static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main(string[] args)
        {
            if (args.Length > 1 && args[0] == "--catalogo") { SetProcessDPIAware(); Environment.Exit(Catalogo.Crear(int.Parse(args[1]), args.Contains("todo"))); }
            bool nuevo;
            using (var m = new Mutex(true, "HKTDesk.Unico", out nuevo))
            using (var abrir = new EventWaitHandle(false, EventResetMode.AutoReset, "HKTDesk.Abrir"))
            {
                if (!nuevo) { abrir.Set(); return; }
                SetProcessDPIAware();
                Datos.Cargar();
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                var v = new Principal();
                app.DispatcherUnhandledException += (s, e) => { v.Aviso(e.Exception.Message, true); e.Handled = true; };
                v.Iniciar(args.Contains("--oculto"));
                ThreadPool.RegisterWaitForSingleObject(abrir, (o, t) => app.Dispatcher.BeginInvoke(new Action(v.Mostrar)), null, -1, false);
                app.Run();
                GC.KeepAlive(m);
            }
        }
    }

    partial class Principal : Window
    {
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string s);
        [DllImport("user32")] static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint tecla);
        [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int n);

        readonly Ajustes a = Datos.A;
        readonly Dictionary<string, DispatcherTimer> cola = new Dictionary<string, DispatcherTimer>();
        readonly object enSerie = new object();
        WF.NotifyIcon bandeja;
        uint barraCreada;
        readonly DispatcherTimer horario = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        bool? deDia;
        bool saliendo, avisado;

        public static Principal Actual;

        public Principal()
        {
            Actual = this;
            Title = "HKT Desk"; Width = 940; Height = 690; MinWidth = 910; MinHeight = 520;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Brushes.Transparent;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"); FontSize = 13.5;
            UseLayoutRounding = true;
            System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome { CaptionHeight = 50, GlassFrameThickness = new Thickness(-1), ResizeBorderThickness = new Thickness(6), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false });
            SourceInitialized += delegate { HwndSource.FromHwnd(new WindowInteropHelper(this).Handle).AddHook(Botones); }; // después de WindowChrome: responde primero el último en llegar
            finAviso.Tick += delegate { finAviso.Stop(); pildora.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, TimeSpan.FromMilliseconds(Widget.Animar ? 260 : 1))); };
            StateChanged += delegate { Encajar(); };
            Icon = IconoApp(); // propio: el que entrega Windows puede ser el de una versión anterior
            Armar();

            Widget.Cambio += delegate { if (actual == 6) Ir(6); };
            Closing += (s, e) =>
            {
                if (saliendo) return;
                e.Cancel = true; Hide();
                if (!avisado) { avisado = true; bandeja.ShowBalloonTip(4000, "HKT Desk sigue abierto", "Está junto al reloj. Desde ahí puedes salir.", WF.ToolTipIcon.None); }
            };
        }

        public void Iniciar(bool oculto)
        {
            barraCreada = RegisterWindowMessage("TaskbarCreated");
            IntPtr h = new WindowInteropHelper(this).EnsureHandle();
            HwndSource.FromHwnd(h).AddHook(Proc);
            Ventanas.Propia = h;
            Fondo();
            SystemEvents.UserPreferenceChanged += delegate { Dispatcher.BeginInvoke(new Action(() => { Vestir(); if (Explorador.Activo) Explorador.Aplicar(); })); };

            bandeja = new WF.NotifyIcon { Text = "HKT Desk", Icon = System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location), Visible = true };
            bandeja.DoubleClick += delegate { Mostrar(); };
            bandeja.ContextMenuStrip = new WF.ContextMenuStrip();
            bandeja.ContextMenuStrip.Items.Add("Abrir", null, delegate { Mostrar(); });
            bandeja.ContextMenuStrip.Items.Add("Salir", null, delegate { Salir(); });

            Ir(0);
            if (a.BarraActiva) AplicarBarra();
            if (a.VentanasActivas) Ventanas.Aplicar();
            Explorador.Aplicar();
            VidrioBarra.Actualizar();
            Widget.AbrirGuardados();
            Inicio.Activar(a.InicioMac);
            Isla.Activar(a.Isla); Conexiones.Activar(a.Esquina);
            Genio.Activar(a.Genio);
            for (int i = 0; i < Perfiles.Maximo; i++) RegisterHotKey(h, 100 + i, 0x4003, (uint)('1' + i)); // Ctrl+Alt+1 a 9
            horario.Tick += delegate { RevisarHorario(); };
            horario.Start();
            RevisarHorario();
            Hacer("acceso", () => { Iconos.RegistrarApp(); return null; });
            if (!oculto) Mostrar();
        }

        public void Mostrar()
        {
            Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
        }

        void Salir()
        {
            saliendo = true;
            Datos.Guardar();
            Ventanas.Soltar(); Explorador.Cerrar();
            VidrioBarra.Cerrar();
            Inicio.Activar(false);
            Isla.Activar(false); Conexiones.Activar(false);
            Genio.Activar(false);
            foreach (var w in Widget.Abiertos.ToList()) w.Close();
            bandeja.Dispose();
            Application.Current.Shutdown();
        }

        IntPtr Proc(IntPtr h, int m, IntPtr w, IntPtr l, ref bool listo)
        {
            if (m == 0x312 && w.ToInt32() >= 100 && w.ToInt32() - 100 < a.Perfiles.Count) UsarPerfil(a.Perfiles[w.ToInt32() - 100]);
            // Explorer se reinició y perdió el módulo: se vuelve a cargar cuando la barra esté lista.
            if ((uint)m == barraCreada && barraCreada != 0)
            {
                var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                t.Tick += delegate { t.Stop(); if (a.BarraActiva) AplicarBarra(); Explorador.Aplicar(); };
                t.Start();
            }
            return IntPtr.Zero;
        }

        /// Agrupa cambios seguidos (por ejemplo, de un deslizador) y los aplica fuera del hilo de la interfaz.
        void Hacer(string clave, Func<string> f)
        {
            DispatcherTimer t;
            if (cola.TryGetValue(clave, out t)) t.Stop();
            t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(130) };
            cola[clave] = t;
            t.Tick += delegate
            {
                t.Stop();
                var hilo = new Thread(() =>
                {
                    string s; bool mal = false;
                    try { lock (enSerie) s = f(); }
                    catch (Exception e) { s = (e.InnerException ?? e).Message; mal = true; }
                    Dispatcher.BeginInvoke(new Action(() => { if (s != null) Aviso(s, mal); }));
                });
                hilo.SetApartmentState(ApartmentState.STA); // lo exige el COM del escritorio
                hilo.IsBackground = true;
                hilo.Start();
            };
            t.Start();
        }

        internal static string Archivo(string filtro)
        {
            var d = new OpenFileDialog { Filter = filtro };
            return d.ShowDialog() == true ? d.FileName : null;
        }

        // ---------- páginas ----------
        void AplicarBarra() { AplicarBarra(false); }

        void AplicarBarra(bool suave)
        {
            a.BarraActiva = a.Vidrio || a.IconosElevan || a.BarraModo != "normal" || !a.BarraLinea || a.BarraRadio > 0 || a.BarraMargen > 0;
            Datos.Guardar();
            string argb = (a.BarraOpacidad * 255 / 100).ToString("X2") + a.BarraColor, modo = a.Vidrio ? "vidrio" : a.BarraModo;
            bool linea = a.BarraLinea; int radio = a.Vidrio ? Math.Min(a.BarraRadio, Vidrio.Radio) : a.BarraRadio, margen = a.BarraMargen;
            int iconos = !a.IconosElevan ? 0 : a.IconosOla ? 2 : 1;
            Hacer("barra", () =>
            {
                Barra.Iconos = iconos;
                int n = suave && Widget.Animar ? Barra.Transicion(Datos.Dll, modo, argb, linea, radio, margen) : Barra.Aplicar(Datos.Dll, modo, argb, linea, radio, margen);
                return "Barra de tareas actualizada en " + n + (n == 1 ? " monitor" : " monitores");
            });
        }

        UIElement PaginaEstilos()
        {
            var p = Pagina("Cambia varias cosas de una vez. Después puedes ajustar cada una en su apartado.");
            var tarjetas = new WrapPanel { Width = 632, Margin = new Thickness(0, 0, -12, 8), HorizontalAlignment = HorizontalAlignment.Left };
            foreach (var e in Estilo.Todos) tarjetas.Children.Add(Tarjeta(e));
            p.Children.Add(tarjetas);
            Grupo(p, "Se suman a cualquier estilo");
            Fila(p, "Liquid Glass", "Vidrio con desenfoque y brillo en los bordes, para la barra de tareas y los widgets.", Interruptor(a.Vidrio, CambiarVidrio));
            Fila(p, "Colores de tu fondo", "Saca la paleta de lo que se ve en el escritorio y la usa en la barra, los widgets, el Inicio y el énfasis.", Boton("Aplicar", ColoresDelFondo));
            if (a.ColoresAntes != null) Fila(p, "Mis colores de antes", null, Boton("Volver", ColoresDeAntes));
            return p;
        }

        void CambiarVidrio(bool si)
        {
            a.Vidrio = si;
            AplicarBarra();
            VidrioBarra.Actualizar();
            Widget.Repintar();
        }

        void AplicarEstilo(Estilo e)
        {
            bool claro = e.Oscuro == null && Reg.Entero(Reg.Tema, "SystemUsesLightTheme", 1) == 1;
            bool suave = !a.Vidrio;
            a.BarraModo = e.BarraModo; a.BarraColor = claro ? "F5F5F7" : e.BarraColor; a.BarraOpacidad = claro ? 70 : e.BarraOpacidad;
            a.BarraLinea = e.BarraLinea; a.BarraRadio = e.BarraRadio;
            a.BarraMargen = e.Dock ? (int)Math.Min(600, SystemParameters.PrimaryScreenWidth * 0.28) : 0;
            a.VentanaTitulo = e.Titulo; a.VentanaTexto = e.TextoTitulo; a.VentanaBorde = e.Borde; a.VentanaEsquinas = e.Esquinas;
            if (e.Vidrio != null) a.Vidrio = e.Vidrio.Value;
            if (e.WidgetFondo != null) { a.WidgetFondo = e.WidgetFondo; a.WidgetTexto = e.WidgetTexto; a.WidgetOpacidad = e.WidgetOpacidad; }
            if (e.Oscuro != null) a.TemaAuto = false; // si no, la hora desharía el tema del estilo
            AplicarVentanas();
            VidrioBarra.Actualizar();
            Widget.Repintar();
            AplicarBarra(suave);
            Hacer("estilo", () =>
            {
                if (e.Oscuro != null)
                {
                    int v = e.Oscuro.Value ? 0 : 1;
                    if (Reg.Entero(Reg.Tema, "SystemUsesLightTheme", 1) != v) Sistema.Tema("SystemUsesLightTheme", v == 1);
                    if (Reg.Entero(Reg.Tema, "AppsUseLightTheme", 1) != v) Sistema.Tema("AppsUseLightTheme", v == 1);
                }
                Sistema.OpcionBarra(Reg.Avanzado, "TaskbarAl", e.Izquierda ? 0 : 1);
                Sistema.OpcionBarra(Reg.Busqueda, "SearchboxTaskbarMode", 0);
                Sistema.OpcionBarra(Reg.Avanzado, "ShowTaskViewButton", 0);
                Sistema.CambiarAcento(e.Acento);
                return "Estilo " + e.Nombre + " aplicado";
            });
            Ir(actual);
        }

        /// Pinta barra, widgets, Inicio y énfasis con la paleta del fondo. Guarda los colores de antes.
        public void ColoresDelFondo()
        {
            Aviso("Leyendo los colores del fondo…", false);
            Task.Factory.StartNew(() => HKTDesk.Paleta.DelFondo()).ContinueWith(t =>
            {
                if (t.IsFaulted) { Aviso(t.Exception.InnerException.Message, true); return; }
                var p = t.Result;
                bool claro = Reg.Entero(Reg.Tema, "SystemUsesLightTheme", 1) == 1;
                if (a.ColoresAntes == null)
                    a.ColoresAntes = new Dictionary<string, string> {
                        { "acento", Sistema.AcentoActual() }, { "modo", a.BarraModo }, { "barra", a.BarraColor }, { "opacidad", a.BarraOpacidad.ToString() },
                        { "fondo", a.WidgetFondo }, { "texto", a.WidgetTexto }, { "tema", a.InicioTema }, { "inicio", a.InicioColor } };
                string f = claro ? p.Claro : p.Oscuro;
                if (a.BarraModo == "normal") a.BarraOpacidad = 70;
                if (a.BarraModo != "transparente") a.BarraModo = "color";
                a.BarraColor = a.WidgetFondo = a.InicioColor = f; a.InicioTema = "color";
                a.WidgetTexto = claro ? p.TextoClaro : p.TextoOscuro;
                Pintar(p.Acento, "Colores del fondo aplicados");
            }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        void ColoresDeAntes()
        {
            var c = a.ColoresAntes;
            a.BarraModo = c["modo"]; a.BarraColor = c["barra"]; a.BarraOpacidad = int.Parse(c["opacidad"]);
            a.WidgetFondo = c["fondo"]; a.WidgetTexto = c["texto"]; a.InicioTema = c["tema"]; a.InicioColor = c["inicio"];
            a.ColoresAntes = null;
            Pintar(c["acento"], "Volvieron tus colores");
        }

        void Pintar(string acento, string mensaje)
        {
            Widget.Repintar();
            AplicarBarra(!a.Vidrio);
            Hacer("ace", () => { Sistema.CambiarAcento(acento); return mensaje; });
            Ir(actual);
        }

        UIElement Tarjeta(Estilo e)
        {
            var s = new StackPanel();
            s.Children.Add(e.VistaPrevia(280, 140));
            s.Children.Add(new TextBlock { Text = e.Nombre, FontWeight = FontWeights.SemiBold, Margin = new Thickness(4, 9, 0, 1) });
            s.Children.Add(new TextBlock { Text = e.Detalle, FontSize = 12, LineHeight = 16, Height = 32, Foreground = Pincel("Tenue"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 0, 4, 2) });
            var b = new Button { Content = s, Style = (Style)Resources["Tarjeta"], Width = 304, Margin = new Thickness(0, 0, 12, 12) };
            bool puesto = a.BarraModo == e.BarraModo && a.BarraRadio == e.BarraRadio && a.BarraLinea == e.BarraLinea && a.VentanaTitulo == e.Titulo && a.VentanaBorde == e.Borde && a.VentanaEsquinas == e.Esquinas;
            if (puesto) b.BorderBrush = Pincel("Acento");
            System.Windows.Automation.AutomationProperties.SetName(b, "Aplicar " + e.Nombre + (puesto ? ", en uso" : ""));
            b.Click += delegate { AplicarEstilo(e); };
            return b;
        }

        UIElement PaginaBarra()
        {
            var p = Pagina("Fondo, forma y botones de la barra en todos los monitores.");
            string[] modos = { "normal", "transparente", "color" };
            Grupo(p, "Aspecto");
            Fila(p, "Fondo", null, Lista(new[] { "Original de Windows", "Transparente", "Color propio", "Liquid Glass" }, a.Vidrio ? 3 : Math.Max(0, Array.IndexOf(modos, a.BarraModo)), i => { if (i < 3) a.BarraModo = modos[i]; CambiarVidrio(i == 3); Ir(1); }));
            if (a.BarraModo == "transparente" && Reg.Entero(Reg.Tema, "SystemUsesLightTheme", 1) == 1)
                Fila(p, "¿Se lee mal la hora?", "Con el tema claro las letras son negras. El tema oscuro las pone blancas.",
                    Boton("Usar letras blancas", () => { Hacer("sis", () => { Sistema.Tema("SystemUsesLightTheme", false); return "Barra en tema oscuro"; }); }));
            if (a.BarraModo == "color" && !a.Vidrio)
            {
                FilaColor(p, "Color", a.BarraColor, false, c => { a.BarraColor = c; AplicarBarra(); });
                Fila(p, "Opacidad", null, Deslizador(0, 100, a.BarraOpacidad, " %", v => { a.BarraOpacidad = v; AplicarBarra(); }));
            }
            Fila(p, "Línea superior", null, Interruptor(a.BarraLinea, v => { a.BarraLinea = v; AplicarBarra(); }));
            Fila(p, "Esquinas redondeadas", a.Vidrio ? "Con Liquid Glass llegan hasta 8 px." : null, Deslizador(0, 24, a.BarraRadio, " px", v => { a.BarraRadio = v; AplicarBarra(); }));
            Fila(p, "Margen a los lados", "Con esquinas redondeadas, la barra parece flotar.", Deslizador(0, 600, a.BarraMargen, " px", v => { a.BarraMargen = v; AplicarBarra(); }));
            Grupo(p, "Iconos y botones");
            Fila(p, "Iconos al pasar el mouse", "Con la ola también crecen los de al lado, como en el dock de Mac.", Lista(new[] { "Sin animación", "Se eleva uno", "Ola" }, !a.IconosElevan ? 0 : a.IconosOla ? 2 : 1, i => { a.IconosElevan = i > 0; a.IconosOla = i == 2; AplicarBarra(); }));
            Fila(p, "Posición de los iconos", null, Lista(new[] { "Izquierda", "Centro" }, Reg.Entero(Reg.Avanzado, "TaskbarAl", 1),
                i => Hacer("al", () => { Sistema.OpcionBarra(Reg.Avanzado, "TaskbarAl", i); return "Posición cambiada"; })));
            int b = Reg.Entero(Reg.Busqueda, "SearchboxTaskbarMode", 2);
            Fila(p, "Búsqueda", null, Lista(new[] { "Oculta", "Solo icono", "Cuadro", "Icono y texto" }, b >= 0 && b < 4 ? b : 2,
                i => Hacer("bus", () => { Sistema.OpcionBarra(Reg.Busqueda, "SearchboxTaskbarMode", i); return "Búsqueda cambiada"; })));
            Fila(p, "Botón Vista de tareas", null, Interruptor(Reg.Entero(Reg.Avanzado, "ShowTaskViewButton", 1) == 1,
                v => Hacer("vt", () => { Sistema.OpcionBarra(Reg.Avanzado, "ShowTaskViewButton", v ? 1 : 0); return "Botón cambiado"; })));
            Grupo(p, null);
            Fila(p, "Ocultar automáticamente", null, Interruptor(Sistema.AutoOcultar, v => Hacer("ao", () => { Sistema.CambiarAutoOcultar(v); return v ? "La barra se ocultará sola" : "La barra queda siempre visible"; })));
            return p;
        }

        UIElement PaginaInicio()
        {
            var p = Pagina("Un panel limpio, estilo Mac, con buscador y tus aplicaciones. Se abre con la tecla Windows o el botón Inicio; Ctrl + Esc abre el de Windows. Con clic derecho en una aplicación la fijas, la ocultas o le cambias el icono.");
            Fila(p, "Inicio estilo Mac", null, Interruptor(a.InicioMac, v => { a.InicioMac = v; Datos.Guardar(); Inicio.Activar(v); Ir(8); Aviso(v ? "Pulsa la tecla Windows para abrirlo" : "Vuelve el Inicio de Windows", false); }));
            if (!a.InicioMac) return p;
            Action<Action> cambio = f => { f(); Hacer("inicioMac", () => { Datos.Guardar(); return "Listo. Se verá la próxima vez que lo abras."; }); };
            Fila(p, "Ver cómo queda", null, Boton("Abrir panel", Inicio.Ver));
            string[] temas = { "auto", "claro", "oscuro", "color" };
            Grupo(p, "Aspecto");
            Fila(p, "Color de fondo", null, Lista(new[] { "Como Windows", "Claro", "Oscuro", "Color propio" }, Math.Max(0, Array.IndexOf(temas, a.InicioTema)), i => { cambio(() => a.InicioTema = temas[i]); Ir(8); }));
            if (a.InicioTema == "color") FilaColor(p, "Color", a.InicioColor, false, c => cambio(() => a.InicioColor = c));
            Fila(p, "Opacidad", "Más baja, se ve más lo que hay detrás.", Deslizador(0, 100, a.InicioOpacidad, " %", v => cambio(() => a.InicioOpacidad = v)));
            Fila(p, "Esquinas redondeadas", null, Deslizador(0, 40, a.InicioRadio, " px", v => cambio(() => a.InicioRadio = v)));
            Grupo(p, "Cuadrícula");
            Fila(p, "Tamaño de los iconos", null, Deslizador(36, 88, a.InicioIcono, " px", v => cambio(() => a.InicioIcono = v)));
            Fila(p, "Columnas", null, Deslizador(4, 12, a.InicioColumnas, "", v => cambio(() => a.InicioColumnas = v)));
            Fila(p, "Filas", null, Deslizador(2, 8, a.InicioFilas, "", v => cambio(() => a.InicioFilas = v)));
            Fila(p, "Posición", null, Lista(new[] { "Al centro", "Junto a la barra" }, a.InicioAbajo ? 1 : 0, i => cambio(() => a.InicioAbajo = i == 1)));
            Grupo(p, "Contenido");
            Fila(p, "Nombres de las aplicaciones", null, Interruptor(!a.InicioSinNombres, v => cambio(() => a.InicioSinNombres = !v)));
            Fila(p, "Mostrar las más usadas", null, Interruptor(!a.InicioSinUsadas, v => cambio(() => a.InicioSinUsadas = !v)));
            if (a.InicioOcultas.Count > 0) Fila(p, "Aplicaciones ocultas", a.InicioOcultas.Count == 1 ? "Hay una oculta." : "Hay " + a.InicioOcultas.Count + " ocultas.", Boton("Mostrar todas", () => { cambio(() => a.InicioOcultas.Clear()); Ir(8); }));
            Fila(p, "Diseño original", "Conserva tus aplicaciones fijas, ocultas e iconos.", Boton("Restablecer", () => { cambio(a.InicioOriginal); Ir(8); }));
            return p;
        }

        void ReiniciarExplorer()
        {
            Preguntar("¿Reiniciar Explorer?", "Se cerrarán las carpetas abiertas y la barra desaparecerá unos segundos.", "Reiniciar", () => Hacer("exp", () =>
            {
                int sesion = Process.GetCurrentProcess().SessionId;
                foreach (var p in Process.GetProcessesByName("explorer").Where(x => x.SessionId == sesion)) { p.Kill(); p.WaitForExit(4000); }
                Thread.Sleep(2000); // Windows suele levantarlo solo
                if (!Process.GetProcessesByName("explorer").Any(x => x.SessionId == sesion))
                    Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"));
                return "Explorer reiniciado";
            }));
        }

        UIElement PaginaTema()
        {
            var p = Pagina("Apariencia general de Windows y de las aplicaciones.");
            Fila(p, "Barra y menú Inicio oscuros", null, Interruptor(Reg.Entero(Reg.Tema, "SystemUsesLightTheme", 1) == 0,
                v => Hacer("sis", () => { Sistema.Tema("SystemUsesLightTheme", !v); return "Tema de Windows cambiado"; })));
            Fila(p, "Aplicaciones oscuras", null, Interruptor(Reg.Entero(Reg.Tema, "AppsUseLightTheme", 1) == 0,
                v => Hacer("app", () => { Sistema.Tema("AppsUseLightTheme", !v); return "Tema de las aplicaciones cambiado"; })));
            Fila(p, "Efectos de transparencia", "En los menús y paneles de Windows.", Interruptor(Reg.Entero(Reg.Tema, "EnableTransparency", 1) == 1,
                v => Hacer("tra", () => { Sistema.Tema("EnableTransparency", v); return "Transparencia cambiada"; })));
            Fila(p, "Cambiar según la hora", "Claro de día y oscuro de noche, en Windows y en las aplicaciones.", Interruptor(a.TemaAuto, v => { a.TemaAuto = v; deDia = null; Datos.Guardar(); RevisarHorario(); Ir(actual); }));
            if (a.TemaAuto)
            {
                var horas = Enumerable.Range(0, 24).Select(x => x.ToString("00") + ":00").ToArray();
                Fila(p, "Empieza el día", null, Lista(horas, a.HoraDia, i => { a.HoraDia = i; deDia = null; Datos.Guardar(); RevisarHorario(); }));
                Fila(p, "Empieza la noche", null, Lista(horas, a.HoraNoche, i => { a.HoraNoche = i; deDia = null; Datos.Guardar(); RevisarHorario(); }));
            }
            Grupo(p, null);
            FilaColor(p, "Color de énfasis", Sistema.AcentoActual(), false, c => Hacer("ace", () => { Sistema.CambiarAcento(c); return "Color de énfasis: #" + c; }));
            return p;
        }

        UIElement PaginaIconos()
        {
            var p = Pagina("Cambia el icono de accesos directos, carpetas y elementos del sistema. Sirven archivos ICO, PNG y JPG.");
            int tam = 48; bool vis = true;
            try { tam = Iconos.Tamaño; vis = Iconos.Visibles; } catch (Exception e) { Aviso("No pude leer el escritorio: " + e.Message, true); }
            Fila(p, "Mostrar iconos del escritorio", null, Interruptor(vis, v => Hacer("vis", () => { Iconos.Mostrar(v); return v ? "Iconos visibles" : "Iconos ocultos"; })));
            Fila(p, "Tamaño en el escritorio", null, Deslizador(24, 192, Math.Max(24, Math.Min(192, tam)), " px", v => Hacer("tam", () => { Iconos.CambiarTamaño(v); return "Iconos de " + v + " px"; })));
            Grupo(p, "Cambiar un icono");
            Fila(p, "Otra carpeta", "Cualquier carpeta del equipo.", Boton("Elegir carpeta…", () =>
            {
                using (var d = new WF.FolderBrowserDialog())
                    if (d.ShowDialog() == WF.DialogResult.OK)
                        CambiarIcono(new IconoItem { Nombre = Path.GetFileName(d.SelectedPath), Tipo = "carpeta", Ruta = d.SelectedPath });
            }));
            var nombres = new Dictionary<string, string> { { "sistema", "Sistema" }, { "lnk", "Acceso directo" }, { "carpeta", "Carpeta" } };
            foreach (var i in Iconos.Listar())
            {
                var item = i;
                Fila(p, i.Nombre, nombres[i.Tipo], Boton("Cambiar icono…", () => CambiarIcono(item)));
            }
            return p;
        }

        void CambiarIcono(IconoItem i)
        {
            string f = Archivo("Iconos e imágenes|*.ico;*.png;*.jpg;*.jpeg;*.bmp");
            if (f != null) Hacer("ico" + i.Ruta, () => { Iconos.Cambiar(i, f); return "Icono de " + i.Nombre + " cambiado"; });
        }

        void AplicarVentanas()
        {
            a.VentanasActivas = a.VentanaTitulo != "" || a.VentanaBorde != "" || a.VentanaTexto != "" || a.VentanaEsquinas != 0;
            Datos.Guardar();
            Ventanas.Aplicar();
            Aviso(a.VentanasActivas ? "Estilo aplicado a las ventanas abiertas y a las que abras" : "Ventanas con su estilo original", false);
        }

        UIElement PaginaVentanas()
        {
            var p = Pagina("Color y forma de las ventanas. Los programas que dibujan su propia barra de título, como Chrome, solo cambian en el borde y las esquinas. Funciona mientras HKT Desk esté abierto.");
            Fila(p, "Efecto genio al minimizar", "La ventana se estira y entra en su icono de la barra, como en Mac.", Interruptor(a.Genio, v => { a.Genio = v; Datos.Guardar(); Genio.Activar(v); Aviso(v ? "Minimiza una ventana para verlo" : "Vuelve la animación de Windows", false); }));
            Grupo(p, "Color y forma");
            FilaColor(p, "Barra de título", a.VentanaTitulo, true, c => { a.VentanaTitulo = c; AplicarVentanas(); });
            FilaColor(p, "Texto del título", a.VentanaTexto, true, c => { a.VentanaTexto = c; AplicarVentanas(); });
            FilaColor(p, "Borde", a.VentanaBorde, true, c => { a.VentanaBorde = c; AplicarVentanas(); });
            Fila(p, "Esquinas", null, Lista(new[] { "Original de Windows", "Rectas", "Redondeadas", "Poco redondeadas" }, a.VentanaEsquinas, i => { a.VentanaEsquinas = i; AplicarVentanas(); }));
            return p;
        }

        UIElement PaginaExplorador()
        {
            var p = Pagina("El Explorador de archivos de Windows, con otro fondo y las opciones que suele esconder.");
            bool oscuro = Explorador.Oscuro;
            var vista = new ContentControl { Content = VistaExplorador(), Focusable = false };
            Action cambio = () => { Datos.Guardar(); vista.Content = VistaExplorador(); Explorador.Aplicar(); };
            Grupo(p, null);
            Agregar(p, null, vista);
            Fila(p, "Como el menú Inicio", "Vidrio, iconos grandes y solo tus archivos. El panel izquierdo y la barra de abajo cambian en la próxima ventana.", Interruptor(a.ExploradorFondo == 2 && a.ExploradorIconos && a.ExploradorSinBotones, v =>
            {
                a.ExploradorSinBotones = a.ExploradorIconos = v;
                a.ExploradorFondo = v ? 2 : 0;
                if (v) { a.ExploradorTinte = a.InicioTema == "color" ? Explorador.Legible(a.InicioColor) : "1E1E22"; a.ExploradorOpacidad = Math.Max(74, a.InicioOpacidad); }
                cambio();
                Hacer("simple", () => { Explorador.PonerSimple(v); Explorador.MostrarPanel(!v && !a.ExploradorLateral); Dispatcher.BeginInvoke(new Action(() => { if (actual == 10) Ir(10); })); return !v ? "Explorador como lo trae Windows" : oscuro ? "Listo. Abre una carpeta para verlo" : "Listo. El vidrio se ve con las aplicaciones en oscuro"; });
            }));
            Grupo(p, "Panel propio");
            Fila(p, "Panel con carpetas y widgets", "Reemplaza al panel izquierdo de Windows. Quita Inicio, con sus recientes, favoritos y compartidos, y abre en Descargas.", Interruptor(a.ExploradorLateral, v =>
            {
                a.ExploradorLateral = v; cambio();
                Hacer("lateral", () => { Explorador.PonerLateral(v); Dispatcher.BeginInvoke(new Action(() => { if (actual == 10) Ir(10); })); return v ? "Listo. Abre una carpeta para verlo" : "Vuelve el panel de Windows"; });
            }));
            if (a.ExploradorLateral)
            {
                Fila(p, "Atajos", "Carpeta nueva, terminal, VS Code, copiar la ruta y administrador de tareas.", Interruptor(a.LateralAtajos, v => { a.LateralAtajos = v; cambio(); }));
                Fila(p, "Hora", null, Interruptor(a.LateralHora, v => { a.LateralHora = v; cambio(); }));
                Fila(p, "Velocidad de internet", null, Interruptor(a.LateralRed, v => { a.LateralRed = v; cambio(); }));
                Fila(p, "Uso del equipo", "Procesador y memoria.", Interruptor(a.LateralEquipo, v => { a.LateralEquipo = v; cambio(); }));
                Fila(p, "Espacio en los discos", "También los USB. Al pulsar uno, lo abre.", Interruptor(a.LateralDiscos, v => { a.LateralDiscos = v; cambio(); }));
                Fila(p, "Más carpetas", "Se suman a Escritorio, Documentos y Descargas.", Boton("Agregar carpeta…", () =>
                {
                    using (var d = new WF.FolderBrowserDialog { Description = "Elige una carpeta para tu panel" })
                    {
                        if (d.ShowDialog() != WF.DialogResult.OK || a.LateralCarpetas.Contains(d.SelectedPath)) return;
                        a.LateralCarpetas.Add(d.SelectedPath); cambio(); Ir(10);
                    }
                }));
                foreach (var r in a.LateralCarpetas.ToList())
                {
                    string ruta = r;
                    Fila(p, Path.GetFileName(ruta) == "" ? ruta : Path.GetFileName(ruta), Path.GetDirectoryName(ruta), Boton("Quitar", () => { a.LateralCarpetas.Remove(ruta); cambio(); Ir(10); }));
                }
            }
            Grupo(p, "Simplificar");
            Fila(p, "Modo simple", "Deja tus archivos y poco más: quita la fila de botones, la barra de abajo y los lugares que casi no se usan.", Interruptor(Explorador.Simple, v =>
            {
                a.ExploradorSinBotones = v; cambio();
                Hacer("simple", () => { Explorador.PonerSimple(v); Dispatcher.BeginInvoke(new Action(() => { if (actual == 10) Ir(10); })); return v ? "Explorador en modo simple" : "Explorador completo"; });
            }));
            Fila(p, "Fila de botones", "Nuevo, copiar, ordenar… También están en el clic derecho.", Interruptor(!a.ExploradorSinBotones, v => { a.ExploradorSinBotones = !v; cambio(); }));
            OpcionExplorador(p, "Barra de abajo", "Cuántos archivos hay y cuánto pesan. Se nota en la próxima ventana.", Reg.Avanzado, "ShowStatusBar", 1, 1, 0, "Barra de abajo a la vista", "Barra de abajo escondida");
            Fila(p, "Panel izquierdo", "Se nota en la próxima ventana.", Interruptor(Explorador.PanelVisible, v => Hacer("panelexp", () => { Explorador.MostrarPanel(v); Dispatcher.BeginInvoke(new Action(() => vista.Content = VistaExplorador())); return v ? "Panel izquierdo a la vista" : "Panel izquierdo escondido"; })));
            for (int k = 0; k < 3; k++)
            {
                int i = k;
                string n = Explorador.Lugares[i, 0];
                Fila(p, n + " en el panel", null, Interruptor(Explorador.LugarVisible(i), v => Hacer("lugar" + i, () => { Explorador.MostrarLugar(i, v); return n + (v ? " a la vista" : " fuera del panel"); })));
            }
            Fila(p, "Iconos grandes", "En cada carpeta que visites. Al apagarlo, vuelven como estaban cuando las abras.", Interruptor(a.ExploradorIconos, v => { a.ExploradorIconos = v; cambio(); }));
            Grupo(p, "Ventana");
            Fila(p, "Fondo", oscuro ? "Se nota con HKT Desk abierto." : "Se ve con las aplicaciones en oscuro. Puedes activarlas en Tema y color.",
                Segmentos(new[] { "Original", "Suave", "Vidrio", "Color" }, a.ExploradorFondo, i => { a.ExploradorFondo = i; cambio(); Ir(10); }));
            if (a.ExploradorFondo == 3)
                FilaColor(p, "Color del fondo", a.ExploradorColor, false, c => { a.ExploradorColor = c; cambio(); if (Explorador.Legible(c) != c) Aviso("Lo oscurecí un poco para que se lean los nombres", false); }, new[] { "24466B", "1A5250", "22532F", "664224", "7A2540", "6E2A63", "54308A", "45454D" });
            if (a.ExploradorFondo == 2)
            {
                FilaColor(p, "Tono del vidrio", a.ExploradorTinte, false, c => { a.ExploradorTinte = c; cambio(); }, new[] { "1E1E22", "10131C", "16263F", "123534", "1B3A25", "42201F", "3B1D3A", "2B1F4A" });
                Fila(p, "Opacidad", "Más baja, se ve más lo que hay detrás.", Deslizador(20, 95, a.ExploradorOpacidad, " %", v => { a.ExploradorOpacidad = v; cambio(); }));
            }
            FilaColor(p, "Borde", a.ExploradorBorde, true, c => { a.ExploradorBorde = c; cambio(); });
            Fila(p, "Esquinas", null, Lista(new[] { "Como las demás", "Rectas", "Redondeadas", "Poco redondeadas" }, a.ExploradorEsquinas, i => { a.ExploradorEsquinas = i; cambio(); }));
            Grupo(p, "Carpetas de color");
            Fila(p, "Forma", null, Segmentos(new[] { "Windows", "Mac" }, a.CarpetaEstilo == "mac" ? 1 : 0, i => { a.CarpetaEstilo = i == 1 ? "mac" : "windows"; cambio(); }));
            FilaColor(p, "Color de la carpeta", a.CarpetaColor, false, c => { a.CarpetaColor = c; cambio(); }, new[] { "007AFF", "32ADE6", "00A3A3", "34C759", "FFB300", "FF7A1A", "E5383B", "FF2D55", "AF52DE", "8E8E93" });
            Fila(p, "Pintar una carpeta", "Cambia solo la que elijas, con la forma y el color de arriba.", Boton("Elegir carpeta…", () =>
            {
                using (var d = new WF.FolderBrowserDialog { Description = "Elige la carpeta que quieres pintar" })
                {
                    if (d.ShowDialog() != WF.DialogResult.OK) return;
                    string ruta = d.SelectedPath, color = a.CarpetaColor, estilo = a.CarpetaEstilo;
                    Hacer("pintar" + ruta, () => { Carpetas.Pintar(ruta, color, estilo); Dispatcher.BeginInvoke(new Action(() => { if (actual == 10) Ir(10); })); return "Carpeta " + Path.GetFileName(ruta) + " pintada"; });
                }
            }));
            foreach (var r in Carpetas.Cambiadas())
            {
                string ruta = r;
                Fila(p, Path.GetFileName(ruta), Path.GetDirectoryName(ruta), Boton("Volver a la normal", () => Hacer("pintar" + ruta, () => { Carpetas.Volver(ruta); Dispatcher.BeginInvoke(new Action(() => { if (actual == 10) Ir(10); })); return "Carpeta " + Path.GetFileName(ruta) + " como antes"; })));
            }
            Grupo(p, "Clic derecho");
            Fila(p, "Menú completo", "Muestra todo de una vez, sin pasar por \"Mostrar más opciones\".", Interruptor(Explorador.MenuCompleto, v => Hacer("menuexp", () =>
            {
                Explorador.CambiarMenu(v);
                Dispatcher.BeginInvoke(new Action(ReiniciarExplorer));
                return "Listo. Se verá al reiniciar Explorer";
            })));
            Grupo(p, "Archivos");
            OpcionExplorador(p, "Extensiones de los archivos", "Como .jpg o .pdf al final del nombre.", Reg.Avanzado, "HideFileExt", 1, 0, 1, "Extensiones a la vista", "Extensiones ocultas");
            OpcionExplorador(p, "Archivos ocultos", null, Reg.Avanzado, "Hidden", 2, 1, 2, "Archivos ocultos a la vista", "Archivos ocultos escondidos");
            OpcionExplorador(p, "Lista compacta", "Menos espacio entre archivos.", Reg.Avanzado, "UseCompactMode", 0, 1, 0, "Lista compacta", "Espaciado original");
            Grupo(p, "Al abrir");
            Fila(p, "Abrir en", "Se nota en la próxima ventana.", Lista(new[] { "Este equipo", "Inicio", "Descargas" }, Math.Max(0, Math.Min(2, Reg.Entero(Reg.Avanzado, "LaunchTo", 2) - 1)),
                i => Hacer("abrirexp", () => { Reg.Poner(Reg.Avanzado, "LaunchTo", i + 1, Microsoft.Win32.RegistryValueKind.DWord); return "Se abrirá en " + new[] { "Este equipo", "Inicio", "Descargas" }[i]; })));
            OpcionExplorador(p, "Archivos recientes en Inicio", null, Explorador.Clave, "ShowRecent", 1, 1, 0, "Recientes a la vista", "Recientes escondidos");
            OpcionExplorador(p, "Seguir la carpeta en el panel izquierdo", "El árbol se abre hasta donde estás.", Reg.Avanzado, "NavPaneExpandToCurrentFolder", 0, 1, 0, "El panel sigue tu carpeta", "El panel queda quieto");
            return p;
        }

        /// Una ventana de carpetas en miniatura con lo que está elegido.
        UIElement VistaExplorador()
        {
            Func<string, Color> rgb = Widget.Rgb;
            Func<byte, Brush> blanco = o => new SolidColorBrush(Color.FromArgb(o, 255, 255, 255));
            Func<string, string, Brush> mezcla = (x, y) => new LinearGradientBrush(rgb(x), rgb(y), 50);
            Brush titulo = new SolidColorBrush(rgb("0E1820")), fondo = new SolidColorBrush(rgb("191919"));
            if (a.ExploradorFondo == 1) fondo = mezcla("1C2A44", "33201B");
            if (a.ExploradorFondo == 2) { var t = rgb(Explorador.Legible(a.ExploradorTinte)); t.A = (byte)(a.ExploradorOpacidad * 255 / 100); titulo = fondo = new SolidColorBrush(t); }
            if (a.ExploradorFondo == 3)
            {
                var c = rgb(Explorador.Legible(a.ExploradorColor));
                titulo = new SolidColorBrush(c);
                fondo = new SolidColorBrush(Color.FromRgb((byte)(c.R + 25), (byte)(c.G + 25), (byte)(c.B + 25)));
            }
            double r = new double[] { 8, 0, 8, 4 }[a.ExploradorEsquinas];
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(30) });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(a.ExploradorSinBotones ? 0 : 22) });
            g.RowDefinitions.Add(new RowDefinition());
            var alto = new Border { Background = titulo, CornerRadius = new CornerRadius(r, r, 0, 0) };
            var pest = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            pest.Children.Add(new TextBlock { Text = "Mis cosas", Foreground = Brushes.White, FontSize = 12 });
            alto.Child = pest;
            g.Children.Add(alto);
            var barra = new Border { Background = new SolidColorBrush(rgb("191919")) };
            var botones = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            foreach (double w in new[] { 34, 10, 10, 10, 10, 30, 24 }) botones.Children.Add(new Border { Width = w, Height = 8, CornerRadius = new CornerRadius(3), Background = blanco(0x70), Margin = new Thickness(0, 0, 9, 0) });
            barra.Child = botones;
            Grid.SetRow(barra, 1);
            g.Children.Add(barra);
            var cuerpo = new Border { Background = fondo, CornerRadius = new CornerRadius(0, 0, r, r) };
            Grid.SetRow(cuerpo, 2);
            g.Children.Add(cuerpo);
            var dentro = new DockPanel { Margin = new Thickness(12, 10, 12, 8) };
            var lado = new StackPanel { Width = 74 };
            foreach (double w in new[] { 52, 40, 58, 46 }) lado.Children.Add(new Border { Width = w, Height = 6, CornerRadius = new CornerRadius(3), Background = blanco(0x55), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 6) });
            if (Explorador.PanelVisible || a.ExploradorLateral) dentro.Children.Add(lado);
            var archivos = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            var foto = CarpetaDibujada();
            foreach (var n in new[] { "Fotos", "Música", "Trabajo" })
            {
                var s = new StackPanel { Width = 84 };
                s.Children.Add(new Image { Source = foto, Width = 56, Height = 56 });
                s.Children.Add(new TextBlock { Text = n, Foreground = Brushes.White, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center });
                archivos.Children.Add(s);
            }
            dentro.Children.Add(archivos);
            cuerpo.Child = dentro;
            var ventana = new Border { Child = g, Width = 400, Height = 160, CornerRadius = new CornerRadius(r), BorderThickness = new Thickness(1.5), BorderBrush = a.ExploradorBorde == "" ? blanco(0x28) : new SolidColorBrush(rgb(a.ExploradorBorde)), HorizontalAlignment = HorizontalAlignment.Center };
            System.Windows.Automation.AutomationProperties.SetName(ventana, "Vista previa de una carpeta");
            return new Border { Child = ventana, Padding = new Thickness(0, 16, 0, 16), CornerRadius = new CornerRadius(8), Background = mezcla("3F5FBF", "B4552F") };
        }

        ImageSource CarpetaDibujada()
        {
            using (var b = Carpetas.Dibujar(a.CarpetaColor, a.CarpetaEstilo, 96))
            using (var m = new MemoryStream())
            {
                b.Save(m, System.Drawing.Imaging.ImageFormat.Png);
                m.Position = 0;
                return System.Windows.Media.Imaging.BitmapFrame.Create(m, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
            }
        }

        void OpcionExplorador(Panel p, string nombre, string detalle, string ruta, string valor, int defecto, int si, int no, string puesta, string quitada)
        {
            Fila(p, nombre, detalle, Interruptor(Reg.Entero(ruta, valor, defecto) == si, v => Hacer("exp" + valor, () => { Explorador.Opcion(ruta, valor, v ? si : no); return v ? puesta : quitada; })));
        }

        UIElement PaginaFondo()
        {
            var p = Pagina("La misma imagen en todos los monitores.");
            if (Sistema.WallpaperEngine)
                Fila(p, "Wallpaper Engine está abierto", "Su fondo tapa el de Windows. La imagen que elijas aquí se verá cuando lo cierres.", null);
            int[] estilos = { 10, 6, 2, 0, 22 };
            int est = 0;
            Fila(p, "Ajuste", null, Lista(new[] { "Rellenar", "Ajustar", "Estirar", "Centrar", "Extender entre monitores" }, 0, i => est = i));
            Fila(p, "Imagen", null, Boton("Elegir imagen…", () =>
            {
                string f = Archivo("Imágenes|*.jpg;*.jpeg;*.png;*.bmp");
                int e = estilos[est];
                if (f != null) Hacer("fondo", () => { Sistema.Fondo(f, e); return "Fondo cambiado"; });
            }));
            return p;
        }

        UIElement PaginaWidgets()
        {
            var p = Pagina("Elige uno y aparece en tu escritorio, detrás de las ventanas. Después puedes arrastrarlo, tirar de su esquina para cambiarle el tamaño o quitarlo con clic derecho. Las vistas usan tus colores; algunas llevan datos de ejemplo.");
            p.Children.Add(Galeria());
            Grupo(p, null);
            var gh = new TextBox { Text = a.GitHub, Width = 190, MaxLength = 39, VerticalAlignment = VerticalAlignment.Center };
            gh.TextChanged += delegate { a.GitHub = gh.Text.Trim(); };
            gh.LostFocus += delegate { Datos.Guardar(); };
            Fila(p, "Usuario de GitHub", "Para el widget GitHub. Solo consulta repositorios públicos.", gh);
            Grupo(p, null);
            Fila(p, "Isla de arriba", "Una isla negra en el borde de la pantalla con tu uso de Claude, la música, el procesador y la hora. Pasa el mouse para ver el detalle.", Interruptor(a.Isla, v => { a.Isla = v; Datos.Guardar(); Isla.Activar(v); if (v) Isla.Mostrar(); }));
            Fila(p, "Dispositivos en la esquina", "Deja el mouse un momento en la esquina superior derecha para ver lo que tienes conectado, su batería y conectar algo nuevo por Bluetooth.", Interruptor(a.Esquina, v => { a.Esquina = v; Datos.Guardar(); Conexiones.Activar(v); if (v) Conexiones.Mostrar(); }));
            Grupo(p, "Aspecto");
            FilaColor(p, "Color de fondo", a.WidgetFondo, false, c => { a.WidgetFondo = c; Widget.Repintar(); Datos.Guardar(); PintarGaleria(300); });
            FilaColor(p, "Color del texto", a.WidgetTexto, false, c => { a.WidgetTexto = c; Widget.Repintar(); Datos.Guardar(); PintarGaleria(300); });
            Fila(p, "Opacidad del fondo", null, Deslizador(0, 100, a.WidgetOpacidad, " %", v => { a.WidgetOpacidad = v; Widget.Repintar(); Datos.Guardar(); PintarGaleria(300); }));
            Fila(p, "Fijar en su lugar", "Evita moverlos o cambiar su tamaño sin querer.", Interruptor(a.WidgetFijos, v => { a.WidgetFijos = v; Datos.Guardar(); }));
            bool nuevo = true;
            var musica = Widget.Abiertos.FirstOrDefault(x => x.Conf.Tipo == "Música");
            if (musica != null)
            {
                string d = musica.Conf.Dato;
                bool propia = !string.IsNullOrEmpty(d) && d != "caratula";
                var s = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var elegir = Boton(propia ? "Cambiar imagen…" : "Elegir imagen…", musica.ElegirFondoMusica);
                elegir.Margin = new Thickness(0, 0, 6, 0);
                s.Children.Add(elegir);
                var otras = Lista(new[] { "Sin imagen", "Carátula", "Imagen propia" }, propia ? 2 : d == "caratula" ? 1 : 0,
                    i => { if (i == 2) { musica.ElegirFondoMusica(); Ir(6); } else musica.CambiarFondoMusica(i == 1 ? "caratula" : null); });
                otras.Width = 140;
                System.Windows.Automation.AutomationProperties.SetName(otras, "Tipo de fondo de la música");
                s.Children.Add(otras);
                Fila(p, "Fondo de la música", "Una imagen tuya o la carátula desenfocada.", s);
            }
            foreach (var x in Widget.Abiertos.ToList())
            {
                var uno = x;
                if (nuevo) { Grupo(p, "En el escritorio"); nuevo = false; }
                var bs = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var ed = Boton("Personalizar…", () => Personalizar(uno)); ed.Margin = new Thickness(0, 0, 6, 0);
                bs.Children.Add(ed); bs.Children.Add(Boton("Quitar", uno.Quitar));
                Fila(p, x.Conf.Tipo, null, bs);
            }
            return p;
        }

        /// Actúa solo al pasar de día a noche o al revés, para no pisar un cambio hecho a mano.
        void RevisarHorario()
        {
            if (!a.TemaAuto) return;
            int h = DateTime.Now.Hour;
            bool dia = a.HoraDia <= a.HoraNoche ? h >= a.HoraDia && h < a.HoraNoche : h >= a.HoraDia || h < a.HoraNoche;
            if (deDia == dia) return;
            deDia = dia;
            Hacer("horario", () =>
            {
                Sistema.Tema("SystemUsesLightTheme", dia);
                Sistema.Tema("AppsUseLightTheme", dia);
                return dia ? "Tema de día" : "Tema de noche";
            });
            // El dock del estilo Apple acompaña al tema.
            if (a.BarraModo == "color" && a.BarraColor == (dia ? "1C1C1E" : "F5F5F7"))
            {
                a.BarraColor = dia ? "F5F5F7" : "1C1C1E";
                AplicarBarra();
            }
        }

        void UsarPerfil(Perfil p)
        {
            Perfiles.CargarAjustes(p);
            deDia = null;
            Datos.Guardar();
            AplicarBarra();
            Ventanas.Aplicar(); Explorador.Aplicar();
            VidrioBarra.Actualizar();
            Widget.Recargar();
            Isla.Activar(a.Isla); Conexiones.Activar(a.Esquina); Genio.Activar(a.Genio);
            Hacer("perfil", () => { Perfiles.AplicarSistema(p); return "Perfil " + p.Nombre + " aplicado"; });
            RevisarHorario();
            Ir(actual);
        }

        UIElement PaginaPerfiles()
        {
            var p = Pagina("Guarda cómo está tu escritorio ahora y vuelve a ese estado con un atajo, aunque HKT Desk esté oculto. Incluye barra, tema, ventanas y widgets.");
            var nombre = new TextBox { Width = 190, MaxLength = 30, VerticalAlignment = VerticalAlignment.Center };
            System.Windows.Automation.AutomationProperties.SetName(nombre, "Nombre del perfil");
            var s = new StackPanel { Orientation = Orientation.Horizontal };
            var guardar = Boton("Guardar", () =>
            {
                string n = nombre.Text.Trim();
                if (n == "") { Aviso("Ponle un nombre al perfil.", true); return; }
                int i = a.Perfiles.FindIndex(x => string.Equals(x.Nombre, n, StringComparison.CurrentCultureIgnoreCase));
                if (i < 0 && a.Perfiles.Count >= Perfiles.Maximo) { Aviso("Ya hay nueve perfiles. Borra uno para guardar otro.", true); return; }
                var nuevo = Perfiles.Capturar(n);
                if (i < 0) a.Perfiles.Add(nuevo); else a.Perfiles[i] = nuevo;
                Datos.Guardar();
                Ir(actual);
                Aviso(i < 0 ? "Perfil " + n + " guardado" : "Perfil " + n + " actualizado", false);
            });
            guardar.Margin = new Thickness(6, 0, 0, 0);
            s.Children.Add(nombre); s.Children.Add(guardar);
            Fila(p, "Guardar lo actual", "Con un nombre que ya existe, lo reemplaza.", s);
            if (a.Perfiles.Count > 0) Grupo(p, "Guardados");
            for (int k = 0; k < a.Perfiles.Count; k++)
            {
                var uno = a.Perfiles[k];
                var b = new StackPanel { Orientation = Orientation.Horizontal };
                var borrar = Boton("Borrar", () => { a.Perfiles.Remove(uno); Datos.Guardar(); Ir(actual); Aviso("Perfil " + uno.Nombre + " borrado", false); });
                borrar.Margin = new Thickness(6, 0, 0, 0);
                b.Children.Add(Boton("Usar", () => UsarPerfil(uno))); b.Children.Add(borrar);
                Fila(p, uno.Nombre, "Ctrl + Alt + " + (k + 1), b);
            }
            return p;
        }

        void Restaurar()
        {
            Preguntar("¿Restaurar Windows?", "Se deshacen todos los cambios hechos con HKT Desk y se quitan los widgets. Tus notas, tareas y perfiles se conservan.", "Restaurar", RestaurarYa);
        }

        void RestaurarYa()
        {
            Widget.QuitarTodos();
            a.InicioMac = false; Inicio.Activar(false);
            a.Isla = a.Genio = a.Esquina = false; Isla.Activar(false); Conexiones.Activar(false); Genio.Activar(false);
            a.ColoresAntes = null;
            a.VentanasActivas = false; Ventanas.Aplicar();
            a.ExploradorFondo = a.ExploradorEsquinas = 0; a.ExploradorSinBotones = a.ExploradorIconos = a.ExploradorLateral = false; a.ExploradorBorde = ""; Explorador.Aplicar();
            a.VentanaTitulo = a.VentanaTexto = a.VentanaBorde = ""; a.VentanaEsquinas = 0;
            a.TemaAuto = false; deDia = null;
            a.Vidrio = false; VidrioBarra.Actualizar();
            a.BarraActiva = false; a.BarraModo = "normal"; a.BarraLinea = true; a.BarraRadio = a.BarraMargen = 0; a.IconosElevan = false;
            Datos.Guardar();
            Hacer("restaurar", () =>
            {
                var e = Sistema.RestaurarTodo();
                try { Barra.Normal(Datos.Dll); } catch (Exception x) { e.Add("barra: " + x.Message); }
                Dispatcher.BeginInvoke(new Action(() => Ir(actual)));
                if (e.Count > 0) throw new Exception("Quedó sin restaurar: " + string.Join("; ", e));
                return "Windows quedó como estaba. Si la barra conserva algún color, reinicia Explorer.";
            });
        }
    }
}
