using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using System;

namespace RevitSketchPoC.StructuralImport.Services
{
    public sealed class StructuralImportPickPointHandler : IExternalEventHandler
    {
        private readonly object _gate = new object();
        private string _prompt = "Clique a posição do pilar de referência na planta.";
        private Action<double, double>? _onPickedMeters;
        private Action<string>? _onCancelled;

        public void Prepare(string prompt, Action<double, double> onPickedMeters, Action<string> onCancelled)
        {
            lock (_gate)
            {
                _prompt = prompt;
                _onPickedMeters = onPickedMeters;
                _onCancelled = onCancelled;
            }
        }

        public void Execute(UIApplication app)
        {
            Action<double, double>? onPicked;
            Action<string>? onCancelled;
            string prompt;

            lock (_gate)
            {
                onPicked = _onPickedMeters;
                onCancelled = _onCancelled;
                prompt = _prompt;
                _onPickedMeters = null;
                _onCancelled = null;
            }

            try
            {
                var uidoc = app.ActiveUIDocument;
                if (uidoc == null)
                {
                    onCancelled?.Invoke("Sem documento Revit activo.");
                    return;
                }

                var pt = uidoc.Selection.PickPoint(prompt);
                var xM = pt.X * 0.3048;
                var yM = pt.Y * 0.3048;
                onPicked?.Invoke(xM, yM);
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                onCancelled?.Invoke("Selecção cancelada.");
            }
            catch (Exception ex)
            {
                onCancelled?.Invoke(ex.Message);
            }
        }

        public string GetName() => "StructuralImportPickPoint";
    }
}
