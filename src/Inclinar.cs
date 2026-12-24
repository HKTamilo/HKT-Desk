using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace HKTDesk
{
    /// Widgets en perspectiva: el contenido se dibuja sobre un plano girado y sigue respondiendo a los clics.
    public partial class Widget
    {
        public const double GiroMax = 45;
        [DllImport("user32")] static extern short GetAsyncKeyState(int tecla);

        Viewport3D escena;
        Grid soporte;
        MeshGeometry3D plano;
        AxisAngleRotation3D ejeX, ejeY;
        TranslateTransform3D centro;

        bool Inclinado { get { return Math.Abs(Conf.Giro) >= 0.5 || Math.Abs(Conf.Vuelco) >= 0.5; } }

        /// Grados hacia donde mira: a la derecha y hacia arriba son positivos.
        public void Inclinar(double giro, double vuelco)
        {
            bool antes = Inclinado;
            Conf.Giro = Math.Round(Math.Max(-GiroMax, Math.Min(GiroMax, giro)), 1);
            Conf.Vuelco = Math.Round(Math.Max(-GiroMax, Math.Min(GiroMax, vuelco)), 1);
            if (antes != Inclinado) { Montar(); Estilo(); Desenfocar(); }
            else Proyectar();
            if (!guardar.IsEnabled) guardar.Start();
        }

        /// Pone el contenido directo en la ventana o sobre el plano girado.
        void Montar()
        {
            if (Inclinado == (escena != null)) { Proyectar(); return; }
            if (!Inclinado)
            {
                soporte.Children.Clear();
                ((Viewport2DVisual3D)escena.Children[1]).Visual = null;
                escena = null; soporte = null;
                Content = marco;
                return;
            }
            Content = null;
            soporte = new Grid();
            // Dentro del plano no llega la herencia de la ventana.
            soporte.SetBinding(TextElement.ForegroundProperty, new Binding("Foreground") { Source = this });
            soporte.SetBinding(TextElement.FontFamilyProperty, new Binding("FontFamily") { Source = this });
            soporte.SetBinding(TextElement.FontSizeProperty, new Binding("FontSize") { Source = this });
            soporte.Children.Add(marco);
            plano = new MeshGeometry3D { TextureCoordinates = new PointCollection { new Point(0, 0), new Point(0, 1), new Point(1, 1), new Point(1, 0) }, TriangleIndices = new System.Windows.Media.Int32Collection { 0, 1, 2, 0, 2, 3 } };
            ejeX = new AxisAngleRotation3D(new Vector3D(1, 0, 0), 0); ejeY = new AxisAngleRotation3D(new Vector3D(0, 1, 0), 0); centro = new TranslateTransform3D();
            var giros = new Transform3DGroup();
            giros.Children.Add(new RotateTransform3D(ejeY)); giros.Children.Add(new RotateTransform3D(ejeX)); giros.Children.Add(centro);
            var material = new DiffuseMaterial(Brushes.White);
            Viewport2DVisual3D.SetIsVisualHostMaterial(material, true);
            escena = new Viewport3D { ClipToBounds = false };
            escena.Children.Add(new ModelVisual3D { Content = new AmbientLight(Colors.White) });
            escena.Children.Add(new Viewport2DVisual3D { Geometry = plano, Material = material, Visual = soporte, Transform = giros });
            soporte.SizeChanged += delegate { Proyectar(); };
            Content = escena;
            Proyectar();
        }

        /// Gira el plano y lo achica lo justo para que quepa en sus casillas.
        void Proyectar()
        {
            if (escena == null) return;
            double w = soporte.ActualWidth, h = soporte.ActualHeight;
            if (w < 1 || h < 1) { w = medida.Width; h = medida.Height; }
            if (w < 1 || h < 1) return;
            escena.Width = w; escena.Height = h;
            double d = 1.9 * Math.Max(w, h), a = Conf.Giro * Math.PI / 180, b = -Conf.Vuelco * Math.PI / 180;
            double k = 1, cx = 0, cy = 0;
            for (int i = 0; i < 12; i++)
            {
                double x0 = double.MaxValue, x1 = double.MinValue, y0 = x0, y1 = x1;
                foreach (int sx in new[] { -1, 1 })
                    foreach (int sy in new[] { -1, 1 })
                    {
                        double x = sx * w * k / 2, y = sy * h * k / 2, z = -x * Math.Sin(a);
                        x *= Math.Cos(a);
                        double y2 = y * Math.Cos(b) - z * Math.Sin(b), z2 = y * Math.Sin(b) + z * Math.Cos(b), f = d / (d - z2);
                        double px = (x + cx) * f, py = (y2 + cy) * f;
                        x0 = Math.Min(x0, px); x1 = Math.Max(x1, px); y0 = Math.Min(y0, py); y1 = Math.Max(y1, py);
                    }
                cx -= (x0 + x1) / 2; cy -= (y0 + y1) / 2;
                k = Math.Min(1, k * Math.Min((w - 2) / (x1 - x0), (h - 2) / (y1 - y0)));
            }
            ejeY.Angle = Conf.Giro; ejeX.Angle = -Conf.Vuelco;
            centro.OffsetX = cx; centro.OffsetY = cy;
            double mx = w * k / 2, my = h * k / 2;
            plano.Positions = new Point3DCollection { new Point3D(-mx, my, 0), new Point3D(-mx, -my, 0), new Point3D(mx, -my, 0), new Point3D(mx, my, 0) };
            escena.Camera = new PerspectiveCamera(new Point3D(0, 0, d), new Vector3D(0, 0, -1), new Vector3D(0, 1, 0), 2 * Math.Atan(w / 2 / d) * 180 / Math.PI) { NearPlaneDistance = 1, FarPlaneDistance = d * 4 };
        }

        /// Con Ctrl apretado, arrastrar inclina en vez de mover.
        bool EmpezarInclinar(MouseEventArgs e)
        {
            if ((GetAsyncKeyState(0x11) & 0x8000) == 0) return false;
            var inicio = PuntoPantalla(e); double g = Conf.Giro, v = Conf.Vuelco; bool plana = !Inclinado;
            MouseEventHandler mueve = (s, x) => { var p = PuntoPantalla(x) - inicio; Inclinar(g + p.X * 0.25, v - p.Y * 0.25); };
            MouseButtonEventHandler suelta = (s, x) => ReleaseMouseCapture();
            MouseEventHandler fin = null;
            fin = (s, x) =>
            {
                if (IsMouseCaptured) return;
                MouseMove -= mueve; MouseLeftButtonUp -= suelta; LostMouseCapture -= fin; Cursor = null;
                TerminarInclinar(plana);
            };
            if (!CaptureMouse()) return true;
            Cursor = Cursors.SizeAll;
            MouseMove += mueve; MouseLeftButtonUp += suelta; LostMouseCapture += fin;
            return true;
        }

        /// La carátula de la tarjeta sigue las esquinas del marco, que cambian sin el vidrio.
        internal void TerminarInclinar(bool eraPlana)
        {
            Datos.Guardar();
            if (Conf.Estilo == "tarjeta" && eraPlana == Inclinado && Datos.A.Vidrio) Rehacer();
        }
    }

    public partial class Principal
    {
        /// Superficie para girar el widget arrastrando; cada movimiento se ve en el escritorio.
        FrameworkElement Palanca(WidgetConf c)
        {
            const double W = 292, H = 104, R = 9;
            Func<Widget> suyo = () => Widget.Abiertos.FirstOrDefault(x => x.Conf == c);
            var l = new Canvas { Width = W, Height = H, Background = Brushes.Transparent, Cursor = Cursors.SizeAll, ClipToBounds = true };
            foreach (bool v in new[] { true, false })
            {
                var r = new Border { Background = Pincel("Separador"), Width = v ? 1 : W, Height = v ? H : 1 };
                Canvas.SetLeft(r, v ? W / 2 : 0); Canvas.SetTop(r, v ? 0 : H / 2); l.Children.Add(r);
            }
            var punto = new System.Windows.Shapes.Ellipse { Width = 2 * R, Height = 2 * R, Fill = Pincel("Acento") };
            l.Children.Add(punto);
            Action pintar = () => { Canvas.SetLeft(punto, W / 2 - R + c.Giro / Widget.GiroMax * (W / 2 - R)); Canvas.SetTop(punto, H / 2 - R - c.Vuelco / Widget.GiroMax * (H / 2 - R)); };
            pintar();
            Action<Point> ir = p =>
            {
                double g = (p.X - W / 2) / (W / 2 - R) * Widget.GiroMax, v = (H / 2 - p.Y) / (H / 2 - R) * Widget.GiroMax;
                if (Math.Abs(g) < 3) g = 0; if (Math.Abs(v) < 5) v = 0; // cerca del centro queda recto
                var w = suyo(); if (w != null) w.Inclinar(g, v);
                pintar();
            };
            bool plana = true;
            l.MouseLeftButtonDown += (s, e) => { e.Handled = true; plana = c.Giro == 0 && c.Vuelco == 0; if (l.CaptureMouse()) ir(e.GetPosition(l)); };
            l.MouseMove += (s, e) => { if (l.IsMouseCaptured) ir(e.GetPosition(l)); };
            l.MouseLeftButtonUp += delegate { l.ReleaseMouseCapture(); };
            l.LostMouseCapture += delegate { var w = suyo(); if (w != null) w.TerminarInclinar(plana); };
            var b = new Border { Child = l, CornerRadius = new CornerRadius(12), Background = Pincel("Encima"), Width = W, Height = H, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8), ToolTip = "Arrastra para girar el widget" };
            AutomationProperties.SetName(b, "Inclinación");
            return b;
        }
    }
}
