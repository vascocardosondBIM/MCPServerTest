using Microsoft.Win32;
using RevitSketchPoC.Core.ViewModels;
using RevitSketchPoC.PdfExtract.Configuration;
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
using System.Windows.Input;

namespace RevitSketchPoC.PdfPlantaLlm.ViewModels
{
    public sealed class PdfPlantaLlmViewModel : INotifyPropertyChanged
    {
        private string? _pdfPath;
        private int _pdfPageNumber = 1;
        private bool _isBusy;
        private string? _status;
        private string? _outputRootPath;
        private string? _summary;
        private readonly RelayCommand _generateCommand;
        private readonly RelayCommand _openFolderCommand;
        private readonly RelayCommand _openZoneEditorCommand;

        public event PropertyChangedEventHandler? PropertyChanged;
        public event EventHandler<PdfPlantaLlmPreviewRequest>? PreviewRequested;

        public PdfPlantaLlmViewModel()
        {
            _generateCommand = new RelayCommand(_ => RaisePreviewRequested(), _ => CanGenerate());
            _openFolderCommand = new RelayCommand(_ => OpenOutputFolder(), _ => CanOpenFolder());
            _openZoneEditorCommand = new RelayCommand(_ => OpenZoneEditor(), _ => CanOpenZoneEditor());
        }

        public string? PdfPath
        {
            get => _pdfPath;
            set { _pdfPath = value; OnPropertyChanged(); RefreshCommands(); }
        }

        public int PdfPageNumber
        {
            get => _pdfPageNumber;
            set { _pdfPageNumber = value < 1 ? 1 : value; OnPropertyChanged(); }
        }

        public bool IsBusy
        {
            get => _isBusy;
            set { _isBusy = value; OnPropertyChanged(); RefreshCommands(); }
        }

        public string? Status { get => _status; set { _status = value; OnPropertyChanged(); } }
        public string? Summary { get => _summary; set { _summary = value; OnPropertyChanged(); } }

        public ICommand BrowsePdfCommand => new RelayCommand(_ => BrowsePdf());
        public ICommand GeneratePreviewCommand => _generateCommand;
        public ICommand OpenFolderCommand => _openFolderCommand;
        public ICommand OpenZoneEditorCommand => _openZoneEditorCommand;

        public void AppendStatus(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            Status = string.IsNullOrWhiteSpace(Status) ? line.Trim() : Status + Environment.NewLine + line.Trim();
        }

        public void SetPreviewResult(PdfPlantaLlmPreviewResult result)
        {
            _outputRootPath = result.OutputRoot;
            Summary =
                "Preview gerado." + Environment.NewLine +
                "Pasta: " + result.OutputRoot + Environment.NewLine +
                "Imagem: " + result.PreviewPngPath + Environment.NewLine + Environment.NewLine +
                "Passo seguinte: define Planta e Descrição e exporta os 2 PNGs.";
            RefreshCommands();
        }

        public void RefreshAfterZonesExported()
        {
            if (string.IsNullOrWhiteSpace(_outputRootPath) || !Directory.Exists(_outputRootPath))
            {
                return;
            }

            var planta = PdfPlantaLlmArtifactLayout.GetPlantaPreviewPath(_outputRootPath);
            var descricao = Path.Combine(
                _outputRootPath,
                PdfPlantaLlmArtifactLayout.ZonesRootDir,
                PdfPlantaLlmArtifactLayout.ZoneDescricaoId,
                PdfPlantaLlmArtifactLayout.ZonePreviewPng);

            Summary =
                "Exportação concluída." + Environment.NewLine +
                "Pasta: " + _outputRootPath + Environment.NewLine +
                "• Planta: " + (File.Exists(planta) ? planta : "(em falta)") + Environment.NewLine +
                "• Descrição: " + (File.Exists(descricao) ? descricao : "(em falta)");
            RefreshCommands();
        }

        private void BrowsePdf()
        {
            var dialog = new OpenFileDialog { Filter = "PDF|*.pdf|All files|*.*" };
            if (dialog.ShowDialog() != true) return;
            PdfPath = dialog.FileName;
            Status = null;
            Summary = null;
            _outputRootPath = null;
            RefreshCommands();
        }

        private bool CanGenerate() => !IsBusy && !string.IsNullOrWhiteSpace(PdfPath) && File.Exists(PdfPath!);

        private bool CanOpenZoneEditor() =>
            !IsBusy &&
            !string.IsNullOrWhiteSpace(_outputRootPath) &&
            Directory.Exists(_outputRootPath) &&
            File.Exists(Path.Combine(_outputRootPath, PdfPlantaLlmArtifactLayout.PreviewPagePng));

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
                var editor = CreateZoneEditor(_outputRootPath);
                editor.Owner = System.Windows.Application.Current?.Windows
                    .OfType<PdfPlantaLlmWindow>()
                    .FirstOrDefault();
                editor.ZonesExported += (_, _) => RefreshAfterZonesExported();
                editor.ShowDialog();
                if (editor.ZonesWereExported)
                {
                    RefreshAfterZonesExported();
                    AppendStatus("2 PNGs guardados (planta + descrição).");
                }
            }
            catch (Exception ex)
            {
                AppendStatus(
                    "Editor de zonas: " + ex.Message +
                    (ex.InnerException != null ? " | " + ex.InnerException.Message : string.Empty));
            }
        }

        internal static PdfZoneEditorWindow CreateZoneEditor(string outputRoot)
        {
            return new PdfZoneEditorWindow(outputRoot)
            {
                ShowColorExtractionButtons = false,
                ZonesIndexFileName = PdfPlantaLlmArtifactLayout.ZonesIndexFileName,
                CustomZoneExport = (root, plantaNorm, descNorm) =>
                {
                    var export = PdfPlantaLlmZoneExportService.Export(
                        root,
                        new PdfZoneDefinition { BboxNorm = plantaNorm },
                        new PdfZoneDefinition { BboxNorm = descNorm });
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
                PreviewDpi = PdfExtractRasterPresets.PreviewDpi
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
        }

        private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
