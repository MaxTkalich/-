using HelixToolkit.Wpf;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Microsoft.Win32;

namespace MinimalSTLSlicer3D
{
    //  КЛАС ТРИКУТНИКА (основа STL моделі)
    public class Triangle
    {
        public Point3D V1; // перша вершина
        public Point3D V2; // друга вершина
        public Point3D V3; // третя вершина
        public Vector3D Normal;
    }

    //  КЛАС СЕГМЕНТА (перетин площини з трикутником)
    public class Segment
    {
        public Point P1; // перша точка
        public Point P2; // друга точка
    }

    public partial class MainWindow : Window
    {
        bool showWireframe = false;
        LinesVisual3D wireframe;
        //  режим: 3D або slicing
        bool is3DMode = true;
        // режим: авто-плей
        bool isPlaying = false;
        //  поточний шар
        int currentLayer = 0;

        int visibleSupportsCount = 0;

        //  всі шари (кожен шар = список сегментів)
        List<List<Segment>> layers;
        List<Triangle> triangles;
        double supportThreshold = 0.5;
        List<LinesVisual3D> supportVisuals = new List<LinesVisual3D>();

        public MainWindow()
        {
            InitializeComponent(); // ініціалізація UI
            LoadModel("Pod_vA2026.stl"); // завантаження моделі
            this.KeyDown += MainWindow_KeyDown;
        }

        //  ЗАВАНТАЖЕННЯ ТА ВІДОБРАЖЕННЯ 3D МОДЕЛІ
        void LoadModel(string path)
        {
            view3D.Children.Clear();
            wireframe = null;
            view3D.Children.Add(new SunLight());

            triangles = LoadSTL(path);

            var meshBuilder = new MeshBuilder();

            foreach (var t in triangles)
                meshBuilder.AddTriangle(t.V1, t.V2, t.V3);

            var mesh = meshBuilder.ToMesh();

            var material = MaterialHelper.CreateMaterial(Colors.LightGreen);
            var model = new GeometryModel3D(mesh, material);
            model.BackMaterial = material;

            view3D.Children.Add(new ModelVisual3D { Content = model });

            view3D.Children.Add(new CoordinateSystemVisual3D());

            layers = Slice(triangles, 1.0);

            currentLayer = 0;

            AddSupports();
            Draw3DSupports();
        }
        private void LoadFile_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog();

            dialog.Filter = "STL files (*.stl)|*.stl";
            dialog.Title = "Виберіть STL файл";

            if (dialog.ShowDialog() == true)
            {
                LoadModel(dialog.FileName);
            }
        }
        private void MainWindow_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (layers == null || layers.Count == 0) return;

