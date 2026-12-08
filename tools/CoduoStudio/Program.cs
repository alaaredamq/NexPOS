namespace CoduoStudio;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        using (var screen = Graphics.FromHwnd(IntPtr.Zero)) Ui.Theme.UseDpi((int)Math.Round(screen.DpiX));
        var form = new MainForm();
#if DEBUG
        Snapshots.Attach(form);
#endif
        System.Windows.Forms.Application.Run(form);
    }
}
