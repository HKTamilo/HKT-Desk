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
[assembly: AssemblyVersion("1.4.0.0")]

namespace HKTDesk
{
    static class Programa
    {
        [DllImport("user32")] static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main(string[] args)
        {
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

    class Principal : Window
    {
        [DllImport("user32", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string s);
        [DllImport("user32")] static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint tecla);
        [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int n);

        readonly Ajustes a = Datos.A;
        readonly Dictionary<string, DispatcherTimer> cola = new Dictionary<string, DispatcherTimer>();
        readonly object enSerie = new object();
        readonly ContentControl pagina = new ContentControl();
        readonly TextBlock aviso = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
        readonly ListBox menu = new ListBox();
        WF.NotifyIcon bandeja;
        uint barraCreada;
        readonly DispatcherTimer horario = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        bool? deDia;
        bool saliendo, avisado;

        static readonly string[] Paleta = { "0F1115", "FFFFFF", "0078D4", "00A3A3", "2E9E5B", "E8A317", "E4572E", "D6336C", "7A4FD0" };

        public static Principal Actual;

        public Principal()
        {
            Actual = this;
            Resources = (ResourceDictionary)XamlReader.Parse(Estilos.Xaml);
            Title = "HKT Desk"; Width = 940; Height = 680; MinWidth = 760; MinHeight = 520;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = (Brush)Resources["Fondo"]; Foreground = (Brush)Resources["Texto"];
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"); FontSize = 14;
            UseLayoutRounding = true;

            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(212) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.RowDefinitions.Add(new RowDefinition());
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var lado = new DockPanel { Margin = new Thickness(14, 18, 6, 14) };
            var restaurar = Boton("Restaurar Windows", Restaurar);
            restaurar.HorizontalAlignment = HorizontalAlignment.Stretch;
            DockPanel.SetDock(restaurar, Dock.Bottom);
            lado.Children.Add(restaurar);
            var inicio = Interruptor(Sistema.IniciaConWindows, v => Hacer("inicio", () => { Sistema.IniciaConWindows = v; return v ? "HKT Desk se abrirá con Windows" : "HKT Desk ya no se abrirá con Windows"; }));
            inicio.Content = "Abrir con Windows"; inicio.Margin = new Thickness(8, 0, 0, 16);
            DockPanel.SetDock(inicio, Dock.Bottom);
            lado.Children.Add(inicio);
            foreach (var s in new[] { "Estilos", "Barra de tareas", "Tema y color", "Iconos", "Ventanas", "Fondo", "Widgets", "Perfiles", "Inicio" }) menu.Items.Add(s);
            menu.SelectionChanged += delegate { Ir(menu.SelectedIndex); };
            lado.Children.Add(menu);
            Grid.SetRowSpan(lado, 2);
            g.Children.Add(lado);

            Grid.SetColumn(pagina, 1);
            var sv = new ScrollViewer { Content = pagina, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(26, 22, 30, 20) };
            Grid.SetColumn(sv, 1);
            g.Children.Add(sv);
            var pie = new Border { Child = aviso, MinHeight = 44, Padding = new Thickness(26, 8, 26, 10) };
            Grid.SetColumn(pie, 1); Grid.SetRow(pie, 1);
            g.Children.Add(pie);
            Content = g;

            Widget.Cambio += delegate { if (menu.SelectedIndex == 6) Ir(6); };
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
            int uno = 1; DwmSetWindowAttribute(h, 20, ref uno, 4);
            int fondo = 0x1D1814; DwmSetWindowAttribute(h, 35, ref fondo, 4);

            bandeja = new WF.NotifyIcon { Text = "HKT Desk", Icon = System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location), Visible = true };
            bandeja.DoubleClick += delegate { Mostrar(); };
            bandeja.ContextMenuStrip = new WF.ContextMenuStrip();
            bandeja.ContextMenuStrip.Items.Add("Abrir", null, delegate { Mostrar(); });
            bandeja.ContextMenuStrip.Items.Add("Salir", null, delegate { Salir(); });

            menu.SelectedIndex = 0;
            Aviso("Los cambios se aplican al momento.", false);
            if (a.BarraActiva) AplicarBarra();
            if (a.VentanasActivas) Ventanas.Aplicar();
            VidrioBarra.Actualizar();
            Widget.AbrirGuardados();
            Escritorio.Activar(a.EscritorioEleva);
            Inicio.Activar(a.InicioMac);
            Isla.Activar(a.Isla);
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
            Ventanas.Soltar();
            VidrioBarra.Cerrar();
            Escritorio.Activar(false);
            Inicio.Activar(false);
            Isla.Activar(false);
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
                t.Tick += delegate { t.Stop(); if (a.BarraActiva) AplicarBarra(); };
                t.Start();
            }
            return IntPtr.Zero;
        }

