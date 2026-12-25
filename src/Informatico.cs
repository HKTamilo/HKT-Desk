using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace HKTDesk
{
    /// Modo informático: datos del equipo, herramientas de Windows y buscador de archivos grandes, en el lugar de la lista de archivos.
    partial class Lateral
    {
        [DllImport("kernel32")] static extern ulong GetTickCount64();

        Border pagina, filaInformatico;
        bool informatico;
        TextBlock encendido, direccion, aviso, estadoGrandes;
        StackPanel procesos, grandes;
        KeyValuePair<string, long>[] procesosPuestos;
        Buscador busqueda;

        void Informatico(bool v)
        {
            if (informatico == v) return;
            informatico = v;
            filaInformatico.Tag = v ? (object)true : null;
            filaInformatico.Background = v ? Tinta(0x26) : Brushes.Transparent;
            Medidor.VerProcesos = abiertos.Values.Any(x => x.informatico) || v;
            if (!v && busqueda != null) busqueda.Parar();
            pagina.Child = v ? Pagina() : null;
            pagina.Visibility = v ? Visibility.Visible : Visibility.Collapsed;
            if (v) { Medidor.Medir(Dispatcher, Escribir); Escribir(); }
            Seguir(carpeta);
            Donde(carpeta, actual);
        }

        UIElement Pagina()
        {
            var p = new StackPanel { Margin = new Thickness(18, 10, 18, 18) };
            p.Children.Add(Titulo("Tu equipo"));
            var datos = DatosEquipo();
            var lista = new StackPanel();
            foreach (var d in datos) Par(lista, d.Key, d.Value);
            encendido = Par(lista, "Encendido hace", "");
            direccion = Par(lista, "IP en tu red", "");
            var copiar = Tocable(new Border { Child = Texto("Copiar datos", 12, 0xE6), Padding = new Thickness(10, 5, 10, 6), CornerRadius = new CornerRadius(8), Background = Tinta(0x16) }, "Copiar datos", () =>
            {
                Clipboard.SetText(string.Join("\r\n", datos.Select(d => d.Key + ": " + d.Value)) + "\r\nIP en tu red: " + direccion.Text);
                Avisar("Datos copiados");
            });
            copiar.HorizontalAlignment = HorizontalAlignment.Left; copiar.Margin = new Thickness(0, 8, 0, 0);
            lista.Children.Add(copiar);
            p.Children.Add(Tarjeta(lista));

            p.Children.Add(Titulo("Herramientas de Windows"));
            var h = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            string[,] t =
            {
                { "\uE756", "Terminal como administrador", "wt.exe*" }, { "\uE772", "Dispositivos", "devmgmt.msc" }, { "\uEDA2", "Discos y particiones", "diskmgmt.msc" },
                { "\uE912", "Servicios", "services.msc" }, { "\uE7BA", "Visor de eventos", "eventvwr.msc" }, { "\uE9D9", "Monitor de recursos", "resmon.exe" },
                { "\uE946", "Información del sistema", "msinfo32.exe" }, { "\uE74C", "Programas instalados", "ms-settings:appsfeatures" }, { "\uE895", "Windows Update", "ms-settings:windowsupdate" },
                { "\uE74D", "Liberar espacio", "ms-settings:storagesense" }, { "\uE7B5", "Programas al iniciar", "ms-settings:startupapps" }, { "\uE943", "Editor del registro", "regedit.exe" }
            };
            for (int i = 0; i < t.GetLength(0); i++)
            {
                string que = t[i, 2];
                Boton(h, t[i, 0], t[i, 1], () => { if (que.EndsWith("*")) ComoAdministrador(que.TrimEnd('*')); else Lanzar(que, null); });
            }
            p.Children.Add(h);

            p.Children.Add(Titulo("Lo que más memoria usa"));
            procesos = new StackPanel(); procesosPuestos = null;
            p.Children.Add(Tarjeta(procesos));

            p.Children.Add(Titulo("Red"));
            var red = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            Boton(red, "\uE701", "Probar conexión", Probar);
            Boton(red, "\uE72C", "Vaciar DNS", VaciarDns);
            Boton(red, "\uE839", "Conexiones de red", () => Lanzar("ncpa.cpl", null));
            p.Children.Add(red);
            aviso = Texto("", 12.5, 0xD0); aviso.Margin = new Thickness(2, 4, 0, 0); aviso.TextWrapping = TextWrapping.Wrap;
            p.Children.Add(aviso);

            p.Children.Add(Titulo("Archivos grandes"));
            var donde = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            if (Directory.Exists(actual)) Boton(donde, "\uE8B7", "En esta carpeta", () => Buscar(actual));
            Boton(donde, "\uE77B", "En mi usuario", () => Buscar(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)));
            foreach (var d in Medidor.Fijos()) { string raiz = d; Boton(donde, "\uEDA2", "En todo " + d.Substring(0, 2), () => Buscar(raiz)); }
            p.Children.Add(donde);
            estadoGrandes = Texto("Solo los muestra. Al pulsar uno, te lleva a su carpeta.", 12.5, 0xB4); estadoGrandes.Margin = new Thickness(2, 4, 0, 0);
            p.Children.Add(estadoGrandes);
            grandes = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            p.Children.Add(grandes);

            var rollo = new ScrollViewer { Content = p, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
            rollo.Resources.Add(typeof(System.Windows.Controls.Primitives.ScrollBar), System.Windows.Markup.XamlReader.Parse(Barra.Replace("COLOR", claro ? "#50000000" : "#50FFFFFF")));
            return rollo;
        }

        const string Barra = @"<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ScrollBar'>
  <Setter Property='Width' Value='10'/><Setter Property='MinWidth' Value='10'/>
  <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>
    <Track x:Name='PART_Track' IsDirectionReversed='True' Margin='0,8,3,10'><Track.Thumb><Thumb><Thumb.Template><ControlTemplate TargetType='Thumb'><Border Background='Transparent'><Border Width='5' CornerRadius='2.5' Background='COLOR'/></Border></ControlTemplate></Thumb.Template></Thumb></Track.Thumb></Track>
  </ControlTemplate></Setter.Value></Setter></Style>";

        TextBlock Titulo(string s) { var t = Texto(s, 14, 0xFF); t.FontWeight = FontWeights.SemiBold; t.Margin = new Thickness(2, 14, 0, 0); return t; }

        TextBlock Par(Panel p, string nombre, string valor)
        {
            var d = new DockPanel { Margin = new Thickness(0, 2, 0, 3) };
            var n = Texto(nombre, 12.5, 0xB4); n.Width = 130;
            var v = Texto(valor, 12.5, 0xF2);
            d.Children.Add(n); d.Children.Add(v);
            p.Children.Add(d);
            return v;
        }

        void Boton(Panel p, string glifo, string nombre, Action f)
        {
            var d = new DockPanel { Margin = new Thickness(11, 9, 11, 9) };
            var g = Glifo(glifo, 15); g.Margin = new Thickness(0, 0, 9, 0);
            d.Children.Add(g); d.Children.Add(Texto(nombre, 12.5, 0xF2));
            var b = Tocable(new Border { Child = d, CornerRadius = new CornerRadius(9), Background = Tinta(claro ? (byte)0x0C : (byte)0x14) }, nombre, f);
            b.Margin = new Thickness(0, 0, 8, 8);
            p.Children.Add(b);
        }

        void Avisar(string s) { if (aviso != null) aviso.Text = s; }

        static KeyValuePair<string, string>[] DatosEquipo()
        {
            Func<string, string, string> r = (k, n) => { var v = Registry.GetValue(@"HKEY_LOCAL_MACHINE\" + k, n, null); return v == null ? "" : v.ToString().Trim(); };
            const string W = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
            int build;
            int.TryParse(r(W, "CurrentBuild"), out build);
            string edicion = r(W, "EditionID");
            return new[]
            {
                new KeyValuePair<string, string>("Nombre", Environment.MachineName),
                new KeyValuePair<string, string>("Windows", (build >= 22000 ? "11 " : "10 ") + (edicion == "Professional" ? "Pro" : edicion == "Core" ? "Home" : edicion) + " " + r(W, "DisplayVersion") + " (" + build + ")"),
                new KeyValuePair<string, string>("Procesador", r(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString")),
                new KeyValuePair<string, string>("Memoria", Math.Round(Medidor.MemoriaTotal() / 1073741824.0) + " GB"),
                new KeyValuePair<string, string>("Gráfica", r(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}\0000", "DriverDesc"))
            };
        }

        void EscribirInformatico()
        {
            if (!informatico) return;
            var t = TimeSpan.FromMilliseconds(GetTickCount64());
            encendido.Text = t.TotalDays >= 1 ? (int)t.TotalDays + (t.TotalDays < 2 ? " día " : " días ") + t.Hours + " h" : t.Hours > 0 ? t.Hours + " h " + t.Minutes + " min" : t.Minutes + " min";
            direccion.Text = Medidor.Ip == "" ? "Sin conexión" : Medidor.Ip;
            var lista = Medidor.Procesos;
            if (lista == procesosPuestos) return;
            procesosPuestos = lista;
            procesos.Children.Clear();
            if (lista.Length == 0) procesos.Children.Add(Texto("Midiendo…", 12.5, 0xB4));
            foreach (var x in lista)
            {
                var d = new DockPanel { Margin = new Thickness(0, 2, 0, 3) };
                var v = Texto(Tamaño(x.Value), 12.5, 0xF2); DockPanel.SetDock(v, Dock.Right);
                d.Children.Add(v); d.Children.Add(Texto(x.Key, 12.5, 0xF2));
                procesos.Children.Add(d);
            }
        }

        static string Tamaño(long b)
        {
            return b >= 1073741824 ? (b / 1073741824.0).ToString("0.0", Cl) + " GB" : Math.Round(b / 1048576.0) + " MB";
        }

        // ---------- red ----------
        void Probar()
        {
            Avisar("Probando…");
            ThreadPool.QueueUserWorkItem(delegate
            {
                string r;
                try
                {
                    var t = new List<long>();
                    using (var p = new Ping())
                        for (int i = 0; i < 4; i++) { var x = p.Send("1.1.1.1", 1500); if (x.Status == IPStatus.Success) t.Add(x.RoundtripTime); }
                    r = t.Count == 0 ? "Sin respuesta de internet" : "Con internet. Demora " + Math.Round(t.Average()) + " ms" + (t.Count < 4 ? ", se perdieron " + (4 - t.Count) + " de 4" : "");
                }
                catch (PingException) { r = "Sin conexión a internet"; }
                Dispatcher.BeginInvoke(new Action(() => Avisar(r)));
            });
        }

        void VaciarDns()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                bool bien = false;
                try
                {
                    using (var p = Process.Start(new ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory, "ipconfig.exe"), "/flushdns") { UseShellExecute = false, CreateNoWindow = true }))
                        bien = p.WaitForExit(8000) && p.ExitCode == 0;
                }
                catch (System.ComponentModel.Win32Exception) { }
                Dispatcher.BeginInvoke(new Action(() => Avisar(bien ? "DNS vaciado" : "No se pudo vaciar el DNS")));
            });
        }

        static void ComoAdministrador(string programa) { Process.Start(new ProcessStartInfo(programa) { UseShellExecute = true, Verb = "runas" }); }

        // ---------- archivos grandes ----------
        void Buscar(string donde)
        {
            if (busqueda != null) busqueda.Parar();
            var b = busqueda = new Buscador();
            grandes.Children.Clear();
            var reloj = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            Action pintar = () =>
            {
                bool lista = b.Lista;
                var r = b.Mayores();
                estadoGrandes.Text = !lista ? "Buscando en " + donde + "… " + b.Vistos.ToString("N0", Cl) + " archivos" : r.Length == 0 ? "No hay archivos de más de 10 MB" : "Los más grandes de " + b.Vistos.ToString("N0", Cl) + " archivos";
                grandes.Children.Clear();
                foreach (var x in r.Take(lista ? 30 : 8)) Grande(x.Key, x.Value);
            };
            reloj.Tick += delegate
            {
                if (busqueda != b || !informatico) { reloj.Stop(); return; }
                if (b.Lista) reloj.Stop();
                pintar();
            };
            b.Partir(donde);
            pintar();
            reloj.Start();
        }

        void Grande(string ruta, long tam)
        {
            var d = new DockPanel { Margin = new Thickness(10, 6, 10, 6) };
            var v = Texto(Tamaño(tam), 12.5, 0xFF); v.FontWeight = FontWeights.SemiBold; v.Width = 74; v.TextAlignment = TextAlignment.Right;
            DockPanel.SetDock(v, Dock.Right);
            var s = new StackPanel();
            int corte = ruta.LastIndexOf('\\'); // Path no admite rutas de más de 260 letras
            s.Children.Add(Texto(ruta.Substring(corte + 1), 12.5, 0xF2));
            s.Children.Add(Texto(ruta.Substring(0, corte), 11, 0x96));
            d.Children.Add(v); d.Children.Add(s);
            var b = Tocable(d, ruta.Substring(corte + 1), () => Mostrar(ruta));
            b.ToolTip = ruta;
            grandes.Children.Add(b);
        }

        /// Va a la carpeta del archivo y lo deja elegido.
        void Mostrar(string ruta)
        {
            int corte = ruta.LastIndexOf('\\');
            string dir = ruta.Substring(0, corte < 3 ? 3 : corte), n = ruta.Substring(corte + 1);
            Informatico(false);
            Explorador.EnPestana(carpeta, w =>
            {
                w.Navigate2(dir);
                for (int i = 0; i < 20; i++)
                {
                    Thread.Sleep(120);
                    if (!string.Equals((string)w.Document.Folder.Self.Path, dir, StringComparison.OrdinalIgnoreCase)) continue;
                    dynamic x = w.Document.Folder.ParseName(n);
                    if (x != null) w.Document.SelectItem(x, 1 | 4 | 8 | 16);
                    return;
                }
            });
        }
    }

    /// Recorre carpetas sin abrir los archivos y guarda los más pesados.
    class Buscador
    {
        volatile bool parar, lista;
        long vistos;
        readonly List<KeyValuePair<string, long>> mayores = new List<KeyValuePair<string, long>>();
        public bool Lista { get { return lista; } }
        public long Vistos { get { return Interlocked.Read(ref vistos); } }
        public void Parar() { parar = true; }
        public KeyValuePair<string, long>[] Mayores() { lock (mayores) return mayores.OrderByDescending(x => x.Value).ToArray(); }

        public void Partir(string donde)
        {
            new Thread(() => { try { Recorrer(donde); } finally { lista = true; } }) { IsBackground = true, Priority = ThreadPriority.BelowNormal }.Start();
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 4)]
        struct Hallado
        {
            public uint Atributos; public long Creado, Usado, Escrito; public uint Alto, Bajo, a, b;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Nombre;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string Corto;
        }
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr FindFirstFileEx(string f, int nivel, out Hallado d, int que, IntPtr filtro, int extra);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern bool FindNextFile(IntPtr h, out Hallado d);
        [DllImport("kernel32")] static extern bool FindClose(IntPtr h);

        /// Directo a Windows: pide muchos nombres de una vez y admite rutas de más de 260 letras, como las de node_modules.
        void Recorrer(string donde)
        {
            var faltan = new Stack<string>();
            faltan.Push(donde.TrimEnd('\\'));
            while (faltan.Count > 0 && !parar)
            {
                string dir = faltan.Pop();
                Hallado d;
                IntPtr h = FindFirstFileEx((dir.StartsWith(@"\\") ? @"\\?\UNC" + dir.Substring(1) : @"\\?\" + dir) + @"\*", 1, out d, 0, IntPtr.Zero, 2);
                if (h == new IntPtr(-1)) continue; // sin permiso, de otro usuario o recién borrada
                try
                {
                    do
                    {
                        bool enlace = (d.Atributos & 0x400) != 0;
                        if ((d.Atributos & 0x10) != 0) { if (!enlace && d.Nombre != "." && d.Nombre != "..") faltan.Push(dir + "\\" + d.Nombre); continue; }
                        Interlocked.Increment(ref vistos);
                        long tam = (long)d.Alto << 32 | d.Bajo;
                        if ((d.Atributos & (0x1000 | 0x400000)) != 0 || tam < 10485760) continue; // los que están solo en la nube no ocupan espacio
                        lock (mayores)
                        {
                            mayores.Add(new KeyValuePair<string, long>(dir + "\\" + d.Nombre, tam));
                            if (mayores.Count < 200) continue;
                            var q = mayores.OrderByDescending(y => y.Value).Take(40).ToList();
                            mayores.Clear(); mayores.AddRange(q);
                        }
                    }
                    while (!parar && FindNextFile(h, out d));
                }
                finally { FindClose(h); }
            }
        }
    }
}
