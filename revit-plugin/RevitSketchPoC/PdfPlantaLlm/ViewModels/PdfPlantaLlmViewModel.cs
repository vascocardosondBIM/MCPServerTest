using Microsoft.Win32;
using RevitSketchPoC.Core;
using RevitSketchPoC.Core.Configuration;
using RevitSketchPoC.Core.ViewModels;
using RevitSketchPoC.PdfExtract.Contracts;
using RevitSketchPoC.PdfExtract.Views;
using RevitSketchPoC.PdfPlantaLlm.Configuration;
using RevitSketchPoC.PdfPlantaLlm.Contracts;
using RevitSketchPoC.PdfPlantaLlm.Services;
using RevitSketchPoC.PdfPlantaLlm.Views;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;

namespace RevitSketchPoC.PdfPlantaLlm.ViewModels
{
    public sealed class PdfPlantaLlmViewModel : INotifyPropertyChanged
    {
        private readonly PluginSettings _settings;
        private readonly RelayCommand _generateCommand;
        private readonly RelayCommand _openFolderCommand;
        private readonly RelayCommand _openZoneEditorCommand;
        private readonly RelayCommand _reanalyzePlantaCommand;
        private CancellationTokenSource? _analysisCts;

        private string? _pdfPath;
        private int _pdfPageNumber = 1;
        private bool _isBusy;
        private string? _status;
        private string? _outputRootPath;
        private string? _summary;
        private bool _zonesExported;

        public event PropertyChangedEventHandler? PropertyChanged;
        public event EventHandler<PdfPlantaLlmPreviewRequest>? PreviewRequested;

        public string LlmProviderDisplay { get; }

        public PdfPlantaLlmViewModel(PluginSettings settings)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            LlmProviderDisplay = LlmSettingsDisplay.FormatProviderLine(_settings);
            _generateCommand = new RelayCommand(_ => RaisePreviewRequested(), _ => CanGenerate());
            _openFolderCommand = new RelayCommand(_ => OpenOutputFolder(), _ => CanOpenFolder());
            _openZoneEditorCommand = new RelayCommand(_ => OpenZoneEditor(), _ => CanOpenZoneEditor());
            _reanalyzePlantaCommand = new RelayCommand(_ => RequestStructureAnalysis(), _ => CanReanalyzePlanta());
        }

        public string? PdfPath
        {
            get => _pdfPath;
            set
            {
                _pdfPath = value;
                OnPropertyChanged();
                RefreshCommands();
            }
        }

        public int PdfPageNumber
        {
            get => _pdfPageNumber;
            set
            {
                _pdfPageNumber = value < 1 ? 1 : value;
                OnPropertyChanged();
            }
        }

        public bool IsBusy
        {
            get => _isBusy;
            set
            {
                _isBusy = value;
                OnPropertyChanged();
                RefreshCommands();
            }
        }

        public string? Status { get => _status; set { _status = value; OnPropertyChanged(); } }
        public string? Summary { get => _summary; set { _summary = value; OnPropertyChanged(); } }

        public ICommand BrowsePdfCommand => new RelayCommand(_ => BrowsePdf());
        public ICommand GeneratePreviewCommand => _generateCommand;
        public ICommand OpenFolderCommand => _openFolderCommand;
        public ICommand OpenZoneEditorCommand => _openZoneEditorCommand;
        public ICommand ReanalyzePlantaCommand => _reanalyzePlantaCommand;

        public void AppendStatus(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            Status = string.IsNullOrWhiteSpace(Status) ? line.Trim() : Status + Environment.NewLine + line.Trim();
        }

        public void SetPreviewResult(PdfPlantaLlmPreviewResult result)
        {
            _outputRootPath = result.OutputRoot;
            _zonesExported = false;
            Summary =
                "Preview gerado." + Environment.NewLine +
                "Pasta: " + result.OutputRoot + Environment.NewLine +
                "Imagem: " + result.PreviewPngPath + Environment.NewLine + Environment.NewLine +
                "Passo seguinte: define Planta e Descrição e exporta os 2 PNGs em alta resolução (até " +
                PdfPlantaLlmRasterPresets.ZoneExportDpi + " DPI).";
            RefreshCommands();
        }

