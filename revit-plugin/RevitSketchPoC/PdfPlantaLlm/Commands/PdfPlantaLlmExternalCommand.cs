using Autodesk.Revit.Attributes;
using Autodesk.Revit.UI;
using RevitSketchPoC.PdfPlantaLlm.Services;
using RevitSketchPoC.PdfPlantaLlm.ViewModels;
using RevitSketchPoC.PdfPlantaLlm.Views;
using System;
using System.Threading.Tasks;

namespace RevitSketchPoC.PdfPlantaLlm.Commands
{
    [Transaction(TransactionMode.Manual)]
    public sealed class PdfPlantaLlmExternalCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, Autodesk.Revit.DB.ElementSet elements)
        {
            try
            {
                var window = new PdfPlantaLlmWindow();

                window.ViewModel.PreviewRequested += (_, request) =>
                {
                    window.ViewModel.IsBusy = true;
                    window.ViewModel.AppendStatus("A gerar preview do PDF…");

                    _ = Task.Run(() =>
                    {
                        try
                        {
                            var result = PdfPlantaLlmPreviewService.GeneratePreview(request);
                            window.Dispatcher.Invoke(() =>
                            {
                                window.ViewModel.SetPreviewResult(result);
                                window.ViewModel.AppendStatus("Preview: " + result.PreviewPngPath);
                                window.ViewModel.IsBusy = false;

                                try
                                {
                                    OpenZoneEditor(window, result.OutputRoot);
                                }
                                catch (Exception editorEx)
                                {
                                    window.ViewModel.AppendStatus("Editor: " + editorEx.Message);
                                }
                            });
                        }
                        catch (Exception ex)
                        {
                            window.Dispatcher.Invoke(() =>
                            {
                                window.ViewModel.AppendStatus("Falha: " + ex.Message);
                                window.ViewModel.IsBusy = false;
                            });
                        }
                    });
                };

                window.Show();
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                return Result.Failed;
            }
        }

        private static void OpenZoneEditor(PdfPlantaLlmWindow window, string outputRoot)
        {
            var editor = PdfPlantaLlmViewModel.CreateZoneEditor(outputRoot);
            editor.Owner = window;
            editor.ZonesExported += (_, _) => window.ViewModel.RefreshAfterZonesExported();
            editor.ShowDialog();
            if (editor.ZonesWereExported)
            {
                window.ViewModel.RefreshAfterZonesExported();
                window.ViewModel.AppendStatus("2 PNGs guardados (planta + descrição).");
            }
        }
    }
}
