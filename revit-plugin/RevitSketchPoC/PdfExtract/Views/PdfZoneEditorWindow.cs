using Newtonsoft.Json.Linq;
using RevitSketchPoC.PdfExtract.Configuration;
using RevitSketchPoC.PdfExtract.Contracts;
using RevitSketchPoC.PdfExtract.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace RevitSketchPoC.PdfExtract.Views
{
    public sealed class PdfZoneEditorWindow : Window
    {
        private static readonly Brush PlantaBrush = new SolidColorBrush(Color.FromArgb(90, 37, 99, 235));
        private static readonly Brush DescricaoBrush = new SolidColorBrush(Color.FromArgb(90, 16, 185, 129));

        private readonly string _outputRoot;
        private readonly string _previewPath;
        private readonly ZoneSlot _planta;
        private readonly ZoneSlot _descricao;
        private readonly ObservableCollection<ZoneSlot> _zoneItems;
        private readonly ListBox _zoneList;
        private readonly TextBlock _statusText;
        private readonly Grid _surface;
        private readonly Image _image;
        private readonly Canvas _overlay;

        private Point? _dragStart;
        private Rectangle? _rubberBand;
        private ZoneSlot? _activeSlot;

        public bool ZonesWereExported { get; private set; }

        /// <summary>When false, hides vector/pixel color extraction (e.g. PdfPlantaLlm flow).</summary>
        public bool ShowColorExtractionButtons { get; set; } = true;

        /// <summary>Override zones index filename (default: pdf_extract_zones.json).</summary>
        public string ZonesIndexFileName { get; set; } = PdfExtractArtifactLayout.ZonesIndexFileName;

        /// <summary>Optional export instead of <see cref="PdfZoneRasterExportService"/>.</summary>
        public Func<string, double[], double[], IReadOnlyList<string>>? CustomZoneExport { get; set; }

        /// <summary>Raised after zones PNGs are saved successfully.</summary>
        public event EventHandler? ZonesExported;

        public PdfZoneEditorWindow(string outputRoot, bool showColorExtractionButtons = true)
        {
            ShowColorExtractionButtons = showColorExtractionButtons;
            _outputRoot = outputRoot ?? throw new ArgumentNullException(nameof(outputRoot));
            _previewPath = PdfExtractPreviewService.GetPreviewPngPath(outputRoot);

            _planta = new ZoneSlot(
                PdfExtractArtifactLayout.ZonePlantaId,
                "Zona 1 — Planta",
                PlantaBrush);
            _descricao = new ZoneSlot(
                PdfExtractArtifactLayout.ZoneDescricaoId,
                "Zona 2 — Descrição",
                DescricaoBrush);
            _zoneItems = new ObservableCollection<ZoneSlot> { _planta, _descricao };

            Title = "Definir zonas — Planta e Descrição";
            Width = 1100;
            Height = 780;
            MinWidth = 800;
            MinHeight = 560;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = new SolidColorBrush(Color.FromRgb(241, 245, 249));
            FontFamily = new FontFamily("Segoe UI");

            var root = new Grid { Margin = new Thickness(16) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var header = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            header.Children.Add(new TextBlock
            {
                Text = "Duas zonas obrigatórias",
                FontSize = 20,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(15, 23, 42))
            });
            header.Children.Add(new TextBlock
            {
                Text = "Selecciona a zona na lista, arrasta um retângulo na imagem. Repete para a segunda zona. Exportar grava 2 PNGs em zones/planta e zones/descricao.",
                TextWrapping = TextWrapping.Wrap,
                Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                Margin = new Thickness(0, 4, 0, 0)
            });
            Grid.SetRow(header, 0);
            root.Children.Add(header);

            var body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });

            var previewBorder = new Border
            {
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(226, 232, 240)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(4)
            };

            _surface = new Grid { ClipToBounds = true };
            _image = new Image { Stretch = Stretch.Uniform, Source = LoadPreviewBitmap(_previewPath) };
            _overlay = new Canvas { Background = Brushes.Transparent };
            _surface.Children.Add(_image);
            _surface.Children.Add(_overlay);
            _surface.SizeChanged += (_, _) => RedrawOverlays();
            _surface.MouseLeftButtonDown += OnSurfaceMouseDown;
            _surface.MouseMove += OnSurfaceMouseMove;
            _surface.MouseLeftButtonUp += OnSurfaceMouseUp;
            previewBorder.Child = _surface;
            Grid.SetColumn(previewBorder, 0);
            body.Children.Add(previewBorder);

            _statusText = new TextBlock
            {
                Margin = new Thickness(0, 10, 0, 0),
                Foreground = new SolidColorBrush(Color.FromRgb(180, 28, 28)),
                TextWrapping = TextWrapping.Wrap
            };

            var side = new StackPanel { Margin = new Thickness(12, 0, 0, 0) };
            side.Children.Add(new TextBlock
            {
                Text = "Zonas (2)",
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 8)
            });
            _zoneList = new ListBox
            {
                ItemsSource = _zoneItems,
                DisplayMemberPath = nameof(ZoneSlot.Display),
                Height = 80,
                Margin = new Thickness(0, 0, 0, 8)
            };
            _zoneList.SelectionChanged += (_, _) =>
            {
                _activeSlot = _zoneList.SelectedItem as ZoneSlot;
                SetStatus(_activeSlot == null
                    ? "Selecciona uma zona na lista antes de desenhar."
                    : "A desenhar: " + _activeSlot.Label);
            };
            _zoneList.SelectedIndex = 0;
            _activeSlot = _planta;
            side.Children.Add(_zoneList);

            side.Children.Add(MakeButton("Preset: 2 colunas (≈65% planta / 35% descrição)", (_, _) => OnPresetTwoColumns()));
            side.Children.Add(MakeButton("Limpar zona seleccionada", (_, _) => OnClearSelected()));
            side.Children.Add(MakeButton("Limpar ambas", (_, _) => OnClearAll()));
            Grid.SetColumn(side, 1);
            body.Children.Add(side);

            Grid.SetRow(body, 1);
            root.Children.Add(body);

            Grid.SetRow(_statusText, 2);
            root.Children.Add(_statusText);

            var footer = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 12, 0, 0)
            };
            footer.Children.Add(MakePrimaryButton("Exportar 2 zonas (PNG)", OnExportZones));
            if (showColorExtractionButtons)
            {
                footer.Children.Add(MakePrimaryButton("Extrair cores (vetores)", OnExtractVectorColors));
                footer.Children.Add(MakePrimaryButton("Extrair cores (pixels)", OnExtractPixelColors));
            }

            footer.Children.Add(MakeSecondaryButton("Fechar", (_, _) => Close()));
            Grid.SetRow(footer, 3);
            root.Children.Add(footer);

            Content = root;
            Loaded += (_, _) => TryLoadSavedZones();
            SetStatus("A desenhar: " + _planta.Label);
        }

        private void TryLoadSavedZones()
        {
            var path = System.IO.Path.Combine(_outputRoot, ZonesIndexFileName);
            if (!File.Exists(path))
            {
                return;
            }

            try
            {
                var jo = JObject.Parse(File.ReadAllText(path));
                if (jo["zones"] is not JArray arr)
                {
                    return;
                }

                foreach (var item in arr)
                {
                    if (item is not JObject obj)
                    {
                        continue;
                    }

                    var id = obj["id"]?.ToString();
                    var norm = obj["bbox_norm"]?.ToObject<double[]>();
                    if (norm == null || norm.Length < 4)
                    {
                        continue;
                    }

                    if (id == PdfExtractArtifactLayout.ZonePlantaId)
                    {
                        _planta.BboxNorm = norm;
                        _planta.IsDefined = true;
                    }
                    else if (id == PdfExtractArtifactLayout.ZoneDescricaoId)
                    {
                        _descricao.BboxNorm = norm;
                        _descricao.IsDefined = true;
                    }
                }

                RefreshZoneListDisplay();
                RedrawOverlays();
                SetStatus("Zonas carregadas de " + ZonesIndexFileName + ".");
            }
            catch (Exception ex)
            {
                SetStatus("Não foi possível carregar zonas: " + ex.Message);
            }
        }

        private void OnPresetTwoColumns()
        {
            _planta.BboxNorm = new[] { 0.0, 0.0, 0.65, 1.0 };
            _planta.IsDefined = true;
            _descricao.BboxNorm = new[] { 0.65, 0.0, 1.0, 1.0 };
            _descricao.IsDefined = true;
            RefreshZoneListDisplay();
            RedrawOverlays();
            SetStatus("Preset aplicado. Ajusta arrastando com a zona seleccionada.");
        }

        private void OnClearSelected()
        {
            if (_zoneList.SelectedItem is ZoneSlot slot)
            {
                slot.IsDefined = false;
                slot.BboxNorm = new[] { 0.0, 0.0, 0.0, 0.0 };
                RefreshZoneListDisplay();
                RedrawOverlays();
            }
        }

        private void OnClearAll()
        {
            _planta.IsDefined = false;
            _descricao.IsDefined = false;
            _planta.BboxNorm = new[] { 0.0, 0.0, 0.0, 0.0 };
            _descricao.BboxNorm = new[] { 0.0, 0.0, 0.0, 0.0 };
            RefreshZoneListDisplay();
            RedrawOverlays();
        }

        private void RefreshZoneListDisplay()
        {
            var idx = _zoneList.SelectedIndex;
            _zoneList.ItemsSource = null;
            _zoneList.ItemsSource = _zoneItems;
            if (idx >= 0 && idx < _zoneItems.Count)
            {
                _zoneList.SelectedIndex = idx;
            }
        }

        private void OnSurfaceMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (_activeSlot == null)
            {
                SetStatus("Selecciona Planta ou Descrição na lista.");
                return;
            }

            _dragStart = e.GetPosition(_surface);
            _surface.CaptureMouse();
            _rubberBand = new Rectangle
            {
                Stroke = Brushes.DodgerBlue,
                StrokeThickness = 2,
                StrokeDashArray = new DoubleCollection { 4, 2 },
                Fill = new SolidColorBrush(Color.FromArgb(40, 37, 99, 235))
            };
            Canvas.SetLeft(_rubberBand, _dragStart.Value.X);
            Canvas.SetTop(_rubberBand, _dragStart.Value.Y);
            _overlay.Children.Add(_rubberBand);
        }

        private void OnSurfaceMouseMove(object sender, MouseEventArgs e)
        {
            if (_dragStart == null || _rubberBand == null)
            {
                return;
            }

            var p = e.GetPosition(_surface);
            var x = Math.Min(_dragStart.Value.X, p.X);
            var y = Math.Min(_dragStart.Value.Y, p.Y);
            var w = Math.Abs(p.X - _dragStart.Value.X);
            var h = Math.Abs(p.Y - _dragStart.Value.Y);
            Canvas.SetLeft(_rubberBand, x);
            Canvas.SetTop(_rubberBand, y);
            _rubberBand.Width = w;
            _rubberBand.Height = h;
        }

        private void OnSurfaceMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (_dragStart == null || _activeSlot == null)
            {
                return;
            }

            _surface.ReleaseMouseCapture();
            var p = e.GetPosition(_surface);
            var norm = CanvasRectToNorm(
                Math.Min(_dragStart.Value.X, p.X),
                Math.Min(_dragStart.Value.Y, p.Y),
                Math.Abs(p.X - _dragStart.Value.X),
                Math.Abs(p.Y - _dragStart.Value.Y));

            if (_rubberBand != null)
            {
                _overlay.Children.Remove(_rubberBand);
                _rubberBand = null;
            }

            _dragStart = null;

            if (norm[2] - norm[0] < 0.02 || norm[3] - norm[1] < 0.02)
            {
                SetStatus("Retângulo demasiado pequeno — arrasta maior.");
                return;
            }

            _activeSlot.BboxNorm = norm;
            _activeSlot.IsDefined = true;
            RefreshZoneListDisplay();
            RedrawOverlays();
            SetStatus(_activeSlot.Label + " definida.");
        }

        private void RedrawOverlays()
        {
            _overlay.Children.Clear();
            DrawSlot(_planta);
            DrawSlot(_descricao);
        }

        private void DrawSlot(ZoneSlot slot)
        {
            if (!slot.IsDefined)
            {
                return;
            }

            var rect = NormToCanvasRect(slot.BboxNorm);
            if (rect == null)
            {
                return;
            }

            var r = new Rectangle
            {
                Width = rect.Value.Width,
                Height = rect.Value.Height,
                Fill = slot.OverlayBrush,
                Stroke = Brushes.Black,
                StrokeThickness = 1.5,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(r, rect.Value.X);
            Canvas.SetTop(r, rect.Value.Y);
            _overlay.Children.Add(r);

            var label = new TextBlock
            {
                Text = slot.Label,
                Foreground = Brushes.Black,
                Background = new SolidColorBrush(Color.FromArgb(200, 255, 255, 255)),
                Padding = new Thickness(4, 2, 4, 2),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(label, rect.Value.X + 4);
            Canvas.SetTop(label, rect.Value.Y + 4);
            _overlay.Children.Add(label);
        }

        private double[] CanvasRectToNorm(double x, double y, double w, double h)
        {
            var sw = _surface.ActualWidth;
            var sh = _surface.ActualHeight;
            if (sw < 1 || sh < 1)
            {
                return new double[] { 0, 0, 1, 1 };
            }

            var img = _image.Source as System.Windows.Media.Imaging.BitmapSource;
            if (img == null)
            {
                return new[]
                {
                    x / sw, y / sh, (x + w) / sw, (y + h) / sh
                };
            }

            var iw = img.PixelWidth;
            var ih = img.PixelHeight;
            var scale = Math.Min(sw / iw, sh / ih);
            var dispW = iw * scale;
            var dispH = ih * scale;
            var offX = (sw - dispW) / 2;
            var offY = (sh - dispH) / 2;

            double N(double px, double total, double offset) =>
                Math.Max(0, Math.Min(1, (px - offset) / total));

            return new[]
            {
                N(x, dispW, offX),
                N(y, dispH, offY),
                N(x + w, dispW, offX),
                N(y + h, dispH, offY)
            };
        }

        private Rect? NormToCanvasRect(double[] norm)
        {
            var sw = _surface.ActualWidth;
            var sh = _surface.ActualHeight;
            if (sw < 1 || sh < 1 || norm.Length < 4)
            {
                return null;
            }

            var img = _image.Source as System.Windows.Media.Imaging.BitmapSource;
            if (img == null)
            {
                return new Rect(norm[0] * sw, norm[1] * sh, (norm[2] - norm[0]) * sw, (norm[3] - norm[1]) * sh);
            }

            var iw = img.PixelWidth;
            var ih = img.PixelHeight;
            var scale = Math.Min(sw / iw, sh / ih);
            var dispW = iw * scale;
            var dispH = ih * scale;
            var offX = (sw - dispW) / 2;
            var offY = (sh - dispH) / 2;

            return new Rect(
                offX + norm[0] * dispW,
                offY + norm[1] * dispH,
                (norm[2] - norm[0]) * dispW,
                (norm[3] - norm[1]) * dispH);
        }

        private void OnExportZones(object sender, RoutedEventArgs e)
        {
            if (!_planta.IsDefined || !_descricao.IsDefined)
            {
                SetStatus("Define as duas zonas (Planta e Descrição) antes de exportar.");
                return;
            }

            try
            {
                var result = ExportZones();
                ZonesExported?.Invoke(this, EventArgs.Empty);
                var message = "2 imagens guardadas:\n" +
                              string.Join("\n", result.ExportedPngPaths);
                if (ShowColorExtractionButtons)
                {
                    message += "\n\nAgora podes extrair cores por vetores ou por pixels.";
                }
                else
                {
                    message += "\n\nConcluído — apenas os 2 recortes PNG foram guardados.";
                }

                MessageBox.Show(
                    message,
                    "Zonas exportadas",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                SetStatus("Falha na exportação: " + ex.Message);
            }
        }

        private void OnExtractVectorColors(object sender, RoutedEventArgs e)
        {
            RunColorExtraction(PdfPlantaCountRunMode.ExportVectorHybridV4, "vetores");
        }

        private void OnExtractPixelColors(object sender, RoutedEventArgs e)
        {
            RunColorExtraction(PdfPlantaCountRunMode.ExportPixelColors, "pixels");
        }

        private PdfZonesExportResult ExportZones()
        {
            IReadOnlyList<string> exportedPaths;
            string zonesJsonPath;

            if (CustomZoneExport != null)
            {
                exportedPaths = CustomZoneExport(
                    _outputRoot,
                    _planta.BboxNorm ?? Array.Empty<double>(),
                    _descricao.BboxNorm ?? Array.Empty<double>());
                zonesJsonPath = System.IO.Path.Combine(_outputRoot, ZonesIndexFileName);
            }
            else
            {
                var result = PdfZoneRasterExportService.Export(new PdfZonesExportRequest
                {
                    OutputRoot = _outputRoot,
                    Planta = new PdfZoneDefinition
                    {
                        Id = _planta.Id,
                        Label = _planta.Label,
                        BboxNorm = _planta.BboxNorm
                    },
                    Descricao = new PdfZoneDefinition
                    {
                        Id = _descricao.Id,
                        Label = _descricao.Label,
                        BboxNorm = _descricao.BboxNorm
                    }
                });
                exportedPaths = result.ExportedPngPaths;
                zonesJsonPath = result.ZonesJsonPath;
            }

            ZonesWereExported = true;
            SetStatus("Zonas exportadas.");
            return new PdfZonesExportResult
            {
                ZonesJsonPath = zonesJsonPath,
                ExportedPngPaths = exportedPaths
            };
        }

        private void RunColorExtraction(PdfPlantaCountRunMode runMode, string modeLabel)
        {
            if (!_planta.IsDefined || !_descricao.IsDefined)
            {
                SetStatus("Define as duas zonas (Planta e Descrição) antes de extrair cores.");
                return;
            }

            try
            {
                var zoneSw = Stopwatch.StartNew();
                ExportZones();
                zoneSw.Stop();

                SetStatus("A extrair cores por " + modeLabel + "...");
                var countsDoc = PdfPlantaCountService.Run(_outputRoot, runMode);
                countsDoc.Timing.HostSteps.Insert(0, new PdfPlantaTimingStep
                {
                    Id = "export_zones_png",
                    Label = "Recortar zonas PNG (C#)",
                    Ms = zoneSw.Elapsed.TotalMilliseconds
                });

                var timingText = PdfPlantaCountService.FormatTimingBlock(countsDoc.Timing);
                SetStatus("Concluído (" + modeLabel + "). Ver painel Estado.");

                var message = "Extração por " + modeLabel + " concluída.\n" +
                              "Contagens (planta):\n" + countsDoc.CountsJsonPath;
                if (!string.IsNullOrWhiteSpace(timingText))
                {
                    message += "\n\n" + timingText;
                }

                MessageBox.Show(
                    message,
                    "Extração concluída",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                SetStatus("Falha na extração (" + modeLabel + "): " + ex.Message);
            }
        }

        private static System.Windows.Media.Imaging.BitmapSource LoadPreviewBitmap(string path)
        {
            var bitmap = new System.Windows.Media.Imaging.BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(path, UriKind.Absolute);
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }

        private void SetStatus(string text)
        {
            if (_statusText != null)
            {
                _statusText.Text = text;
            }
        }

        private static Button MakeButton(string text, RoutedEventHandler click)
        {
            var b = new Button
            {
                Content = text,
                Margin = new Thickness(0, 0, 0, 6),
                Padding = new Thickness(10, 6, 10, 6),
                HorizontalContentAlignment = HorizontalAlignment.Left
            };
            b.Click += click;
            return b;
        }

        private static Button MakePrimaryButton(string text, RoutedEventHandler click)
        {
            var b = MakeButton(text, click);
            b.Margin = new Thickness(0, 0, 10, 0);
            b.FontWeight = FontWeights.SemiBold;
            b.Background = new SolidColorBrush(Color.FromRgb(37, 99, 235));
            b.Foreground = Brushes.White;
            return b;
        }

        private static Button MakeSecondaryButton(string text, RoutedEventHandler click) =>
            MakeButton(text, click);

        private sealed class ZoneSlot : System.ComponentModel.INotifyPropertyChanged
        {
            public ZoneSlot(string id, string label, Brush overlayBrush)
            {
                Id = id;
                Label = label;
                OverlayBrush = overlayBrush;
            }

            public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

            public string Id { get; }
            public string Label { get; }
            public Brush OverlayBrush { get; }
            public bool IsDefined
            {
                get => _isDefined;
                set { _isDefined = value; OnPropertyChanged(nameof(IsDefined)); OnPropertyChanged(nameof(Display)); }
            }

            private bool _isDefined;

            public double[] BboxNorm
            {
                get => _bboxNorm;
                set { _bboxNorm = value; OnPropertyChanged(nameof(BboxNorm)); OnPropertyChanged(nameof(Display)); }
            }

            private double[] _bboxNorm = { 0, 0, 0, 0 };

            public string Display => (IsDefined ? "✓ " : "○ ") + Label + "  [" + FormatNorm(BboxNorm) + "]";

            private void OnPropertyChanged(string name) =>
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(name));

            private static string FormatNorm(double[] n) =>
                string.Format(CultureInfo.InvariantCulture, "{0:F2}-{1:F2} … {2:F2}-{3:F2}", n[0], n[1], n[2], n[3]);
        }
    }
}
