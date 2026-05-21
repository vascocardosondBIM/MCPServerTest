using Autodesk.Revit.Attributes;
using Autodesk.Revit.UI;
using RevitSketchPoC.PdfExtract.Services;
using RevitSketchPoC.PdfExtract.Views;
using System;
using System.Threading.Tasks;

namespace RevitSketchPoC.PdfExtract.Commands
{
    [Transaction(TransactionMode.Manual)]
    public sealed class PdfExtractExternalCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, Autodesk.Revit.DB.ElementSet elements)
        {
            try
            {
                var window = new PdfExtractWindow();

                window.ViewModel.PreviewRequested += (_, request) =>
                {
                    window.ViewModel.IsBusy = true;
                    window.ViewModel.AppendStatus("A gerar preview de baixa resolução (sem extração vectorial)...");

                    _ = Task.Run(() =>
                    {
                        try
                        {
                            var result = PdfExtractPreviewService.GeneratePreview(request);
                            window.Dispatcher.Invoke(() =>
                            {
                                window.ViewModel.SetPreviewResult(result);
                                window.ViewModel.AppendStatus("Preview: " + result.PreviewPngPath);
                                window.ViewModel.AppendStatus("Output: " + result.OutputRoot);
                                window.ViewModel.IsBusy = false;

                                try
                                {
                                    var editor = new PdfZoneEditorWindow(result.OutputRoot)
                                    {
                                        Owner = window
                                    };
                                    editor.ShowDialog();
                                    if (editor.ZonesWereExported)
                                    {
                                        window.ViewModel.RefreshAfterZonesExported();
                                        window.ViewModel.AppendStatus(
                                            "Zonas exportadas + contagens da planta (painel Estado).");
                                    }
                                }
                                catch (Exception editorEx)
                                {
                                    window.ViewModel.AppendStatus(
                                        "Editor de zonas: " + editorEx.Message +
                                        (editorEx.InnerException != null
                                            ? " | " + editorEx.InnerException.Message
                                            : string.Empty));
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
    }
}
