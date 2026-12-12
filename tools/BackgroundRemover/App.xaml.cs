using System.Windows;
using System.Windows.Threading;

namespace BackgroundRemover;

public partial class App : Application
{
    /// <summary>A surprise is shown and the app carries on: one bad photo must not close the window with the others in it.</summary>
    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(e.Exception.Message, "Background remover", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }
}
