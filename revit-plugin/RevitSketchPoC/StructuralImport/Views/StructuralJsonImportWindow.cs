using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Microsoft.Win32;
using RevitSketchPoC.Core.Configuration;
using RevitSketchPoC.StructuralImport.Contracts;
using RevitSketchPoC.StructuralImport.Services;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WpfButton = System.Windows.Controls.Button;
using WpfComboBox = System.Windows.Controls.ComboBox;
using WpfGrid = System.Windows.Controls.Grid;
using WpfTextBox = System.Windows.Controls.TextBox;

namespace RevitSketchPoC.StructuralImport.Views
{
    public sealed class StructuralJsonImportWindow : Window
    {
        private readonly UIApplication _uiApp;
        private readonly PluginSettings _settings;
        private readonly WpfTextBox _jsonPathBox;
        private readonly WpfComboBox _levelCombo;
        private readonly WpfComboBox _familyCombo;
        private readonly WpfComboBox _circularFamilyCombo;
        private readonly WpfTextBox _originXBox;
        private readonly WpfTextBox _originYBox;
        private readonly WpfTextBox _mppBox;
        private readonly WpfTextBox _widthBox;
        private readonly WpfTextBox _heightBox;
        private readonly WpfTextBox _scaleBox;
        private readonly WpfTextBox _dpiBox;
        private readonly WpfComboBox _anchorPillarCombo;
        private readonly WpfTextBox _anchorXBox;
        private readonly WpfTextBox _anchorYBox;
        private readonly WpfTextBox _heightMBox;
        private readonly WpfTextBox _minConfBox;
        private readonly WpfTextBox _logBox;
        private readonly WpfButton _importButton;
        private readonly StructuralImportPickPointHandler _pickHandler;
        private readonly ExternalEvent _pickEvent;

        private StructuralPillarJsonDocument? _loadedDoc;