        public void Aviso(string s, bool error)
        {
            aviso.Text = s;
            aviso.Foreground = (Brush)Resources[error ? "Error" : "Tenue"];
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

        // ---------- piezas ----------
        StackPanel Pagina(string titulo, string bajada)
        {
            var p = new StackPanel { MaxWidth = 620, HorizontalAlignment = HorizontalAlignment.Left, Width = 620 };
            p.Children.Add(new TextBlock { Text = titulo, FontSize = 26, FontWeight = FontWeights.SemiBold });
            p.Children.Add(new TextBlock { Text = bajada, Foreground = (Brush)Resources["Tenue"], TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 18) });
            return p;
        }

        void Fila(Panel p, string nombre, string detalle, UIElement control)
        {
            var g = new Grid { MinHeight = 38 };
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 20, 0) };
            t.Children.Add(new TextBlock { Text = nombre });
            if (detalle != null) t.Children.Add(new TextBlock { Text = detalle, FontSize = 12.5, Foreground = (Brush)Resources["Tenue"], TextWrapping = TextWrapping.Wrap });
            Grid.SetColumn(control, 1);
            g.Children.Add(t); g.Children.Add(control);
            System.Windows.Automation.AutomationProperties.SetName(control, nombre);
            p.Children.Add(new Border { Child = g, Style = (Style)Resources["Fila"] });
        }

        Button Boton(string s, Action f)
        {
            var b = new Button { Content = s, VerticalAlignment = VerticalAlignment.Center };
            b.Click += delegate { f(); };
            return b;
        }

        CheckBox Interruptor(bool v, Action<bool> f)
        {
            var c = new CheckBox { IsChecked = v, VerticalAlignment = VerticalAlignment.Center };
            c.Checked += delegate { f(true); };
            c.Unchecked += delegate { f(false); };
            return c;
        }

        ComboBox Lista(string[] op, int sel, Action<int> f)
        {
            var c = new ComboBox { Width = 190, VerticalAlignment = VerticalAlignment.Center };
            foreach (var o in op) c.Items.Add(o);
            c.SelectedIndex = sel;
            c.SelectionChanged += delegate { f(c.SelectedIndex); };
            return c;
        }

        UIElement Deslizador(double min, double max, double v, string unidad, Action<int> f)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var t = new TextBlock { Width = 56, TextAlignment = TextAlignment.Right, Text = (int)v + unidad };
            var s = new Slider { Minimum = min, Maximum = max, Value = v, Width = 200, IsSnapToTickEnabled = true, TickFrequency = 1, IsMoveToPointEnabled = true };
            s.ValueChanged += delegate { t.Text = (int)s.Value + unidad; f((int)s.Value); };
            p.Children.Add(s); p.Children.Add(t);
            return p;
        }

        UIElement Colores(string actual, bool conDefecto, Action<string> f)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var muestras = new List<Button>();
            Action<string> marcar = c => { foreach (var b in muestras) b.BorderBrush = (string)b.Tag == c ? Brushes.White : Brushes.Transparent; };
            var hex = new TextBox { Text = actual, Width = 74, MaxLength = 7, Margin = new Thickness(8, 0, 0, 0) };
            Action<string> elegir = c => { hex.Text = c; marcar(c); f(c); };
            foreach (var c in Paleta)
            {
                string color = c;
                var b = new Button { Style = (Style)Resources["Muestra"], Background = new SolidColorBrush(Widget.Rgb(c)), Tag = c, ToolTip = "#" + c };
                System.Windows.Automation.AutomationProperties.SetName(b, "Color " + c);
                b.Click += delegate { elegir(color); };
                muestras.Add(b); p.Children.Add(b);
            }
            hex.KeyDown += (s, e) =>
            {
                if (e.Key != Key.Enter) return;
                string t = hex.Text.Trim().TrimStart('#').ToUpperInvariant();
                if (t.Length == 6 && t.All(Uri.IsHexDigit)) elegir(t); else Aviso("Escribe el color con 6 dígitos, por ejemplo 1E90FF.", true);
            };
            p.Children.Add(hex);
            var otro = Boton("Más…", () =>
            {
                using (var d = new WF.ColorDialog { FullOpen = true })
                    if (d.ShowDialog() == WF.DialogResult.OK) elegir((d.Color.ToArgb() & 0xFFFFFF).ToString("X6"));
            });
            otro.Margin = new Thickness(6, 0, 0, 0);
            p.Children.Add(otro);
            if (conDefecto)
            {
                var q = Boton("Quitar", () => elegir(""));
                q.Margin = new Thickness(6, 0, 0, 0);
                p.Children.Add(q);
            }
            marcar(actual);
            return p;
        }

        // Un selector de color no cabe al lado del texto: va debajo.
        void FilaColor(Panel p, string nombre, string actual, bool conDefecto, Action<string> f)
        {
            var s = new StackPanel();
            s.Children.Add(new TextBlock { Text = nombre, Margin = new Thickness(0, 0, 0, 8) });
            s.Children.Add(Colores(actual, conDefecto, f));
            p.Children.Add(new Border { Child = s, Style = (Style)Resources["Fila"] });
        }

        int ultima = -1;
        void Ir(int i)
        {
            Func<UIElement>[] f = { PaginaEstilos, PaginaBarra, PaginaTema, PaginaIconos, PaginaVentanas, PaginaFondo, PaginaWidgets, PaginaPerfiles, PaginaInicio };
            if (i < 0) return;
            pagina.Content = f[i]();
            if (i == ultima || !Widget.Animar) return;
            ultima = i;
            var t = new TranslateTransform();
            pagina.RenderTransform = t;
            pagina.BeginAnimation(OpacityProperty, Widget.Curva(0, 1, 180));
            t.BeginAnimation(TranslateTransform.YProperty, Widget.Curva(10, 0, 220));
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
            var p = Pagina("Estilos", "Cambia varias cosas de una vez. Después puedes ajustar cada una en su apartado.");
            var tarjetas = new WrapPanel { Width = 632, Margin = new Thickness(0, 0, -12, 6) };
            foreach (var e in Estilo.Todos) tarjetas.Children.Add(Tarjeta(e));
            p.Children.Add(tarjetas);
            Fila(p, "Colores de tu fondo", "Saca la paleta de lo que se ve en el escritorio y la usa en la barra, los widgets, el Inicio y el color de énfasis.", Boton("Aplicar", ColoresDelFondo));
            if (a.ColoresAntes != null) Fila(p, "Mis colores de antes", null, Boton("Volver", ColoresDeAntes));
            Fila(p, "Original de Windows", "Deshace todos los cambios hechos con HKT Desk.", Boton("Restaurar", Restaurar));
            Fila(p, "Liquid Glass", "Vidrio con desenfoque y brillo en los bordes, para la barra de tareas y los widgets. Se combina con cualquier estilo.", Interruptor(a.Vidrio, CambiarVidrio));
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
            Ir(menu.SelectedIndex);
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
            Ir(menu.SelectedIndex);
        }

        UIElement Tarjeta(Estilo e)
        {
            var s = new StackPanel();
            s.Children.Add(e.VistaPrevia(282, 132));
            var pie = new DockPanel { Margin = new Thickness(2, 10, 0, 0) };
            var b = Boton("Aplicar", () => AplicarEstilo(e));
            b.VerticalAlignment = VerticalAlignment.Top;
            System.Windows.Automation.AutomationProperties.SetName(b, "Aplicar " + e.Nombre);
            DockPanel.SetDock(b, Dock.Right);
            var t = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
            t.Children.Add(new TextBlock { Text = e.Nombre, FontWeight = FontWeights.SemiBold });
            t.Children.Add(new TextBlock { Text = e.Detalle, FontSize = 12.5, Foreground = (Brush)Resources["Tenue"], TextWrapping = TextWrapping.Wrap });
            pie.Children.Add(b); pie.Children.Add(t);
            s.Children.Add(pie);
            return new Border { Child = s, Background = (Brush)Resources["Panel"], CornerRadius = new CornerRadius(10), Padding = new Thickness(12), Margin = new Thickness(0, 0, 8, 8), Width = 306 };
        }

        UIElement PaginaBarra()
        {
            var p = Pagina("Barra de tareas", "Fondo, forma y botones de la barra en todos los monitores.");
            string[] modos = { "normal", "transparente", "color" };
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
            Fila(p, "Iconos al pasar el mouse", "Con la ola también crecen los de al lado, como en el dock de Mac.", Lista(new[] { "Sin animación", "Se eleva uno", "Ola" }, !a.IconosElevan ? 0 : a.IconosOla ? 2 : 1, i => { a.IconosElevan = i > 0; a.IconosOla = i == 2; AplicarBarra(); }));
            Fila(p, "Posición de los iconos", null, Lista(new[] { "Izquierda", "Centro" }, Reg.Entero(Reg.Avanzado, "TaskbarAl", 1),
                i => Hacer("al", () => { Sistema.OpcionBarra(Reg.Avanzado, "TaskbarAl", i); return "Posición cambiada"; })));
            int b = Reg.Entero(Reg.Busqueda, "SearchboxTaskbarMode", 2);
            Fila(p, "Búsqueda", null, Lista(new[] { "Oculta", "Solo icono", "Cuadro", "Icono y texto" }, b >= 0 && b < 4 ? b : 2,
                i => Hacer("bus", () => { Sistema.OpcionBarra(Reg.Busqueda, "SearchboxTaskbarMode", i); return "Búsqueda cambiada"; })));
            Fila(p, "Botón Vista de tareas", null, Interruptor(Reg.Entero(Reg.Avanzado, "ShowTaskViewButton", 1) == 1,
                v => Hacer("vt", () => { Sistema.OpcionBarra(Reg.Avanzado, "ShowTaskViewButton", v ? 1 : 0); return "Botón cambiado"; })));
            Fila(p, "Ocultar automáticamente", null, Interruptor(Sistema.AutoOcultar, v => Hacer("ao", () => { Sistema.CambiarAutoOcultar(v); return v ? "La barra se ocultará sola" : "La barra queda siempre visible"; })));
            Fila(p, "Reiniciar Explorer", "Úsalo si la barra queda rara. Cierra las carpetas que tengas abiertas.", Boton("Reiniciar", ReiniciarExplorer));
            return p;
        }

        UIElement PaginaInicio()
        {
            var p = Pagina("Inicio", "Un panel limpio, estilo Mac, con buscador y tus aplicaciones. Se abre con la tecla Windows o el botón Inicio; Ctrl + Esc abre el de Windows. Con clic derecho en una aplicación la fijas, la ocultas o le cambias el icono.");
            Fila(p, "Inicio estilo Mac", null, Interruptor(a.InicioMac, v => { a.InicioMac = v; Datos.Guardar(); Inicio.Activar(v); Ir(8); Aviso(v ? "Pulsa la tecla Windows para abrirlo" : "Vuelve el Inicio de Windows", false); }));
            if (!a.InicioMac) return p;
            Action<Action> cambio = f => { f(); Hacer("inicioMac", () => { Datos.Guardar(); return "Listo. Se verá la próxima vez que lo abras."; }); };
            Fila(p, "Ver cómo queda", null, Boton("Abrir panel", Inicio.Ver));
            string[] temas = { "auto", "claro", "oscuro", "color" };
            Fila(p, "Color de fondo", null, Lista(new[] { "Como Windows", "Claro", "Oscuro", "Color propio" }, Math.Max(0, Array.IndexOf(temas, a.InicioTema)), i => { cambio(() => a.InicioTema = temas[i]); Ir(8); }));
            if (a.InicioTema == "color") FilaColor(p, "Color", a.InicioColor, false, c => cambio(() => a.InicioColor = c));
            Fila(p, "Opacidad", "Más baja, se ve más lo que hay detrás.", Deslizador(0, 100, a.InicioOpacidad, " %", v => cambio(() => a.InicioOpacidad = v)));
            Fila(p, "Esquinas redondeadas", null, Deslizador(0, 40, a.InicioRadio, " px", v => cambio(() => a.InicioRadio = v)));
            Fila(p, "Tamaño de los iconos", null, Deslizador(36, 88, a.InicioIcono, " px", v => cambio(() => a.InicioIcono = v)));
            Fila(p, "Columnas", null, Deslizador(4, 12, a.InicioColumnas, "", v => cambio(() => a.InicioColumnas = v)));
            Fila(p, "Filas", null, Deslizador(2, 8, a.InicioFilas, "", v => cambio(() => a.InicioFilas = v)));
            Fila(p, "Posición", null, Lista(new[] { "Al centro", "Junto a la barra" }, a.InicioAbajo ? 1 : 0, i => cambio(() => a.InicioAbajo = i == 1)));
            Fila(p, "Nombres de las aplicaciones", null, Interruptor(!a.InicioSinNombres, v => cambio(() => a.InicioSinNombres = !v)));
            Fila(p, "Mostrar las más usadas", null, Interruptor(!a.InicioSinUsadas, v => cambio(() => a.InicioSinUsadas = !v)));
            if (a.InicioOcultas.Count > 0) Fila(p, "Aplicaciones ocultas", a.InicioOcultas.Count == 1 ? "Hay una oculta." : "Hay " + a.InicioOcultas.Count + " ocultas.", Boton("Mostrar todas", () => { cambio(() => a.InicioOcultas.Clear()); Ir(8); }));
            Fila(p, "Diseño original", "Conserva tus aplicaciones fijas, ocultas e iconos.", Boton("Restablecer", () => { cambio(a.InicioOriginal); Ir(8); }));
            return p;
        }

        void ReiniciarExplorer()
        {
            if (MessageBox.Show(this, "Se cerrarán las carpetas abiertas y la barra desaparecerá unos segundos.", "Reiniciar Explorer", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
            Hacer("exp", () =>
            {
                int sesion = Process.GetCurrentProcess().SessionId;
                foreach (var p in Process.GetProcessesByName("explorer").Where(x => x.SessionId == sesion)) { p.Kill(); p.WaitForExit(4000); }
                Thread.Sleep(2000); // Windows suele levantarlo solo
                if (!Process.GetProcessesByName("explorer").Any(x => x.SessionId == sesion))
                    Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"));
                return "Explorer reiniciado";
            });
        }

        UIElement PaginaTema()
        {
            var p = Pagina("Tema y color", "Apariencia general de Windows y de las aplicaciones.");
            Fila(p, "Barra y menú Inicio oscuros", null, Interruptor(Reg.Entero(Reg.Tema, "SystemUsesLightTheme", 1) == 0,
                v => Hacer("sis", () => { Sistema.Tema("SystemUsesLightTheme", !v); return "Tema de Windows cambiado"; })));
            Fila(p, "Aplicaciones oscuras", null, Interruptor(Reg.Entero(Reg.Tema, "AppsUseLightTheme", 1) == 0,
                v => Hacer("app", () => { Sistema.Tema("AppsUseLightTheme", !v); return "Tema de las aplicaciones cambiado"; })));
            Fila(p, "Efectos de transparencia", "En los menús y paneles de Windows.", Interruptor(Reg.Entero(Reg.Tema, "EnableTransparency", 1) == 1,
                v => Hacer("tra", () => { Sistema.Tema("EnableTransparency", v); return "Transparencia cambiada"; })));
            Fila(p, "Cambiar según la hora", "Claro de día y oscuro de noche, en Windows y en las aplicaciones.", Interruptor(a.TemaAuto, v => { a.TemaAuto = v; deDia = null; Datos.Guardar(); RevisarHorario(); Ir(menu.SelectedIndex); }));
            if (a.TemaAuto)
            {
                var horas = Enumerable.Range(0, 24).Select(x => x.ToString("00") + ":00").ToArray();
                Fila(p, "Empieza el día", null, Lista(horas, a.HoraDia, i => { a.HoraDia = i; deDia = null; Datos.Guardar(); RevisarHorario(); }));
                Fila(p, "Empieza la noche", null, Lista(horas, a.HoraNoche, i => { a.HoraNoche = i; deDia = null; Datos.Guardar(); RevisarHorario(); }));
            }
            FilaColor(p, "Color de énfasis", Sistema.AcentoActual(), false, c => Hacer("ace", () => { Sistema.CambiarAcento(c); return "Color de énfasis: #" + c; }));
            return p;
        }

        UIElement PaginaIconos()
        {
            var p = Pagina("Iconos", "Cambia el icono de accesos directos, carpetas y elementos del sistema. Sirven archivos ICO, PNG y JPG.");
            int tam = 48; bool vis = true;
            try { tam = Iconos.Tamaño; vis = Iconos.Visibles; } catch (Exception e) { Aviso("No pude leer el escritorio: " + e.Message, true); }
            Fila(p, "Mostrar iconos del escritorio", null, Interruptor(vis, v => Hacer("vis", () => { Iconos.Mostrar(v); return v ? "Iconos visibles" : "Iconos ocultos"; })));
            Fila(p, "Elevar al pasar el mouse", "Los iconos del escritorio crecen y se levantan un poco. Funciona mientras HKT Desk esté abierto.", Interruptor(a.EscritorioEleva, v => { a.EscritorioEleva = v; Datos.Guardar(); Escritorio.Activar(v); Aviso(v ? "Los iconos del escritorio se elevan" : "Iconos del escritorio sin animación", false); }));
            Fila(p, "Tamaño en el escritorio", null, Deslizador(24, 192, Math.Max(24, Math.Min(192, tam)), " px", v => Hacer("tam", () => { Iconos.CambiarTamaño(v); return "Iconos de " + v + " px"; })));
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
            var p = Pagina("Ventanas", "Color y forma de las ventanas. Los programas que dibujan su propia barra de título, como Chrome, solo cambian en el borde y las esquinas. Funciona mientras HKT Desk esté abierto.");
            Fila(p, "Efecto genio al minimizar", "La ventana se estira y entra en su icono de la barra, como en Mac.", Interruptor(a.Genio, v => { a.Genio = v; Datos.Guardar(); Genio.Activar(v); Aviso(v ? "Minimiza una ventana para verlo" : "Vuelve la animación de Windows", false); }));
            FilaColor(p, "Barra de título", a.VentanaTitulo, true, c => { a.VentanaTitulo = c; AplicarVentanas(); });
            FilaColor(p, "Texto del título", a.VentanaTexto, true, c => { a.VentanaTexto = c; AplicarVentanas(); });
            FilaColor(p, "Borde", a.VentanaBorde, true, c => { a.VentanaBorde = c; AplicarVentanas(); });
            Fila(p, "Esquinas", null, Lista(new[] { "Original de Windows", "Rectas", "Redondeadas", "Poco redondeadas" }, a.VentanaEsquinas, i => { a.VentanaEsquinas = i; AplicarVentanas(); }));
            return p;
        }

        UIElement PaginaFondo()
        {
            var p = Pagina("Fondo de escritorio", "La misma imagen en todos los monitores.");
            if (Sistema.WallpaperEngine)
                Fila(p, "Wallpaper Engine está abierto", "Su fondo tapa el de Windows. La imagen que elijas aquí se verá cuando lo cierres.", new TextBlock());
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
            var p = Pagina("Widgets", "Viven sobre el escritorio, detrás de tus ventanas. Arrástralos y se acomodan solos en el espacio libre más cercano; tira de la esquina de abajo a la derecha para agrandarlos o achicarlos. Con clic derecho los quitas.");
            var w = new WrapPanel { Margin = new Thickness(0, 0, 0, 14) };
            foreach (var t in Widget.Tipos)
            {
                string tipo = t;
                var b = Boton("+ " + t, () =>
                {
                    string dato = null;
                    if (tipo == "Música" && a.Widgets.Any(x => x.Tipo == "Música")) { Aviso("El widget de música ya está en el escritorio.", false); return; }
                    if (tipo == "Notas" && a.Widgets.Any(x => x.Tipo == "Notas")) { Aviso("Las notas ya están en el escritorio.", false); return; }
                    if (tipo == "GitHub" && (dato = a.GitHub) == "") { Aviso("Escribe primero tu usuario de GitHub, más abajo.", true); return; }
                    if (tipo == "Foto" && (dato = Archivo("Imágenes|*.jpg;*.jpeg;*.png;*.bmp")) == null) return;
                    Widget.Agregar(tipo, dato);
                    Aviso(tipo + " agregado al escritorio", false);
                });
                b.Margin = new Thickness(0, 0, 8, 8);
                w.Children.Add(b);
            }
            p.Children.Add(w);
            var gh = new TextBox { Text = a.GitHub, Width = 190, MaxLength = 39, VerticalAlignment = VerticalAlignment.Center };
            gh.TextChanged += delegate { a.GitHub = gh.Text.Trim(); };
            gh.LostFocus += delegate { Datos.Guardar(); };
            Fila(p, "Usuario de GitHub", "Para el widget GitHub. Solo consulta repositorios públicos.", gh);
            Fila(p, "Isla de arriba", "Una isla negra en el borde de la pantalla con tu uso de Claude, la música, el procesador y la hora. Pasa el mouse para ver el detalle.", Interruptor(a.Isla, v => { a.Isla = v; Datos.Guardar(); Isla.Activar(v); if (v) Isla.Mostrar(); }));
            FilaColor(p, "Color de fondo", a.WidgetFondo, false, c => { a.WidgetFondo = c; Widget.Repintar(); Datos.Guardar(); });
            FilaColor(p, "Color del texto", a.WidgetTexto, false, c => { a.WidgetTexto = c; Widget.Repintar(); Datos.Guardar(); });
            Fila(p, "Opacidad del fondo", null, Deslizador(0, 100, a.WidgetOpacidad, " %", v => { a.WidgetOpacidad = v; Widget.Repintar(); Datos.Guardar(); }));
            Fila(p, "Fijar en su lugar", "Evita moverlos o cambiar su tamaño sin querer.", Interruptor(a.WidgetFijos, v => { a.WidgetFijos = v; Datos.Guardar(); }));
            foreach (var w0 in Widget.Abiertos.Where(x => x.Conf.Tipo == "Reloj" || x.Conf.Tipo == "Música"))
            {
                var uno = w0;
                bool esReloj = uno.Conf.Tipo == "Reloj";
                Fila(p, esReloj ? "Diseño del reloj" : "Diseño de la música", null, Lista(esReloj ? new[] { "Digital", "Análogo" } : new[] { "Pelota", "Vinilo" }, uno.Conf.Estilo == null ? 0 : 1, i => uno.Estilar(i == 0 ? null : esReloj ? "analogo" : "vinilo")));
            }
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
                Fila(p, x.Conf.Tipo, "En el escritorio", Boton("Quitar", uno.Quitar));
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
            Ventanas.Aplicar();
            VidrioBarra.Actualizar();
            Widget.Recargar();
            Escritorio.Activar(a.EscritorioEleva);
            Isla.Activar(a.Isla); Genio.Activar(a.Genio);
            Hacer("perfil", () => { Perfiles.AplicarSistema(p); return "Perfil " + p.Nombre + " aplicado"; });
            RevisarHorario();
            Ir(menu.SelectedIndex);
        }

        UIElement PaginaPerfiles()
        {
            var p = Pagina("Perfiles", "Guarda cómo está tu escritorio ahora y vuelve a ese estado con un atajo, aunque HKT Desk esté oculto. Incluye barra, tema, ventanas y widgets.");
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
                Ir(menu.SelectedIndex);
                Aviso(i < 0 ? "Perfil " + n + " guardado" : "Perfil " + n + " actualizado", false);
            });
            guardar.Margin = new Thickness(6, 0, 0, 0);
            s.Children.Add(nombre); s.Children.Add(guardar);
            Fila(p, "Guardar lo actual", "Con un nombre que ya existe, lo reemplaza.", s);
            for (int k = 0; k < a.Perfiles.Count; k++)
            {
                var uno = a.Perfiles[k];
                var b = new StackPanel { Orientation = Orientation.Horizontal };
                var borrar = Boton("Borrar", () => { a.Perfiles.Remove(uno); Datos.Guardar(); Ir(menu.SelectedIndex); Aviso("Perfil " + uno.Nombre + " borrado", false); });
                borrar.Margin = new Thickness(6, 0, 0, 0);
                b.Children.Add(Boton("Usar", () => UsarPerfil(uno))); b.Children.Add(borrar);
                Fila(p, uno.Nombre, "Ctrl + Alt + " + (k + 1), b);
            }
            return p;
        }

        void Restaurar()
        {
            if (MessageBox.Show(this, "Se deshacen todos los cambios hechos con HKT Desk y se quitan los widgets. Tus notas y perfiles se conservan.", "Restaurar Windows", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
            Widget.QuitarTodos();
            a.EscritorioEleva = false; Escritorio.Activar(false);
            a.InicioMac = false; Inicio.Activar(false);
            a.Isla = a.Genio = false; Isla.Activar(false); Genio.Activar(false);
            a.ColoresAntes = null;
            a.VentanasActivas = false; Ventanas.Aplicar();
            a.VentanaTitulo = a.VentanaTexto = a.VentanaBorde = ""; a.VentanaEsquinas = 0;
            a.TemaAuto = false; deDia = null;
            a.Vidrio = false; VidrioBarra.Actualizar();
            a.BarraActiva = false; a.BarraModo = "normal"; a.BarraLinea = true; a.BarraRadio = a.BarraMargen = 0; a.IconosElevan = false;
            Datos.Guardar();
            Hacer("restaurar", () =>
            {
                var e = Sistema.RestaurarTodo();
                try { Barra.Normal(Datos.Dll); } catch (Exception x) { e.Add("barra: " + x.Message); }
                Dispatcher.BeginInvoke(new Action(() => Ir(menu.SelectedIndex)));
                if (e.Count > 0) throw new Exception("Quedó sin restaurar: " + string.Join("; ", e));
                return "Windows quedó como estaba. Si la barra conserva algún color, reinicia Explorer.";
            });
        }
    }

    static class Estilos
    {
        public const string Xaml = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <SolidColorBrush x:Key='Fondo' Color='#14181D'/>
  <SolidColorBrush x:Key='Panel' Color='#1D232A'/>
  <SolidColorBrush x:Key='Alto' Color='#2A323B'/>
  <SolidColorBrush x:Key='Texto' Color='#EEF1F4'/>
  <SolidColorBrush x:Key='Tenue' Color='#9BA7B3'/>
  <SolidColorBrush x:Key='Acento' Color='#4FC3B0'/>
  <SolidColorBrush x:Key='Error' Color='#FF9A8B'/>
  <Style x:Key='Foco'><Setter Property='Control.Template'><Setter.Value><ControlTemplate><Rectangle Stroke='#4FC3B0' StrokeThickness='2' RadiusX='8' RadiusY='8' Margin='-3'/></ControlTemplate></Setter.Value></Setter></Style>
  <Style x:Key='Fila' TargetType='Border'>
    <Setter Property='Background' Value='{StaticResource Panel}'/><Setter Property='CornerRadius' Value='8'/>
    <Setter Property='Padding' Value='16,9'/><Setter Property='Margin' Value='0,0,0,4'/>
  </Style>
  <Style TargetType='Button'>
    <Setter Property='Foreground' Value='{StaticResource Texto}'/><Setter Property='Background' Value='{StaticResource Alto}'/>
    <Setter Property='Padding' Value='14,7'/><Setter Property='FocusVisualStyle' Value='{StaticResource Foco}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
      <Border x:Name='b' Background='{TemplateBinding Background}' CornerRadius='6' Padding='{TemplateBinding Padding}'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
      <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='#36404B'/></Trigger>
      <Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.7'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='Muestra' TargetType='Button'>
    <Setter Property='Width' Value='28'/><Setter Property='Height' Value='28'/><Setter Property='Margin' Value='0,0,5,0'/>
    <Setter Property='BorderBrush' Value='Transparent'/><Setter Property='FocusVisualStyle' Value='{StaticResource Foco}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
      <Border BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='2' CornerRadius='14' Padding='2'>
        <Border Background='{TemplateBinding Background}' BorderBrush='#55FFFFFF' BorderThickness='1' CornerRadius='11'/></Border>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='CheckBox'>
    <Setter Property='Foreground' Value='{StaticResource Texto}'/><Setter Property='FocusVisualStyle' Value='{StaticResource Foco}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='CheckBox'>
      <StackPanel Orientation='Horizontal' Background='Transparent'>
        <Border x:Name='r' Width='42' Height='22' CornerRadius='11' Background='#46515D'><Ellipse x:Name='o' Width='16' Height='16' Fill='#EEF1F4' HorizontalAlignment='Left' Margin='3,0'/></Border>
        <ContentPresenter Margin='10,0,0,0' VerticalAlignment='Center'/>
      </StackPanel>
      <ControlTemplate.Triggers><Trigger Property='IsChecked' Value='True'><Setter TargetName='r' Property='Background' Value='{StaticResource Acento}'/><Setter TargetName='o' Property='HorizontalAlignment' Value='Right'/><Setter TargetName='o' Property='Fill' Value='#14181D'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='TextBox'>
    <Setter Property='Background' Value='#14181D'/><Setter Property='Foreground' Value='{StaticResource Texto}'/><Setter Property='CaretBrush' Value='{StaticResource Texto}'/>
    <Setter Property='BorderBrush' Value='#46515D'/><Setter Property='Padding' Value='5,4'/><Setter Property='VerticalContentAlignment' Value='Center'/>
  </Style>
  <Style TargetType='ComboBoxItem'>
    <Setter Property='Foreground' Value='{StaticResource Texto}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ComboBoxItem'>
      <Border x:Name='b' Background='Transparent' CornerRadius='5' Padding='10,7'><ContentPresenter/></Border>
      <ControlTemplate.Triggers><Trigger Property='IsHighlighted' Value='True'><Setter TargetName='b' Property='Background' Value='#36404B'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='ComboBox'>
    <Setter Property='Foreground' Value='{StaticResource Texto}'/><Setter Property='Height' Value='34'/><Setter Property='FocusVisualStyle' Value='{StaticResource Foco}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ComboBox'>
      <Grid>
        <ToggleButton Focusable='False' ClickMode='Press' IsChecked='{Binding IsDropDownOpen,Mode=TwoWay,RelativeSource={RelativeSource TemplatedParent}}'>
          <ToggleButton.Template><ControlTemplate TargetType='ToggleButton'><Border Background='#2A323B' CornerRadius='6'><Path Data='M0,0 L4,4 L8,0' Stroke='#9BA7B3' StrokeThickness='1.5' HorizontalAlignment='Right' VerticalAlignment='Center' Margin='0,0,12,0'/></Border></ControlTemplate></ToggleButton.Template>
        </ToggleButton>
        <ContentPresenter Content='{TemplateBinding SelectionBoxItem}' IsHitTestVisible='False' VerticalAlignment='Center' Margin='12,0,28,0'/>
        <Popup x:Name='PART_Popup' IsOpen='{TemplateBinding IsDropDownOpen}' AllowsTransparency='True' Placement='Bottom'>
          <Border Background='#1D232A' BorderBrush='#46515D' BorderThickness='1' CornerRadius='8' Padding='4' Margin='0,4,0,0' MinWidth='{TemplateBinding ActualWidth}'><ItemsPresenter/></Border>
        </Popup>
      </Grid>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='ScrollBar'>
    <Setter Property='Width' Value='12'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>
      <Track x:Name='PART_Track' IsDirectionReversed='True'>
        <Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'><Border Background='#46515D' CornerRadius='3' Margin='3,2'/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
      </Track>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='ListBox'><Setter Property='Background' Value='Transparent'/><Setter Property='BorderThickness' Value='0'/></Style>
  <Style TargetType='ListBoxItem'>
    <Setter Property='Foreground' Value='{StaticResource Tenue}'/><Setter Property='FocusVisualStyle' Value='{StaticResource Foco}'/>
    <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ListBoxItem'>
      <Border x:Name='b' Background='Transparent' CornerRadius='7' Padding='12,9' Margin='0,0,0,2'><ContentPresenter/></Border>
      <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='#1D232A'/></Trigger>
      <Trigger Property='IsSelected' Value='True'><Setter TargetName='b' Property='Background' Value='#2A323B'/><Setter Property='Foreground' Value='{StaticResource Texto}'/></Trigger></ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
  </Style>
</ResourceDictionary>";
    }
}