        public void RefreshAfterZonesExported()
        {
            if (string.IsNullOrWhiteSpace(_outputRootPath) || !Directory.Exists(_outputRootPath))
            {
                return;
            }

            _zonesExported = true;
            var planta = PdfPlantaLlmArtifactLayout.GetPlantaPreviewPath(_outputRootPath);
            var descricao = PdfPlantaLlmArtifactLayout.GetDescricaoPreviewPath(_outputRootPath);

            Summary =
                "Exportação concluída." + Environment.NewLine +
                "Pasta: " + _outputRootPath + Environment.NewLine +
                "• Planta: " + (File.Exists(planta) ? planta : "(em falta)") + Environment.NewLine +
                "• Descrição: " + (File.Exists(descricao) ? descricao : "(em falta)") + Environment.NewLine +
                Environment.NewLine +
                "(A aguardar PaddleOCR + LLM (padrão tags pilares)…)";
            RefreshCommands();
        }

        public void ApplyStructureAnalysis(PdfPlantaPillarTagAnalysis analysis)
        {
            if (string.IsNullOrWhiteSpace(_outputRootPath))
            {
                Summary = PdfPlantaLlmStructureAnalysisService.FormatSummary(analysis);
                return;
            }

            var planta = PdfPlantaLlmArtifactLayout.GetPlantaPreviewPath(_outputRootPath);
            var descricao = PdfPlantaLlmArtifactLayout.GetDescricaoPreviewPath(_outputRootPath);
            Summary =
                "Exportação concluída." + Environment.NewLine +
                "Pasta: " + _outputRootPath + Environment.NewLine +
                "• Planta: " + (File.Exists(planta) ? planta : "(em falta)") + Environment.NewLine +
                "• Descrição: " + (File.Exists(descricao) ? descricao : "(em falta)") + Environment.NewLine +
                Environment.NewLine +
                PdfPlantaLlmStructureAnalysisService.FormatSummary(analysis);
            RefreshCommands();
        }

        public string? GetOutputRootForEditor() => _outputRootPath;

        public void OnZoneEditorClosed(bool zonesWereExported)
        {
            if (!zonesWereExported)
            {
                return;
            }

            RefreshAfterZonesExported();
            AppendStatus(
                "2 PNGs guardados @ até " + PdfPlantaLlmRasterPresets.ZoneExportDpi +
                " DPI (PyMuPDF — ver zones_export_meta.json).");
            RequestStructureAnalysis();
        }