        public StructuralJsonImportWindow(UIApplication uiApp, PluginSettings settings)
        {
            _uiApp = uiApp;
            _settings = settings;
            _pickHandler = new StructuralImportPickPointHandler();
            _pickEvent = ExternalEvent.Create(_pickHandler);

            Title = "Importar pilares (JSON)";
            Width = 760;
            Height = 820;
            MinWidth = 600;
            MinHeight = 640;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Brushes.White;
            FontFamily = new FontFamily("Segoe UI");

            var root = new WpfGrid { Margin = new Thickness(16) };
            for (var i = 0; i < 21; i++)
            {
                root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }

            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var row = 0;
            root.Children.Add(Heading(
                "Escolhe a família — o tipo é criado com as medidas do JSON. " +
                "Alinha escala + origem com a planta antes de importar.",
                row++));

            var jsonRow = new WpfGrid();
            jsonRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            jsonRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _jsonPathBox = new WpfTextBox { Margin = new Thickness(0, 0, 8, 0), IsReadOnly = true };
            var browse = new WpfButton { Content = "Abrir…", Padding = new Thickness(12, 4, 12, 4) };
            browse.Click += (_, _) => OnBrowseJson();
            WpfGrid.SetColumn(browse, 1);
            jsonRow.Children.Add(_jsonPathBox);
            jsonRow.Children.Add(browse);
            AddRow(root, "Ficheiro JSON", jsonRow, row++);

            _familyCombo = new WpfComboBox
            {
                IsEditable = false,
                DisplayMemberPath = nameof(ColumnFamilyItem.FamilyName)
            };
            AddRow(root, "Família pilar rectangular (P…)", _familyCombo, row++);

            _circularFamilyCombo = new WpfComboBox
            {
                IsEditable = false,
                DisplayMemberPath = nameof(ColumnFamilyItem.FamilyName)
            };
            AddRow(root, "Família pilar circular (PC…)", _circularFamilyCombo, row++);

            _levelCombo = new WpfComboBox { IsEditable = true };
            PopulateLevels();
            AddRow(root, "Nível base", _levelCombo, row++);

            _widthBox = new WpfTextBox();
            _heightBox = new WpfTextBox();
            var sizeGrid = TwoColumn(_widthBox, _heightBox, "Largura (px)", "Altura (px)");
            AddRow(root, "Tamanho imagem (igual à detecção)", sizeGrid, row++);

            _scaleBox = new WpfTextBox { Text = "100" };
            _dpiBox = new WpfTextBox { Text = "300" };
            var scaleGrid = new WpfGrid();
            scaleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            scaleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            scaleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            scaleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var scalePanel = new StackPanel();
            scalePanel.Children.Add(new TextBlock { Text = "Escala 1:N", Foreground = Brushes.Gray, FontSize = 11 });
            scalePanel.Children.Add(_scaleBox);
            WpfGrid.SetColumn(scalePanel, 0);
            var dpiPanel = new StackPanel();
            dpiPanel.Children.Add(new TextBlock { Text = "DPI export", Foreground = Brushes.Gray, FontSize = 11 });
            dpiPanel.Children.Add(_dpiBox);
            WpfGrid.SetColumn(dpiPanel, 2);
            var calcMppBtn = new WpfButton { Content = "Calc. m/px", Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(8, 18, 0, 0) };
            calcMppBtn.Click += (_, _) => OnCalculateMppFromScale();
            WpfGrid.SetColumn(calcMppBtn, 3);
            scaleGrid.Children.Add(scalePanel);
            scaleGrid.Children.Add(dpiPanel);
            scaleGrid.Children.Add(calcMppBtn);
            AddRow(root, "Escala do PDF", scaleGrid, row++);

            _mppBox = new WpfTextBox
            {
                Text = (_settings.StructuralImportMetersPerPixel > 0
                    ? _settings.StructuralImportMetersPerPixel
                    : 0.01).ToString(CultureInfo.InvariantCulture)
            };
            AddRow(root, "Metros por pixel", _mppBox, row++);

            _originXBox = new WpfTextBox { Text = "0" };
            _originYBox = new WpfTextBox { Text = "0" };
            var originGrid = TwoColumn(_originXBox, _originYBox, "X (m)", "Y (m)");
            AddRow(root, "Origem Revit (canto inf. esq. da imagem)", originGrid, row++);

            _anchorPillarCombo = new WpfComboBox { IsEditable = false };
            _anchorXBox = new WpfTextBox();
            _anchorYBox = new WpfTextBox();
            var anchorPosGrid = TwoColumn(_anchorXBox, _anchorYBox, "Revit X (m)", "Revit Y (m)");
            AddRow(root, "Pilar de referência (ex. P101)", _anchorPillarCombo, row++);
            AddRow(root, "Posição desse pilar no Revit", anchorPosGrid, row++);

            var calibButtons = new StackPanel { Orientation = Orientation.Horizontal };
            var pickBtn = new WpfButton { Content = "Clicar no Revit…", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
            pickBtn.Click += (_, _) => OnPickAnchorInRevit();
            var alignBtn = new WpfButton { Content = "Alinhar origem", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
            alignBtn.Click += (_, _) => OnAlignOriginFromAnchor();
            var previewBtn = new WpfButton { Content = "Pré-visualizar", Padding = new Thickness(12, 4, 12, 4) };
            previewBtn.Click += (_, _) => OnPreviewPositions();
            calibButtons.Children.Add(pickBtn);
            calibButtons.Children.Add(alignBtn);
            calibButtons.Children.Add(previewBtn);
            AddRow(root, "Calibração", calibButtons, row++);

            _heightMBox = new WpfTextBox
            {
                Text = _settings.DefaultWallHeightMeters.ToString(CultureInfo.InvariantCulture)
            };
            AddRow(root, "Altura pilar (m) — vazio = nível acima", _heightMBox, row++);

            _minConfBox = new WpfTextBox
            {
                Text = _settings.StructuralImportMinConfidence.ToString(CultureInfo.InvariantCulture)
            };
            AddRow(root, "Confiança mínima OCR", _minConfBox, row++);

            _logBox = new WpfTextBox
            {
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                FontFamily = new FontFamily("Consolas"),
                Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(248, 248, 248))
            };
            WpfGrid.SetRow(_logBox, row);
            root.Children.Add(Labeled("Log", _logBox, row++));

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 12, 0, 0)
            };
            var close = new WpfButton { Content = "Fechar", Padding = new Thickness(16, 6, 16, 6), Margin = new Thickness(0, 0, 8, 0) };
            close.Click += (_, _) => Close();
            _importButton = new WpfButton
            {
                Content = "Importar pilares",
                Padding = new Thickness(16, 6, 16, 6),
                IsEnabled = false
            };
            _importButton.Click += (_, _) => OnImport();
            buttons.Children.Add(close);
            buttons.Children.Add(_importButton);
            WpfGrid.SetRow(buttons, row);
            root.Children.Add(buttons);