            if (e.Key == System.Windows.Input.Key.Right)
            {
                currentLayer = (currentLayer + 1) % layers.Count;
                DrawSlice();
            }
            else if (e.Key == System.Windows.Input.Key.Left)
            {
                currentLayer--;
                if (currentLayer < 0)
                    currentLayer = layers.Count - 1;

                DrawSlice();
            }
        }
        private async void Play_Click(object sender, RoutedEventArgs e)
        {
            if (layers == null || layers.Count == 0) return;

            isPlaying = true;

            for (int i = currentLayer; i < layers.Count; i++)
            {
                if (!isPlaying) break;

                currentLayer = i;
                DrawSlice();

                await Task.Delay(100); // швидкість анімації
            }

            isPlaying = false;
        }
        private void Stop_Click(object sender, RoutedEventArgs e)
        {
            isPlaying = false;
        }
        List<Point3D> supportPoints = new List<Point3D>();
        void AddSupports()
        {
            if (triangles == null) return;
            supportPoints.Clear();

            foreach (var t in triangles)
            {
                // 🔥 якщо поверхня "висить"
                if (t.Normal.Z < supportThreshold)
                {
                    double cx = (t.V1.X + t.V2.X + t.V3.X) / 3;
                    double cy = (t.V1.Y + t.V2.Y + t.V3.Y) / 3;
                    double cz = (t.V1.Z + t.V2.Z + t.V3.Z) / 3;

                    supportPoints.Add(new Point3D(cx, cy, cz));
                }
            }
        }
        void DrawPreview()
        {
            previewCanvas.Children.Clear();

            if (layers == null || layers.Count == 0) return;

            var layer = layers[currentLayer];
            if (layer == null || layer.Count == 0)
                return;

            //  збираємо точки
            var points = layer.SelectMany(s => new[] { s.P1, s.P2 });

            double minX = points.Min(p => p.X);
            double maxX = points.Max(p => p.X);
            double minY = points.Min(p => p.Y);
            double maxY = points.Max(p => p.Y);

            double width = maxX - minX;
            double height = maxY - minY;

            //  авто масштаб
            double scaleX = previewCanvas.ActualWidth / width;
            double scaleY = previewCanvas.ActualHeight / height;
            double scale = Math.Min(scaleX, scaleY) * 0.8;

            //  центр моделі
            double centerX = (minX + maxX) / 2;
            double centerY = (minY + maxY) / 2;

            double canvasCenterX = previewCanvas.ActualWidth / 2;
            double canvasCenterY = previewCanvas.ActualHeight / 2;

            foreach (var seg in layer)
            {
                var line = new System.Windows.Shapes.Line
                {
                    X1 = (seg.P1.X - centerX) * scale + canvasCenterX,
                    Y1 = -(seg.P1.Y - centerY) * scale + canvasCenterY,

                    X2 = (seg.P2.X - centerX) * scale + canvasCenterX,
                    Y2 = -(seg.P2.Y - centerY) * scale + canvasCenterY,

                    Stroke = Brushes.Black,
                    StrokeThickness = 1
                };

                previewCanvas.Children.Add(line);
            }
        }
        //  ПЕРЕМИКАННЯ МІЖ 3D І 2D
        private void SwitchMode_Click(object sender, RoutedEventArgs e)
        {
            is3DMode = !is3DMode;

            view3D.Visibility = is3DMode ? Visibility.Visible : Visibility.Hidden;
            sliceCanvas.Visibility = is3DMode ? Visibility.Hidden : Visibility.Visible;

            if (!is3DMode)
                DrawSlice();
        }

        //  ПЕРЕХІД ДО НАСТУПНОГО ШАРУ
        private void NextLayer_Click(object sender, RoutedEventArgs e)
        {
            if (layers == null) return;

            currentLayer = (currentLayer + 1) % layers.Count;

            DrawSlice();
        }
        private void ToggleWireframe_Click(object sender, RoutedEventArgs e)
        {
            showWireframe = !showWireframe;

            if (showWireframe)
                DrawWireframe();
            else
                RemoveWireframe();
        }
        void DrawWireframe()
        {
            if (triangles == null) return;

            wireframe = new LinesVisual3D
            {
                Color = Colors.Black,
                Thickness = 1
            };

            foreach (var t in triangles)
            {
                wireframe.Points.Add(t.V1);
                wireframe.Points.Add(t.V2);

                wireframe.Points.Add(t.V2);
                wireframe.Points.Add(t.V3);

                wireframe.Points.Add(t.V3);
                wireframe.Points.Add(t.V1);
            }

            view3D.Children.Add(wireframe);
        }
        void RemoveWireframe()
        {
            if (wireframe != null)
            {
                view3D.Children.Remove(wireframe);
                wireframe = null;
            }
        }
        private void PrevLayer_Click(object sender, RoutedEventArgs e)
        {
            if (layers == null || layers.Count == 0) return;

            currentLayer--;

            //  якщо вийшли за межі — йдемо в кінець
            if (currentLayer < 0)
                currentLayer = layers.Count - 1;

            DrawSlice();
        }
        //  ВІДОБРАЖЕННЯ ШАРІВ (SLICING)
        void DrawSlice()
        {
            sliceCanvas.Children.Clear(); // очищаємо екран

            if (layers == null || layers.Count == 0) return;

            double scale = 5; // масштаб

            //  збираємо всі точки для центрування
            var allPoints = layers.SelectMany(l => l)
                                 .SelectMany(s => new[] { s.P1, s.P2 });

            //  межі моделі
            double minX = allPoints.Min(p => p.X);
            double maxX = allPoints.Max(p => p.X);
            double minY = allPoints.Min(p => p.Y);
            double maxY = allPoints.Max(p => p.Y);

            // центр моделі
            double centerX = (minX + maxX) / 2;
            double centerY = (minY + maxY) / 2;

            //  центр екрану
            double canvasCenterX = sliceCanvas.ActualWidth / 2;
            double canvasCenterY = sliceCanvas.ActualHeight / 2;

            //  малюємо всі шари до поточного
            for (int i = 0; i <= currentLayer; i++)
            {
                var layer = layers[i];

                //  різні кольори для шарів
                byte r = (byte)(50 + i * 20 % 200);
                byte g = (byte)(100 + i * 40 % 155);
                byte b = (byte)(150 + i * 60 % 105);

                var brush = new SolidColorBrush(Color.FromRgb(r, g, b));

                //  малюємо сегменти
                foreach (var seg in layer)
                {
                    bool isSupport = seg.P2.Y < seg.P1.Y;

                    var line = new System.Windows.Shapes.Line
                    {
                        X1 = (seg.P1.X - centerX) * scale + canvasCenterX,
                        Y1 = -(seg.P1.Y - centerY) * scale + canvasCenterY - i,

                        X2 = (seg.P2.X - centerX) * scale + canvasCenterX,
                        Y2 = -(seg.P2.Y - centerY) * scale + canvasCenterY - i,

                        Stroke = isSupport ? Brushes.Red : brush,
                        StrokeThickness = i == currentLayer ? 2 : 1
                    };

                    sliceCanvas.Children.Add(line);
                }
            }
            layerText.Text = $"Layer: {currentLayer + 1} / {layers.Count}";
            DrawPreview();
        }
        private void LayerSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (layers == null) return;
            DrawSlice();
        }
        //  ЗЧИТУВАННЯ STL ФАЙЛУ
        List<Triangle> LoadSTL(string path)
        {
            var triangles = new List<Triangle>();

            using (var fs = new FileStream(path, FileMode.Open))
            {
                // 🔥 перевіряємо чи ASCII
                using (var reader = new StreamReader(fs, System.Text.Encoding.ASCII, true, 1024, true))
                {
                    string start = reader.ReadLine();

                    if (start != null && start.StartsWith("solid"))
                    {
                        // 👉 ASCII STL
                        fs.Position = 0;
                        var lines = File.ReadAllLines(path);

                        for (int i = 0; i < lines.Length; i++)
                        {
                            if (lines[i].Trim().StartsWith("vertex"))
                            {
                                var v1 = ParseVertex(lines[i]);
                                var v2 = ParseVertex(lines[++i]);
                                var v3 = ParseVertex(lines[++i]);

                                triangles.Add(new Triangle { V1 = v1, V2 = v2, V3 = v3 });
                            }
                        }

                        return triangles;
                    }
                }

                // 👉 Binary STL
                fs.Position = 0;

                using (var br = new BinaryReader(fs))
                {
                    br.ReadBytes(80); // header
                    uint count = br.ReadUInt32();

                    for (int i = 0; i < count; i++)
                    {
                        br.ReadSingle(); br.ReadSingle(); br.ReadSingle(); // normal

                        var v1 = new Point3D(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                        var v2 = new Point3D(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                        var v3 = new Point3D(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());

                        br.ReadUInt16();

                        triangles.Add(new Triangle { V1 = v1, V2 = v2, V3 = v3 });
                    }
                }
            }
            return triangles;
        }
        //  ПАРСИНГ КООРДИНАТ ВЕРШИНИ
        Point3D ParseVertex(string line)
        {
            var parts = line.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

            return new Point3D(
                double.Parse(parts[1], CultureInfo.InvariantCulture),
                double.Parse(parts[2], CultureInfo.InvariantCulture),
                double.Parse(parts[3], CultureInfo.InvariantCulture));
        }
        void Draw3DSupports()
        {
            foreach (var s in supportVisuals)
                view3D.Children.Remove(s);

            supportVisuals.Clear();

            if (supportPoints == null) return;

            for (int i = 0; i < visibleSupportsCount && i < supportPoints.Count; i++)
            {
                var p = supportPoints[i];
                var line = new LinesVisual3D
                {
                    Color = Colors.Red,
                    Thickness = 1
                };

                line.Points.Add(p);
                line.Points.Add(new Point3D(p.X, p.Y, 0));

                view3D.Children.Add(line);
                supportVisuals.Add(line);
            }
        }
        //  РОЗРІЗАННЯ МОДЕЛІ НА ШАРИ
        List<List<Segment>> Slice(List<Triangle> triangles, double step)
        {
            double minZ = triangles.Min(t => Math.Min(t.V1.Z, Math.Min(t.V2.Z, t.V3.Z)));
            double maxZ = triangles.Max(t => Math.Max(t.V1.Z, Math.Max(t.V2.Z, t.V3.Z)));

            var layers = new List<List<Segment>>();

            //  проходимо по висоті
            for (double z = minZ; z <= maxZ; z += step)
            {
                var segments = new List<Segment>();

                foreach (var t in triangles)
                {
                    var seg = IntersectTriangle(t, z);
                    if (seg != null)
                        segments.Add(seg);
                    if (triangles == null || triangles.Count == 0)
                        return new List<List<Segment>>();
                }

                layers.Add(segments);
            }

            return layers;
        }

        //  ПЕРЕТИН ТРИКУТНИКА З ПЛОЩИНОЮ
        Segment IntersectTriangle(Triangle t, double z)
        {
            var points = new List<Point>();

            CheckEdge(t.V1, t.V2, z, points);
            CheckEdge(t.V2, t.V3, z, points);
            CheckEdge(t.V3, t.V1, z, points);

            if (points.Count == 2)
                return new Segment { P1 = points[0], P2 = points[1] };

            return null;
        }
        
        private void SupportSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            supportThreshold = e.NewValue;

            AddSupports();
            visibleSupportsCount = (int)(supportPoints.Count * e.NewValue);
            Draw3DSupports();
        }
        //  ПЕРЕВІРКА РЕБРА НА ПЕРЕТИН
        void CheckEdge(Point3D v1, Point3D v2, double z, List<Point> result)
        {
            if ((v1.Z < z && v2.Z > z) || (v1.Z > z && v2.Z < z))
            {
                double t = (z - v1.Z) / (v2.Z - v1.Z);

                double x = v1.X + t * (v2.X - v1.X);
                double y = v1.Y + t * (v2.Y - v1.Y);

                result.Add(new Point(x, y));
            }
        }
    }
}