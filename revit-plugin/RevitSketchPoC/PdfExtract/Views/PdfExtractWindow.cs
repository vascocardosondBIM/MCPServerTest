using RevitSketchPoC.PdfExtract.ViewModels;
using System;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;

namespace RevitSketchPoC.PdfExtract.Views
{
    public sealed class PdfExtractWindow : Window
    {
        private const string LayoutResourceName =
            "RevitSketchPoC.PdfExtract.Views.PdfExtractWindow.xaml";

        public PdfExtractViewModel ViewModel { get; }

        public PdfExtractWindow()
        {
            Title = "PDF Extract — zonas planta / descrição";
            Width = 920;
            Height = 720;
            MinWidth = 720;
            MinHeight = 560;
            ResizeMode = ResizeMode.CanResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Brushes.White;
            FontFamily = new FontFamily("Segoe UI");

            ViewModel = new PdfExtractViewModel();
            DataContext = ViewModel;
            Content = LoadLayoutFromXaml();
            Closing += OnClosingWhileBusy;
        }

        private static UIElement LoadLayoutFromXaml()
        {
            var asm = Assembly.GetExecutingAssembly();
            using var stream = OpenLayoutStream(asm, LayoutResourceName);
            var root = XamlReader.Load(stream);
            if (root is not UIElement element)
            {
                throw new InvalidOperationException("PdfExtractWindow.xaml root must be a UIElement.");
            }

            return element;
        }

        private static Stream OpenLayoutStream(Assembly asm, string logicalName)
        {
            var stream = asm.GetManifestResourceStream(logicalName);
            if (stream != null) return stream;

            foreach (var name in asm.GetManifestResourceNames())
            {
                if (name.EndsWith("PdfExtractWindow.xaml", StringComparison.OrdinalIgnoreCase))
                {
                    stream = asm.GetManifestResourceStream(name);
                    if (stream != null) return stream;
                }
            }

            throw new InvalidOperationException(
                "Embedded XAML not found. Expected \"" + logicalName + "\".");
        }

        private void OnClosingWhileBusy(object? sender, CancelEventArgs e)
        {
            if (ViewModel.IsBusy)
            {
                e.Cancel = true;
                ViewModel.AppendStatus("Aguarda a operação terminar antes de fechar.");
            }
        }
    }
}