            PopulateColumnFamilies();

            Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        }

        private void PopulateLevels()
        {
            _levelCombo.Items.Clear();
            var doc = _uiApp.ActiveUIDocument?.Document;
            if (doc == null)
            {
                return;
            }

            var levels = new FilteredElementCollector(doc)
                .OfClass(typeof(Level))
                .Cast<Level>()
                .OrderBy(l => l.Elevation)
                .ToList();

            foreach (var level in levels)
            {
                _levelCombo.Items.Add(level.Name);
            }

            var active = doc.ActiveView?.GenLevel;
            if (active != null)
            {
                _levelCombo.Text = active.Name;
            }
            else if (_levelCombo.Items.Count > 0)
            {
                _levelCombo.SelectedIndex = 0;
            }
        }

        private void PopulateColumnFamilies()
        {
            _familyCombo.Items.Clear();
            _circularFamilyCombo.Items.Clear();
            var doc = _uiApp.ActiveUIDocument?.Document;
            if (doc == null)
            {
                return;
            }

            var families = StructuralPillarFamilyTypeService.ListColumnFamilyNames(doc);
            foreach (var name in families)
            {
                _familyCombo.Items.Add(new ColumnFamilyItem(name));
                _circularFamilyCombo.Items.Add(new ColumnFamilyItem(name));
            }

            if (_familyCombo.Items.Count == 0)
            {
                AppendLog("Aviso: nenhuma família de coluna no projeto.");
                return;
            }

            SelectDefaultFamily(_familyCombo, ResolveDefaultFamilyName(_settings.DefaultStructuralColumnFamilyName, _settings.DefaultStructuralColumnTypeName));
            SelectDefaultCircularFamily();
        }