        public void RequestStructureAnalysis()
        {
            if (!CanReanalyzePlanta())
            {
                AppendStatus("Exporta as zonas Planta e Descrição antes de analisar.");
                return;
            }

            _analysisCts?.Cancel();
            _analysisCts = new CancellationTokenSource();
            var token = _analysisCts.Token;
            var outputRoot = _outputRootPath!;

            IsBusy = true;
            AppendStatus("Pipeline: PaddleOCR (planta) + LLM (padrão Pxxx) → normalizar → filtrar…");

            _ = Task.Run(async () =>
            {
                try
                {
                    var service = new PdfPlantaLlmStructureAnalysisService(_settings);
                    var progress = new Progress<string>(line =>
                    {
                        System.Windows.Application.Current?.Dispatcher.Invoke(() => AppendStatus(line));
                    });
                    var analysis = await service.AnalyzeAsync(outputRoot, token, progress).ConfigureAwait(false);
                    if (token.IsCancellationRequested)
                    {
                        return;
                    }

                    System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                    {
                        ApplyStructureAnalysis(analysis);
                        AppendStatus("Análise concluída (OCR + tags pilares filtradas).");
                        IsBusy = false;
                    });
                }
                catch (OperationCanceledException)
                {
                    System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                    {
                        AppendStatus("Análise LLM cancelada.");
                        IsBusy = false;
                    });
                }
                catch (Exception ex)
                {
                    System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                    {
                        AppendStatus("Falha na análise LLM: " + ex.Message);
                        IsBusy = false;
                    });
                }
            }, token);
        }

        private void BrowsePdf()
        {
            var dialog = new OpenFileDialog { Filter = "PDF|*.pdf|All files|*.*" };
            if (dialog.ShowDialog() != true) return;
            PdfPath = dialog.FileName;
            Status = null;
            Summary = null;
            _outputRootPath = null;
            _zonesExported = false;
            RefreshCommands();
        }

        private bool CanGenerate() => !IsBusy && !string.IsNullOrWhiteSpace(PdfPath) && File.Exists(PdfPath!);

        private bool CanOpenZoneEditor() =>
            !IsBusy &&
            !string.IsNullOrWhiteSpace(_outputRootPath) &&
            Directory.Exists(_outputRootPath) &&
            File.Exists(Path.Combine(_outputRootPath, PdfPlantaLlmArtifactLayout.PreviewPagePng));

        private bool CanReanalyzePlanta() =>
            !IsBusy &&
            _zonesExported &&
            !string.IsNullOrWhiteSpace(_outputRootPath) &&
            Directory.Exists(_outputRootPath) &&
            File.Exists(PdfPlantaLlmArtifactLayout.GetPlantaPreviewPath(_outputRootPath)) &&
            File.Exists(PdfPlantaLlmArtifactLayout.GetDescricaoPreviewPath(_outputRootPath));

        private bool CanOpenFolder() =>
            !IsBusy &&
            !string.IsNullOrWhiteSpace(_outputRootPath) &&
            Directory.Exists(_outputRootPath);

        private void OpenZoneEditor()
        {
            if (!CanOpenZoneEditor() || string.IsNullOrWhiteSpace(_outputRootPath))
            {
                AppendStatus("Gera o preview primeiro.");
                return;
            }

            try
            {
                var editor = CreateZoneEditor(_outputRootPath, _settings);
                editor.Owner = System.Windows.Application.Current?.Windows
                    .OfType<PdfPlantaLlmWindow>()
                    .FirstOrDefault();
                editor.ShowDialog();
                OnZoneEditorClosed(editor.ZonesWereExported);
            }
            catch (Exception ex)
            {
                AppendStatus(
                    "Editor de zonas: " + ex.Message +
                    (ex.InnerException != null ? " | " + ex.InnerException.Message : string.Empty));
            }
        }

        internal static PdfZoneEditorWindow CreateZoneEditor(string outputRoot, PluginSettings settings)
        {
            var python = PdfPlantaLlmPythonPaths.ResolveScripts(settings);
            return new PdfZoneEditorWindow(outputRoot, showColorExtractionButtons: false)
            {
                ZonesIndexFileName = PdfPlantaLlmArtifactLayout.ZonesIndexFileName,
                CustomZoneExport = (root, plantaNorm, descNorm) =>
                {
                    var export = PdfPlantaLlmZoneExportService.Export(
                        root,
                        new PdfZoneDefinition { BboxNorm = plantaNorm },
                        new PdfZoneDefinition { BboxNorm = descNorm },
                        python);
                    return export.ExportedPngPaths;
                }
            };
        }

        private void RaisePreviewRequested()
        {
            if (!CanGenerate())
            {
                Status = "Seleciona um PDF válido primeiro.";
                return;
            }

            PreviewRequested?.Invoke(this, new PdfPlantaLlmPreviewRequest
            {
                PdfPath = PdfPath ?? string.Empty,
                PdfPageNumber = PdfPageNumber,
                PreviewDpi = PdfPlantaLlmRasterPresets.PreviewDpi,
                PythonExecutablePath = PdfPlantaLlmPythonPaths.ResolveScripts(_settings)
            });
        }

        private void OpenOutputFolder()
        {
            if (!CanOpenFolder())
            {
                Status = "Não há pasta de output disponível.";
                return;
            }

            Process.Start(new ProcessStartInfo { FileName = _outputRootPath, UseShellExecute = true });
            AppendStatus("Pasta aberta: " + _outputRootPath);
        }

        private void RefreshCommands()
        {
            _generateCommand.RaiseCanExecuteChanged();
            _openFolderCommand.RaiseCanExecuteChanged();
            _openZoneEditorCommand.RaiseCanExecuteChanged();
            _reanalyzePlantaCommand.RaiseCanExecuteChanged();
        }

        private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
