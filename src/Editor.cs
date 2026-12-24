using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace HKTDesk
{
    /// Editor de un widget: diseño, color, fondo, letra y qué mostrar. Cada cambio se ve al instante.
    public partial class Principal
    {
        Window editor;

        internal void Personalizar(Widget w)
        {
            if (editor != null) editor.Close();
            var c = w.Conf;
            var e = editor = new Window
            {
                Title = "HKT Desk · Personalizar", WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Topmost = true,
                Width = 376, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.Manual, UseLayoutRounding = true, FontFamily = FontFamily, FontSize = FontSize, Foreground = Pincel("Texto"), Resources = Resources
            };
            bool cerrado = false;
            e.Closing += delegate { cerrado = true; };
            Action cerrar = () => { if (!cerrado) e.Close(); };
            e.Closed += delegate { if (editor == e) editor = null; };
            e.PreviewKeyDown += (s, k) => { if (k.Key == Key.Escape) cerrar(); };
            var dentro = new StackPanel();
            var caja = new Border { Child = dentro, Margin = new Thickness(22), Padding = new Thickness(18, 15, 18, 18), CornerRadius = new CornerRadius(20), Background = Pincel("Flotante"), BorderBrush = Pincel("Borde"), BorderThickness = new Thickness(1), Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Direction = 270, Opacity = 0.35 } };
            e.Content = caja;

            Action armar = null;
            Action<Action> cambiar = f => { f(); var v = Widget.Abiertos.FirstOrDefault(x => x.Conf == c); if (v == null) { cerrar(); return; } v.Rehacer(); armar(); };
            Action<string> rotulo = s => dentro.Children.Add(new TextBlock { Text = s, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Pincel("Tenue"), Margin = new Thickness(2, 14, 0, 7) });
            Func<WrapPanel> fila = () => { var x = new WrapPanel { Margin = new Thickness(0, 0, -6, -6) }; dentro.Children.Add(x); return x; };
            Action<WrapPanel, string, bool, FontFamily, Action> ficha = (p, s, si, letra, f) =>
            {
                var b = new Button { Content = s, Padding = new Thickness(12, 5, 12, 6), Margin = new Thickness(0, 0, 6, 6) };
                if (letra != null) b.FontFamily = letra;
                if (si) b.Style = (Style)Resources["Principal"];
                AutomationProperties.SetItemStatus(b, si ? "elegido" : "");
                b.Click += delegate { cambiar(f); };
                p.Children.Add(b);
            };

            armar = () =>
            {
                dentro.Children.Clear();
                var cab = new DockPanel();
                var x = new Button { Content = "\uE711", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 11, Padding = new Thickness(8, 7, 8, 7) };
                AutomationProperties.SetName(x, "Cerrar"); x.Click += delegate { cerrar(); };
                DockPanel.SetDock(x, Dock.Right); cab.Children.Add(x);
                cab.Children.Add(new TextBlock { Text = c.Tipo, FontSize = 17, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0) });
                cab.Background = Brushes.Transparent; cab.MouseLeftButtonDown += delegate { if (Mouse.LeftButton == MouseButtonState.Pressed) e.DragMove(); };
                dentro.Children.Add(cab);

                var d = Widget.Diseños(c.Tipo);
                if (d.Length > 0)
                {
                    rotulo("Diseño"); var p = fila();
                    for (int i = 0; i < d.Length; i += 2) { string k = d[i + 1]; ficha(p, d[i], c.Estilo == k, null, () => { c.Estilo = k; if (c.Tipo == "Letra") c.Fuente = null; if (k == "tarjeta" && c.Dato == null) c.Dato = "caratula"; }); }
                }
                if (c.Tipo != "Foto")
                {
                    rotulo("Color"); var p = fila();
                    foreach (string q in new[] { null, "FFFFFF", "A9C7FF", "5AB4FF", "4FE0D2", "5FE08A", "FFD35A", "FF9F4A", "FF6B6B", "FF7AC6", "B794FF", "1C1C1E" })
                    {
                        string k = q;
                        var b = new Button { Style = (Style)Resources["Muestra"], Background = k == null ? (Brush)new LinearGradientBrush(Widget.Rgb("FFFFFF"), Widget.Rgb("8A8A92"), 45) : new SolidColorBrush(Widget.Rgb(k)), ToolTip = k == null ? "El de los ajustes" : "#" + k, BorderBrush = c.Color == k ? Pincel("Acento") : Brushes.Transparent, Margin = new Thickness(0, 0, 3, 6) };
                        AutomationProperties.SetName(b, k == null ? "Color de los ajustes" : "Color #" + k);
                        b.Click += delegate { cambiar(() => c.Color = k); };
                        p.Children.Add(b);
                    }
                    rotulo("Letra"); p = fila();
                    string suya = Widget.FuenteDe(c);
                    var fuentes = new List<string> { "Rubik", "Segoe UI Variable Display", "Bahnschrift", "Georgia", "Cascadia Code", "Impact", "Ink Free", "Segoe Print" };
                    if (!fuentes.Contains(suya)) fuentes.Add(suya);
                    foreach (string q in fuentes) { string k = q; ficha(p, k == "Segoe UI Variable Display" ? "Windows" : k, suya == k, Widget.Familia(k), () => c.Fuente = k); }
                    var otra = new ComboBox { Width = 296, Margin = new Thickness(0, 4, 0, 6), MaxDropDownHeight = 320 };
                    AutomationProperties.SetName(otra, "Otra letra instalada");
                    otra.Items.Add("Otra letra instalada…");
                    foreach (string n in Fonts.SystemFontFamilies.Select(f => f.Source).OrderBy(n => n)) otra.Items.Add(n);
                    otra.SelectedIndex = 0;
                    otra.SelectionChanged += delegate { if (otra.SelectedIndex > 0) { string k = (string)otra.SelectedItem; Dispatcher.BeginInvoke(new Action(() => cambiar(() => c.Fuente = k))); } };
                    p.Children.Add(otra);
                }
                rotulo("Fondo"); var pf = fila();
                ficha(pf, "Como los demás", c.Fondo == null, null, () => c.Fondo = null);
                ficha(pf, "Sin fondo", c.Fondo == "ninguno", null, () => c.Fondo = "ninguno");
                ficha(pf, "Sólido", c.Fondo == "solido", null, () => c.Fondo = "solido");
                if (c.Tipo == "Reloj" && c.Estilo != "analogo")
                {
                    rotulo("Mostrar"); var p = fila();
                    ficha(p, "Fecha", !c.SinFecha, null, () => c.SinFecha = !c.SinFecha);
                    ficha(p, "Segundos", c.Segundos, null, () => c.Segundos = !c.Segundos);
                }
                if (c.Tipo == "Música" && c.Estilo == "tarjeta")
                {
                    rotulo("Mostrar"); var p = fila();
                    ficha(p, "Controles", !c.SinControles, null, () => c.SinControles = !c.SinControles);
                    ficha(p, "Carátula de fondo", c.Dato == "caratula", null, () => c.Dato = c.Dato == "caratula" ? null : "caratula");
                }
                rotulo("Perspectiva"); dentro.Children.Add(Palanca(c)); var pp = fila();
                foreach (var q in new[] { new { N = "Recto", G = 0.0, V = 0.0 }, new { N = "Izquierda", G = -24.0, V = 0.0 }, new { N = "Derecha", G = 24.0, V = 0.0 }, new { N = "Arriba", G = 0.0, V = 24.0 }, new { N = "Abajo", G = 0.0, V = -24.0 } }) { double g = q.G, v = q.V; ficha(pp, q.N, Math.Abs(c.Giro - g) < 0.5 && Math.Abs(c.Vuelco - v) < 0.5, null, () => { c.Giro = g; c.Vuelco = v; }); }
                rotulo("Tamaño"); var pt = fila();
                foreach (var q in new[] { new { N = "Pequeño", E = 0.8 }, new { N = "Mediano", E = 1.0 }, new { N = "Grande", E = 1.4 }, new { N = "Enorme", E = 2.0 } }) { double k = q.E; ficha(pt, q.N, Math.Abs(c.Escala - k) < 0.01, null, () => c.Escala = k); }
            };
            armar();

            // Al lado del widget, del lado donde haya espacio.
            var area = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)(w.Left + w.ActualWidth / 2), (int)(w.Top + w.ActualHeight / 2))).WorkingArea;
            e.Left = w.Left + w.ActualWidth + e.Width < area.Right ? w.Left + w.ActualWidth - 8 : w.Left - e.Width + 8;
            e.Left = Math.Max(area.Left, Math.Min(area.Right - e.Width, e.Left)); e.Top = w.Top - 22;
            e.SizeChanged += delegate { e.Top = Math.Max(area.Top, Math.Min(area.Bottom - e.ActualHeight, e.Top)); };
            e.Show(); e.Activate();
            e.Deactivated += delegate { cerrar(); };
        }
    }
}