        private void SelectDefaultCircularFamily()
        {
            var preferred = ResolveDefaultFamilyName(_settings.DefaultCircularColumnFamilyName, _settings.DefaultCircularColumnTypeName);
            if (!string.IsNullOrEmpty(preferred))
            {
                SelectDefaultFamily(_circularFamilyCombo, preferred);
                return;
            }

            foreach (ColumnFamilyItem item in _circularFamilyCombo.Items)
            {
                if (item.FamilyName.IndexOf("circular", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    item.FamilyName.IndexOf("redond", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    _circularFamilyCombo.SelectedItem = item;
                    return;
                }
            }

            if (_circularFamilyCombo.Items.Count > 0)
            {
                _circularFamilyCombo.SelectedIndex = 0;
            }
        }

        private static string ResolveDefaultFamilyName(string familySetting, string legacyTypeSetting)
        {
            if (!string.IsNullOrWhiteSpace(familySetting))
            {
                return familySetting.Trim();
            }

            var legacy = legacyTypeSetting?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(legacy))
            {
                return string.Empty;
            }

            var sep = legacy.IndexOf(':');
            return sep > 0 ? legacy.Substring(0, sep).Trim() : legacy;
        }

        private static void SelectDefaultFamily(WpfComboBox combo, string defaultFamilyName)
        {
            if (string.IsNullOrEmpty(defaultFamilyName))
            {
                combo.SelectedIndex = 0;
                return;
            }

            foreach (ColumnFamilyItem item in combo.Items)
            {
                if (item.FamilyName.Equals(defaultFamilyName, StringComparison.OrdinalIgnoreCase))
                {
                    combo.SelectedItem = item;
                    return;
                }
            }

            foreach (ColumnFamilyItem item in combo.Items)
            {
                if (item.FamilyName.IndexOf(defaultFamilyName, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    combo.SelectedItem = item;
                    return;
                }
            }

            combo.SelectedIndex = 0;
        }

        private string? GetSelectedFamilyName(WpfComboBox combo)
        {
            if (combo.SelectedItem is ColumnFamilyItem item)
            {
                return item.FamilyName;
            }

            return combo.Text?.Trim();
        }

        private sealed class ColumnFamilyItem
        {
            public ColumnFamilyItem(string familyName)
            {
                FamilyName = familyName;
            }

            public string FamilyName { get; }
        }

        private void OnBrowseJson()
        {
            var dlg = new OpenFileDialog
            {
                Filter = "JSON (*.json)|*.json|Todos (*.*)|*.*",
                Title = "Selecionar JSON de pilares"
            };

            if (dlg.ShowDialog() != true)
            {
                return;
            }

            try
            {
                var json = File.ReadAllText(dlg.FileName);
                _loadedDoc = StructuralPillarJsonReader.Parse(json, _settings.StructuralImportScaleDenominator);
                _jsonPathBox.Text = dlg.FileName;
                ApplyGeorefFromDocument(_loadedDoc);
                PopulateAnchorPillars();
                _importButton.IsEnabled = true;
                AppendLog("JSON: " + _loadedDoc.Pillars.Count + " pilares (count=" + _loadedDoc.Count + ").");
                if (_loadedDoc.ExportReadyCount > 0 || _loadedDoc.ExportFailedCount > 0)
                {
                    AppendLog(
                        "Export: " + _loadedDoc.ExportReadyCount + " prontos, " +
                        _loadedDoc.ExportFailedCount + " com avisos de medição.");
                }
                if (!string.IsNullOrWhiteSpace(_loadedDoc.Schema))
                {
                    AppendLog("Schema: " + _loadedDoc.Schema);
                }

                if (_loadedDoc.HasStructuralGeoref)
                {
                    AppendLog(
                        "Georef aplicado: " + _loadedDoc.Georef.ImageWidthPx.ToString("0") + "×" +
                        _loadedDoc.Georef.ImageHeightPx.ToString("0") + " px, m/px=" +
                        _loadedDoc.Georef.MetersPerPixel.ToString("0.######") +
                        ", origem=(" + _loadedDoc.Georef.OriginXm.ToString("0.###") + ", " +
                        _loadedDoc.Georef.OriginYm.ToString("0.###") + ") m");
                }
                else
                {
                    AppendLog("Georef incompleto — confirma escala/DPI ou calibra com pilar de referência.");
                }

                foreach (var note in StructuralPillarJsonAnalyzer.Analyze(_loadedDoc))
                {
                    AppendLog("Nota: " + note);
                }
            }
            catch (Exception ex)
            {
                _loadedDoc = null;
                _importButton.IsEnabled = false;
                AppendLog("Erro ao ler JSON: " + ex.Message);
            }
        }

        private void ApplyGeorefFromDocument(StructuralPillarJsonDocument doc)
        {
            var g = doc.Georef;
            if (g.ImageWidthPx > 0)
            {
                _widthBox.Text = g.ImageWidthPx.ToString(CultureInfo.InvariantCulture);
            }

            if (g.ImageHeightPx > 0)
            {
                _heightBox.Text = g.ImageHeightPx.ToString(CultureInfo.InvariantCulture);
            }

            if (g.MetersPerPixel > 0)
            {
                _mppBox.Text = g.MetersPerPixel.ToString("0.######", CultureInfo.InvariantCulture);
            }

            if (g.ExportDpi > 0)
            {
                _dpiBox.Text = g.ExportDpi.ToString(CultureInfo.InvariantCulture);
            }

            if (g.ScaleDenominator > 0)
            {
                _scaleBox.Text = g.ScaleDenominator.ToString(CultureInfo.InvariantCulture);
            }

            if (g.MetersPerPixel <= 0 && g.ExportDpi > 0)
            {
                OnCalculateMppFromScale();
            }

            _originXBox.Text = g.OriginXm.ToString(CultureInfo.InvariantCulture);
            _originYBox.Text = g.OriginYm.ToString(CultureInfo.InvariantCulture);

            if (g.ScaleInferredFromDefaults)
            {
                AppendLog(
                    "Aviso: scale_denominator em falta no JSON — usada escala 1:" +
                    g.ScaleDenominator + " de pluginsettings.");
            }

            if (doc.Alignment != null)
            {
                AppendLog(
                    "Alinhamento JSON: " + doc.Alignment.PillarText + " → (" +
                    doc.Alignment.RevitXm.ToString("0.###") + ", " +
                    doc.Alignment.RevitYm.ToString("0.###") + ") m");
            }

            if (g.ImageWidthPx <= 0 || g.ImageHeightPx <= 0)
            {
                InferImageSizeFromBboxes(doc);
            }
            else
            {
                ValidateBboxesWithinImage(doc);
            }
        }

        private void PopulateAnchorPillars()
        {
            _anchorPillarCombo.Items.Clear();
            if (_loadedDoc == null)
            {
                return;
            }

            foreach (var text in _loadedDoc.Pillars
                         .Select(p => p.Text.Trim())
                         .Where(t => !string.IsNullOrEmpty(t))
                         .Distinct(StringComparer.OrdinalIgnoreCase)
                         .OrderBy(t => t, StringComparer.OrdinalIgnoreCase))
            {
                _anchorPillarCombo.Items.Add(text);
            }

            if (_anchorPillarCombo.Items.Count > 0)
            {
                _anchorPillarCombo.SelectedIndex = 0;
            }
        }

        private void ValidateBboxesWithinImage()
        {
            if (_loadedDoc != null)
            {
                ValidateBboxesWithinImage(_loadedDoc);
            }
        }

        private void ValidateBboxesWithinImage(StructuralPillarJsonDocument doc)
        {
            if (!TryReadGeorefOnly(out var georef))
            {
                return;
            }

            var outOfBounds = doc.Pillars.Count(p =>
                p.BboxPx.Count >= 4 &&
                (p.BboxPx[2] > georef.ImageWidthPx + 1 || p.BboxPx[3] > georef.ImageHeightPx + 1));
            if (outOfBounds > 0)
            {
                AppendLog(
                    "Aviso: " + outOfBounds +
                    " pilares fora de image_size_px — provavelmente tamanho de imagem errado.");
            }
        }

        private void OnCalculateMppFromScale()
        {
            try
            {
                var scale = ParseInt(_scaleBox.Text, "escala 1:N");
                var dpi = ParseInt(_dpiBox.Text, "DPI");
                var mpp = StructuralPillarGeorefCalculator.MetersPerPixelFromPdfScale(dpi, scale);
                _mppBox.Text = mpp.ToString("0.######", CultureInfo.InvariantCulture);
                AppendLog("m/px = " + _mppBox.Text + " (escala 1:" + scale + " @ " + dpi + " DPI).");
            }
            catch (Exception ex)
            {
                AppendLog("Escala: " + ex.Message);
            }
        }

        private void OnAlignOriginFromAnchor()
        {
            if (_loadedDoc == null)
            {
                AppendLog("Carrega JSON primeiro.");
                return;
            }

            try
            {
                if (!TryReadGeorefOnly(out var georef))
                {
                    return;
                }

                var anchor = GetSelectedAnchorPillar();
                if (anchor == null)
                {
                    AppendLog("Seleciona pilar de referência.");
                    return;
                }

                var rx = ParseDouble(_anchorXBox.Text, "Revit X");
                var ry = ParseDouble(_anchorYBox.Text, "Revit Y");
                var (ox, oy) = StructuralPillarGeorefCalculator.OriginFromAnchorPillar(anchor, georef, rx, ry);
                _originXBox.Text = ox.ToString("0.###", CultureInfo.InvariantCulture);
                _originYBox.Text = oy.ToString("0.###", CultureInfo.InvariantCulture);
                AppendLog(
                    "Origem alinhada com " + anchor.Text + " → (" + _originXBox.Text + ", " + _originYBox.Text + ") m.");
            }
            catch (Exception ex)
            {
                AppendLog("Alinhar: " + ex.Message);
            }
        }

        private void OnPickAnchorInRevit()
        {
            var label = _anchorPillarCombo.SelectedItem?.ToString() ?? "pilar";
            _pickHandler.Prepare(
                "Clique onde " + label + " deve ficar na planta Revit.",
                (xM, yM) =>
                {
                    Dispatcher.Invoke(() =>
                    {
                        _anchorXBox.Text = xM.ToString("0.###", CultureInfo.InvariantCulture);
                        _anchorYBox.Text = yM.ToString("0.###", CultureInfo.InvariantCulture);
                        AppendLog("Ponto Revit: (" + _anchorXBox.Text + ", " + _anchorYBox.Text + ") m.");
                        OnAlignOriginFromAnchor();
                    });
                },
                msg => Dispatcher.Invoke(() => AppendLog(msg)));
            _pickEvent.Raise();
        }

        private void OnPreviewPositions()
        {
            if (_loadedDoc == null)
            {
                AppendLog("Carrega JSON primeiro.");
                return;
            }

            try
            {
                if (!TryReadGeorefOnly(out var georef))
                {
                    return;
                }

                double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
                var sample = 0;
                foreach (var pillar in _loadedDoc.Pillars)
                {
                    var (xM, yM) = StructuralPillarPlanMapper.BboxCenterToPlanMeters(pillar, georef);
                    minX = Math.Min(minX, xM);
                    minY = Math.Min(minY, yM);
                    maxX = Math.Max(maxX, xM);
                    maxY = Math.Max(maxY, yM);
                    if (sample < 5)
                    {
                        AppendLog("  " + pillar.Text + " → (" + xM.ToString("0.##") + ", " + yM.ToString("0.##") + ") m");
                        sample++;
                    }
                }

                AppendLog(
                    "Envelope: X [" + minX.ToString("0.##") + "…" + maxX.ToString("0.##") +
                    "] Y [" + minY.ToString("0.##") + "…" + maxY.ToString("0.##") + "] m");
            }
            catch (Exception ex)
            {
                AppendLog("Pré-visualizar: " + ex.Message);
            }
        }

        private StructuralPillarRecord? GetSelectedAnchorPillar()
        {
            var label = _anchorPillarCombo.SelectedItem?.ToString()?.Trim();
            if (string.IsNullOrEmpty(label) || _loadedDoc == null)
            {
                return null;
            }

            return _loadedDoc.Pillars.FirstOrDefault(p =>
                p.Text.Equals(label, StringComparison.OrdinalIgnoreCase));
        }

        private bool TryReadGeorefOnly(out StructuralPillarGeoref georef)
        {
            georef = new StructuralPillarGeoref();
            try
            {
                georef = new StructuralPillarGeoref
                {
                    OriginXm = ParseDouble(_originXBox.Text, "origem X"),
                    OriginYm = ParseDouble(_originYBox.Text, "origem Y"),
                    MetersPerPixel = ParseDouble(_mppBox.Text, "metros por pixel"),
                    ImageWidthPx = ParseDouble(_widthBox.Text, "largura imagem"),
                    ImageHeightPx = ParseDouble(_heightBox.Text, "altura imagem"),
                    YAxisDown = true
                };
                return true;
            }
            catch (Exception ex)
            {
                AppendLog(ex.Message);
                return false;
            }
        }

        private void InferImageSizeFromBboxes(StructuralPillarJsonDocument doc)
        {
            var maxX = doc.Pillars
                .Where(p => p.BboxPx.Count >= 4)
                .Select(p => Math.Max(p.BboxPx[0], p.BboxPx[2]))
                .DefaultIfEmpty(0)
                .Max();
            var maxY = doc.Pillars
                .Where(p => p.BboxPx.Count >= 4)
                .Select(p => Math.Max(p.BboxPx[1], p.BboxPx[3]))
                .DefaultIfEmpty(0)
                .Max();
            if (maxX > 0 && string.IsNullOrWhiteSpace(_widthBox.Text))
            {
                _widthBox.Text = Math.Ceiling(maxX * 1.05).ToString(CultureInfo.InvariantCulture);
            }

            if (maxY > 0 && string.IsNullOrWhiteSpace(_heightBox.Text))
            {
                _heightBox.Text = Math.Ceiling(maxY * 1.05).ToString(CultureInfo.InvariantCulture);
            }

            AppendLog("Aviso: image_size_px em falta — estimado a partir dos bbox (confirma largura/altura).");
        }

        private void OnImport()
        {
            if (_loadedDoc == null)
            {
                AppendLog("Carrega um JSON primeiro.");
                return;
            }

            var uidoc = _uiApp.ActiveUIDocument;
            if (uidoc == null)
            {
                AppendLog("Sem documento Revit activo.");
                return;
            }

            if (!TryReadOptions(out var options))
            {
                return;
            }

            if (_loadedDoc != null && !_loadedDoc.HasStructuralGeoref &&
                Math.Abs(options.Georef.OriginXm) < 1e-9 &&
                Math.Abs(options.Georef.OriginYm) < 1e-9 &&
                string.IsNullOrWhiteSpace(_anchorXBox.Text))
            {
                AppendLog("Aviso: georef incompleto — calibra escala/origem ou usa JSON structural.pillars.v1.");
            }

            _importButton.IsEnabled = false;
            try
            {
                using var tx = new Transaction(uidoc.Document, "Importar pilares JSON");
                tx.Start();
                var result = StructuralPillarImportService.Import(uidoc.Document, _loadedDoc, options);
                tx.Commit();

                AppendLog(
                    "Concluído: criados=" + result.Created +
                    " ignorados=" + result.Skipped +
                    " falhas=" + result.Failed);
                var tail = result.LogLines;
                if (tail.Count > 40)
                {
                    tail = tail.Skip(tail.Count - 40).ToList();
                }

                foreach (var line in tail)
                {
                    AppendLog(line);
                }
            }
            catch (Exception ex)
            {
                AppendLog("Importação falhou: " + ex.Message);
            }
            finally
            {
                _importButton.IsEnabled = true;
            }
        }

        private bool TryReadOptions(out StructuralPillarImportOptions options)
        {
            if (_loadedDoc == null)
            {
                options = new StructuralPillarImportOptions();
                AppendLog("Carrega JSON primeiro.");
                return false;
            }

            var uiGeoref = new StructuralPillarGeoref
            {
                OriginXm = ParseDouble(_originXBox.Text, "origem X"),
                OriginYm = ParseDouble(_originYBox.Text, "origem Y"),
                MetersPerPixel = ParseDouble(_mppBox.Text, "metros por pixel"),
                ImageWidthPx = ParseDouble(_widthBox.Text, "largura imagem"),
                ImageHeightPx = ParseDouble(_heightBox.Text, "altura imagem"),
                YAxisDown = true,
                ExportDpi = ParseInt(_dpiBox.Text, "DPI"),
                ScaleDenominator = ParseInt(_scaleBox.Text, "escala 1:N")
            };

            StructuralPillarAlignment? uiAlignment = null;
            var anchor = GetSelectedAnchorPillar();
            if (anchor != null &&
                !string.IsNullOrWhiteSpace(_anchorXBox.Text) &&
                !string.IsNullOrWhiteSpace(_anchorYBox.Text))
            {
                uiAlignment = new StructuralPillarAlignment
                {
                    PillarText = anchor.Text,
                    RevitXm = ParseDouble(_anchorXBox.Text, "Revit X"),
                    RevitYm = ParseDouble(_anchorYBox.Text, "Revit Y")
                };
            }

            options = new StructuralPillarImportOptions
            {
                RectangularFamilyName = GetSelectedFamilyName(_familyCombo) ?? string.Empty,
                CircularFamilyName = GetSelectedFamilyName(_circularFamilyCombo) ?? string.Empty,
                LevelName = string.IsNullOrWhiteSpace(_levelCombo.Text) ? null : _levelCombo.Text.Trim(),
                Georef = StructuralPillarGeorefBuilder.BuildForImport(_loadedDoc, uiGeoref, uiAlignment),
                MinConfidence = ParseDouble(_minConfBox.Text, "confiança mínima"),
                IncludeFilterLabels = _loadedDoc.IncludeFilterLabels
            };

            if (string.IsNullOrWhiteSpace(options.RectangularFamilyName))
            {
                AppendLog("Seleciona a família de pilar rectangular.");
                return false;
            }

            var hText = _heightMBox.Text.Trim();
            if (!string.IsNullOrEmpty(hText))
            {
                var h = ParseDouble(hText, "altura pilar");
                if (h > 0)
                {
                    options.HeightMeters = h;
                }
            }

            return true;
        }

        private static int ParseInt(string text, string field)
        {
            if (!int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n))
            {
                throw new InvalidOperationException("Valor inválido: " + field);
            }

            return n;
        }

        private static double ParseDouble(string text, string field)
        {
            if (!double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) &&
                !double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out d))
            {
                throw new InvalidOperationException("Valor inválido: " + field);
            }

