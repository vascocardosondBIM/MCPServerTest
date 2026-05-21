using Microsoft.Win32;
using RevitSketchPoC.Core.ViewModels;
using RevitSketchPoC.PdfExtract.Configuration;
using RevitSketchPoC.PdfExtract.Contracts;
using RevitSketchPoC.PdfExtract.Services;
using RevitSketchPoC.PdfExtract.Views;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace RevitSketchPoC.PdfExtract.ViewModels
{
    public sealed class PdfExtractViewModel : INotifyPropertyChanged
    {
        private string? _pdfPath;
        private int _pdfPageNumber = 1;
        private bool _isBusy;
        private string? _status;
        private string? _outputRootPath;
        private string? _extractionSummary;
        private readonly RelayCommand _generateCommand;
        private readonly RelayCommand _openFolderCommand;
        private readonly RelayCommand _openZoneEditorCommand;

        public event PropertyChangedEventHandler? PropertyChanged;
        public event EventHandler<PdfExtractPreviewRequest>? PreviewRequested;

        public PdfExtractViewModel()
        {
            _generateCommand = new RelayCommand(_ => RaisePreviewRequested(), _ => CanGenerate());
            _openFolderCommand = new RelayCommand(_ => OpenOutputFolder(), _ => CanOpenFolder());
            _openZoneEditorCommand = new RelayCommand(_ => OpenZoneEditor(), _ => CanOpenZoneEditor());
        }

        public string? PdfPath
        {
            get => _pdfPath;
            set { _pdfPath = value; OnPropertyChanged(); _generateCommand.RaiseCanExecuteChanged(); }
        }

        public int PdfPageNumber
        {
            get => _pdfPageNumber;
            set { _pdfPageNumber = value < 1 ? 1 : value; OnPropertyChanged(); }
        }

        public bool IsBusy
        {
            get => _isBusy;
            set
            {
                _isBusy = value;
                OnPropertyChanged();
                _generateCommand.RaiseCanExecuteChanged();
                _openFolderCommand.RaiseCanExecuteChanged();
                _openZoneEditorCommand.RaiseCanExecuteChanged();
            }
        }

        public string? Status { get => _status; set { _status = value; OnPropertyChanged(); } }
        public string? ExtractionSummary { get => _extractionSummary; set { _extractionSummary = value; OnPropertyChanged(); } }

        public ICommand BrowsePdfCommand => new RelayCommand(_ => BrowsePdf());
        public ICommand GenerateJsonCommand => _generateCommand;
        public ICommand OpenFolderCommand => _openFolderCommand;
        public ICommand OpenRegionEditorCommand => _openZoneEditorCommand;

        public void AppendStatus(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            Status = string.IsNullOrWhiteSpace(Status) ? line.Trim() : Status + Environment.NewLine + line.Trim();
        }

        public void SetPreviewResult(PdfExtractPreviewResult result)
        {
            _outputRootPath = result.OutputRoot;
            ExtractionSummary =
                "Preview gerado (baixa resolução)." + Environment.NewLine +
                "Pasta: " + result.OutputRoot + Environment.NewLine +
                "Imagem: " + result.PreviewPngPath + Environment.NewLine + Environment.NewLine +
                "Passo seguinte: define as 2 zonas (Planta e Descrição) no editor.";
            _openFolderCommand.RaiseCanExecuteChanged();
            _openZoneEditorCommand.RaiseCanExecuteChanged();
        }

        public void RefreshAfterZonesExported()
        {
            if (string.IsNullOrWhiteSpace(_outputRootPath) || !Directory.Exists(_outputRootPath))
            {
                return;
            }

            var planta = Path.Combine(
                _outputRootPath,
                PdfExtractArtifactLayout.ZonesRootDir,
                PdfExtractArtifactLayout.ZonePlantaId,
                PdfExtractArtifactLayout.ZonePreviewPng);
            var descricao = Path.Combine(
                _outputRootPath,
                PdfExtractArtifactLayout.ZonesRootDir,
                PdfExtractArtifactLayout.ZoneDescricaoId,
                PdfExtractArtifactLayout.ZonePreviewPng);

            var sb = new System.Text.StringBuilder();
            sb.AppendLine("Zonas exportadas.");
            sb.AppendLine("Pasta: " + _outputRootPath);
            sb.AppendLine("• Planta PNG: " + (File.Exists(planta) ? planta : "(em falta)"));
            sb.AppendLine("• Descrição PNG: " + (File.Exists(descricao) ? descricao : "(em falta)"));
            sb.AppendLine("Índice: " + Path.Combine(_outputRootPath, PdfExtractArtifactLayout.ZonesIndexFileName));

            var countsDoc = PdfPlantaCountService.TryLoadFromOutputRoot(_outputRootPath);
            if (countsDoc != null)
            {
                countsDoc.TierProfile ??= PdfTierClassifierService.TryLoadFromOutputRoot(_outputRootPath);
                sb.AppendLine();
                sb.AppendLine(PdfPlantaCountService.FormatAsText(countsDoc));
            }

            ExtractionSummary = sb.ToString().TrimEnd();
        }

        private void BrowsePdf()
        {
            var dialog = new OpenFileDialog { Filter = "PDF|*.pdf|All files|*.*" };
            if (dialog.ShowDialog() != true) return;
            PdfPath = dialog.FileName;
            Status = null;
            ExtractionSummary = null;
            _outputRootPath = null;
            _openFolderCommand.RaiseCanExecuteChanged();
            _openZoneEditorCommand.RaiseCanExecuteChanged();
        }

        private bool CanGenerate() => !IsBusy && !string.IsNullOrWhiteSpace(PdfPath) && File.Exists(PdfPath!);

        private bool CanOpenZoneEditor() =>
            !IsBusy &&
            !string.IsNullOrWhiteSpace(_outputRootPath) &&
            Directory.Exists(_outputRootPath) &&
            File.Exists(Path.Combine(_outputRootPath, PdfExtractArtifactLayout.PreviewPagePng));

        private void OpenZoneEditor()
        {
            if (!CanOpenZoneEditor())
            {
                AppendStatus("Gera o preview primeiro.");
                return;
            }

            try
            {
                var editor = new PdfZoneEditorWindow(_outputRootPath!);
                editor.Owner = System.Windows.Application.Current?.Windows
                    .OfType<PdfExtractWindow>()
                    .FirstOrDefault();
                editor.ShowDialog();
                if (editor.ZonesWereExported)
                {
                    RefreshAfterZonesExported();
                    AppendStatus("Zonas exportadas + contagens da planta (ver painel Estado).");
                }
            }
            catch (Exception ex)
            {
                AppendStatus(
                    "Editor de zonas: " + ex.Message +
                    (ex.InnerException != null ? " | " + ex.InnerException.Message : string.Empty));
            }
        }

        private void RaisePreviewRequested()
        {
            if (!CanGenerate())
            {
                Status = "Seleciona um PDF válido primeiro.";
                return;
            }

            PreviewRequested?.Invoke(this, new PdfExtractPreviewRequest
            {
                PdfPath = PdfPath ?? string.Empty,
                PdfPageNumber = PdfPageNumber,
                PreviewDpi = PdfExtractRasterPresets.PreviewDpi
            });
        }

        private bool CanOpenFolder() =>
            !IsBusy &&
            !string.IsNullOrWhiteSpace(_outputRootPath) &&
            Directory.Exists(_outputRootPath);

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

        private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
