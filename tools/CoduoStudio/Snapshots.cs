#if DEBUG
namespace CoduoStudio;

/// <summary>
/// Debug builds only: with CODUO_STUDIO_SNAPSHOT=&lt;folder&gt; the Studio photographs each page into that folder and closes, so its look can
/// be checked without clicking through it. CODUO_STUDIO_PHOTOS=&lt;folder&gt; also cuts the photos there for the last picture.
/// </summary>
internal static class Snapshots
{
    public static void Attach(MainForm form)
    {
        var folder = Environment.GetEnvironmentVariable("CODUO_STUDIO_SNAPSHOT");
        if (string.IsNullOrWhiteSpace(folder)) return;
        Directory.CreateDirectory(folder);
        form.Shown += async (_, _) =>
        {
            await Task.Delay(600);
            for (var i = 0; i < form.Pages.Length; i++)
            {
                form.ShowPage(i);
                await Task.Delay(400);
                Shoot(form, Path.Combine(folder, $"page{i}.png"));
                if (form.Pages[i] is KeysPage keys)
                {
                    keys.ShowExample();
                    await Task.Delay(200);
                    Shoot(form, Path.Combine(folder, $"page{i}-plan.png"));
                    var calendar = keys.Until.Open();
                    await Task.Delay(400);
                    Shoot(calendar, Path.Combine(folder, $"page{i}-calendar.png"));
                    calendar.ShowMonths(true);
                    Shoot(calendar, Path.Combine(folder, $"page{i}-months.png"));
                    Shoot(form, Path.Combine(folder, $"page{i}-open.png"));
                    (calendar.Parent as ToolStripDropDown)?.Close();
                }
                if (form.Pages[i] is InstallerPage installer)
                {
                    installer.Server.SelectedIndex = 1;
                    await Task.Delay(400);
                    Shoot(form, Path.Combine(folder, $"page{i}-test.png"));
                    installer.Server.SelectedIndex = 0;
                }
            }
            var photos = Environment.GetEnvironmentVariable("CODUO_STUDIO_PHOTOS");
            if (!string.IsNullOrWhiteSpace(photos) && form.Pages[^1] is CutoutPage cutout)
            {
                cutout.AddPhotos([photos]);
                await Task.Delay(1500);
                Shoot(form, Path.Combine(folder, "page2-added.png"));
                var run = cutout.RunAsync();
                await Task.Delay(2500);
                Shoot(form, Path.Combine(folder, "page2-working.png"));
                await run;
                cutout.List.SelectedIndex = 0;
                await Task.Delay(1500);
                Shoot(form, Path.Combine(folder, "page2-done.png"));
            }
            form.Close();
        };
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);

    /// <summary>One control on its own (the calendar is a window apart from the form).</summary>
    private static void Shoot(Control control, string path)
    {
        control.Refresh();
        using var picture = new Bitmap(control.Width, control.Height);
        control.DrawToBitmap(picture, control.ClientRectangle);
        picture.Save(path);
    }

    /// <summary>The window as drawn, even when another window covers it (PW_RENDERFULLCONTENT), cropped to its client area.</summary>
    private static void Shoot(Form form, string path)
    {
        form.Refresh();
        using var whole = new Bitmap(form.Width, form.Height);
        using (var g = Graphics.FromImage(whole))
        {
            var hdc = g.GetHdc();
            try { PrintWindow(form.Handle, hdc, 2); }
            finally { g.ReleaseHdc(hdc); }
        }
        var client = form.RectangleToScreen(form.ClientRectangle);
        var offset = new Point(client.X - form.Left, client.Y - form.Top);
        using var crop = whole.Clone(new Rectangle(offset, client.Size), whole.PixelFormat);
        crop.Save(path);
    }
}
#endif