            return d;
        }

        private void AppendLog(string line)
        {
            _logBox.AppendText(line + Environment.NewLine);
            _logBox.ScrollToEnd();
        }

        private static TextBlock Heading(string text, int row)
        {
            var tb = new TextBlock
            {
                Text = text,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 12),
                Foreground = Brushes.DimGray
            };
            WpfGrid.SetRow(tb, row);
            return tb;
        }

        private static void AddRow(WpfGrid root, string label, UIElement input, int row)
        {
            root.Children.Add(Labeled(label, input, row));
        }

        private static UIElement Labeled(string label, UIElement input, int row)
        {
            var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            panel.Children.Add(new TextBlock
            {
                Text = label,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 4)
            });
            panel.Children.Add(input);
            WpfGrid.SetRow(panel, row);
            return panel;
        }

        private static WpfGrid TwoColumn(UIElement left, UIElement right, string leftLabel, string rightLabel)
        {
            var grid = new WpfGrid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var leftPanel = new StackPanel();
            leftPanel.Children.Add(new TextBlock { Text = leftLabel, Foreground = Brushes.Gray, FontSize = 11 });
            leftPanel.Children.Add(left);
            WpfGrid.SetColumn(leftPanel, 0);

            var rightPanel = new StackPanel();
            rightPanel.Children.Add(new TextBlock { Text = rightLabel, Foreground = Brushes.Gray, FontSize = 11 });
            rightPanel.Children.Add(right);
            WpfGrid.SetColumn(rightPanel, 2);

            grid.Children.Add(leftPanel);
            grid.Children.Add(rightPanel);
            return grid;
        }
    }
}
