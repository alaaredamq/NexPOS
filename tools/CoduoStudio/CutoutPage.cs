using System.Diagnostics;
using Application.Services.Products.Cutout;
using CoduoStudio.Cutout;
using CoduoStudio.Ui;
using Microsoft.ML.OnnxRuntime;
using static CoduoStudio.Ui.Theme;

namespace CoduoStudio;

/// <summary>
/// The Background remover page: product photos in, clean cut-outs out, with the same model and the same code as the POS's "Remove
/// background" (Application/Services/Products/Cutout, linked into this app). Everything runs on this PC.
/// </summary>
internal sealed class CutoutPage : StudioPage
{
    private readonly ModelStore _model = new();
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "CoduoStudio", "cutouts", Guid.NewGuid().ToString("N")[..8]);

    private readonly DropZone _drop = new() { Dock = DockStyle.Fill };
    private readonly PhotoList _list = new() { Dock = DockStyle.Fill, Visible = false };
    private readonly Panel _listHost = new() { Dock = DockStyle.Fill, BackColor = Color.Transparent };
    private readonly Panel _gap = new() { Dock = DockStyle.Top, BackColor = Color.Transparent, Visible = false };
    private readonly Card _photos = new("Photos", "Nothing added yet");
    private readonly PillButton _run = new("Remove backgrounds", ButtonLook.Primary, GlyphSparkle) { Enabled = false };
    private readonly PillButton _stop = new("Stop", ButtonLook.Danger, GlyphStop) { Visible = false };
    private readonly PillButton _clear = new("", ButtonLook.Ghost, GlyphClear) { Enabled = false };
    private readonly ToolTip _tips = new();

    private readonly Card _preview = new("Preview", "Pick a photo in the list");
    private readonly CompareView _compare = new() { Dock = DockStyle.Fill };
    private readonly PillButton _openFile = new("Open", ButtonLook.Ghost, GlyphPhoto) { Visible = false };
    private readonly PillButton _openFolder = new("Show in folder", ButtonLook.Ghost, GlyphFolder) { Visible = false };

    private readonly Segmented _backdrop = new(("Transparent", null), ("White", null), ("Colour...", null)) { SelectedIndex = 0 };
    private readonly Segmented _framing = new(("As shot", null), ("Square", null), ("Square, roomy", null)) { SelectedIndex = 0 };
    private readonly Segmented _target = new(("Next to each photo", null), ("One folder...", null)) { SelectedIndex = 0 };
    private readonly Label _outputHint = Kit.Hint();
    private readonly PillButton _resave = new("", ButtonLook.Secondary, GlyphRefresh) { Visible = false, Margin = S(0, 10, 0, 0) };

    private readonly Card _banner = new() { Dock = DockStyle.Top, Visible = false };
    private readonly Label _bannerTitle = Kit.Text("", BodyStrong, Ink);
    private readonly Label _bannerText = Kit.Hint();
    private readonly ProgressLine _bannerProgress = new() { Visible = false };
    private readonly PillButton _download = new("Download the model", ButtonLook.Primary, GlyphDownload);

    private Color _colour = Color.FromArgb(244, 241, 234);
    private string? _folder;
    private int _lastBackdrop;
    private int _lastTarget;
    private bool _running;
    private bool _stopping;
    private int _shown = -1;
    private CancellationTokenSource? _downloadCancel;

    public override string Glyph => GlyphPhoto;
    public override string Title => "Background remover";
    public override string Note => "Cut products out of photos";
    public override string Subtitle => "The same remover as the POS, for any photo: menus, shop pages, marketplaces. It runs on this PC; no photo leaves it.";
    public override IButtonControl DefaultButton => _run;

    public CutoutPage()
    {
        BuildLayout();
        Wire();
        RefreshModel();
        RefreshPhotos();
        RefreshOutputHint();
        _compare.SetBackdrop(null);
        Disposed += (_, _) =>
        {
            _model.Dispose();
            try { if (Directory.Exists(_temp)) Directory.Delete(_temp, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        };
    }

    private void BuildLayout()
    {
        // Left: the model (only while it is missing), the photos, the main button.
        var bannerStack = Kit.Stack(_bannerTitle, _bannerText, _bannerProgress, Kit.Line(_download));
        _bannerText.Margin = S(0, 4, 0, 4);
        _banner.Controls.Add(bannerStack);
        _banner.AutoSize = true;
        _banner.Margin = S(0, 0, 0, 12);

        // Docking runs from the last added: the drop zone on top, a gap, then the list in what is left.
        _gap.Height = S(10);
        _listHost.Controls.Add(_list);
        _listHost.Controls.Add(_gap);
        _listHost.Controls.Add(_drop);
        _photos.Controls.Add(_listHost);
        _photos.Dock = DockStyle.Fill;
        _photos.Margin = S(0, 0, 0, 12);

        _tips.SetToolTip(_clear, "Clear the list (saved files stay)");
        var actions = new TableLayoutPanel { ColumnCount = 3, AutoSize = true, Dock = DockStyle.Fill, BackColor = Color.Transparent, Margin = Padding.Empty };
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _run.AutoSize = false;
        _run.Dock = DockStyle.Fill;
        _run.Height = S(44);
        _stop.Margin = S(8, 0, 0, 0);
        _clear.Margin = S(8, 3, 0, 0);
        actions.Controls.Add(_run, 0, 0);
        actions.Controls.Add(_stop, 1, 0);
        actions.Controls.Add(_clear, 2, 0);

        var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, BackColor = Color.Transparent, Margin = S(0, 0, 8, 0) };
        left.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        _banner.Dock = DockStyle.Fill;
        left.Controls.Add(_banner, 0, 0);
        left.Controls.Add(_photos, 0, 1);
        left.Controls.Add(actions, 0, 2);

        // Right: the preview over the output choices.
        var previewTools = Kit.Line(_openFile, _openFolder);
        previewTools.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _preview.Controls.Add(_compare);
        _preview.Controls.Add(previewTools);
        previewTools.BringToFront();
        _preview.Resize += (_, _) => previewTools.Location = new Point(_preview.Width - previewTools.Width - S(14), S(14));
        _preview.HeaderReserve = S(240);
        _preview.Dock = DockStyle.Fill;
        _preview.Margin = S(0, 0, 0, 12);

        var output = new Card { Dock = DockStyle.Fill, AutoSize = true, Margin = Padding.Empty };
        // One row per choice: its name on the left, the options across the rest.
        var choices = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, BackColor = Color.Transparent, Margin = Padding.Empty };
        choices.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(112)));
        choices.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var (caption, options) in new (string, Segmented)[] { ("Background", _backdrop), ("Framing", _framing), ("Save to", _target) })
        {
            var row = choices.RowCount++;
            choices.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var label = Kit.Caption(caption);
            label.Anchor = AnchorStyles.Left;
            label.Margin = Padding.Empty;
            options.Dock = DockStyle.Fill;
            choices.Controls.Add(label, 0, row);
            choices.Controls.Add(options, 1, row);
        }
        output.Controls.Add(Kit.Stack(choices, _outputHint, Kit.Line(_resave)));
        _outputHint.Margin = S(2, 10, 0, 0);

        var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, BackColor = Color.Transparent, Margin = S(8, 0, 0, 0) };
        right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        right.Controls.Add(_preview, 0, 0);
        right.Controls.Add(output, 0, 1);

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Theme.Page };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(350)));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        grid.Controls.Add(left, 0, 0);
        grid.Controls.Add(right, 1, 0);
        Controls.Add(grid);
    }

    private void Wire()
    {
        _drop.Dropped += (_, paths) => AddPhotos(paths);
        _list.AllowDrop = true;
        _list.DragEnter += (_, e) => e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Copy : DragDropEffects.None;
        _list.DragDrop += (_, e) => { if (e.Data?.GetData(DataFormats.FileDrop) is string[] paths) AddPhotos(paths); };
        _list.SelectedIndexChanged += async (_, _) => await ShowSelectedAsync();
        _list.KeyDown += (_, e) => { if (e.KeyCode == Keys.Delete) RemoveSelected(); };

        _run.Click += async (_, _) => await RunAsync();
        _stop.Click += (_, _) => { _stopping = true; _stop.Enabled = false; };
        _clear.Click += (_, _) => ClearList();
        _download.Click += async (_, _) => await DownloadAsync();
        _openFile.Click += (_, _) => { if (Selected?.Output is { } file && File.Exists(file)) Process.Start(new ProcessStartInfo(file) { UseShellExecute = true }); };
        _openFolder.Click += (_, _) => { if (Selected?.Output is { } file && File.Exists(file)) Process.Start("explorer.exe", $"/select,\"{file}\""); };

        _backdrop.SelectedIndexChanged += (_, _) => BackdropChanged();
        _framing.SelectedIndexChanged += (_, _) => OptionsChanged();
        _target.SelectedIndexChanged += (_, _) => TargetChanged();
        _resave.Click += async (_, _) => await ResaveAsync();
    }

    internal PhotoList List => _list;
    private CutItem? Selected => _list.SelectedItem as CutItem;
    private IEnumerable<CutItem> Items => _list.Items.Cast<CutItem>();

    // ---- the model --------------------------------------------------------------------------

    private void RefreshModel()
    {
        if (_model.IsOnDisk)
        {
            _banner.Visible = false;
            return;
        }
        _banner.Visible = true;
        _bannerTitle.Text = "One download first";
        _bannerText.Say(Muted, $"The remover's model ({CutoutMegabytes} MB) is downloaded once. After that everything runs on this PC, even offline.");
        _download.Visible = true;
        _download.Enabled = true;
    }

    private static int CutoutMegabytes => (int)Math.Round(CutoutEngine.DefaultModelBytes / 1_048_576.0);

    private async Task DownloadAsync()
    {
        _download.Enabled = false;
        _bannerProgress.Visible = true;
        _bannerProgress.Value = 0;
        _bannerTitle.Text = "Downloading the model";
        _downloadCancel = new CancellationTokenSource();
        var progress = new Progress<(long Done, long Total)>(p =>
        {
            _bannerProgress.Value = p.Total > 0 ? (float)p.Done / p.Total : 0;
            _bannerText.Say(Muted, $"{p.Done / 1_048_576} of {p.Total / 1_048_576} MB. You can add photos meanwhile.");
        });
        try
        {
            await ModelStore.DownloadAsync(progress, _downloadCancel.Token);
            RefreshModel();
            RefreshPhotos();
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or TaskCanceledException or UnauthorizedAccessException)
        {
            _bannerTitle.Text = "The download did not finish";
            _bannerText.Say(Bad, ex is TaskCanceledException ? "It took too long. Check the internet and try again." : ex.Message);
            _bannerProgress.Visible = false;
            _download.Text = "Try again";
            _download.Enabled = true;
        }
        finally
        {
            _downloadCancel.Dispose();
            _downloadCancel = null;
        }
    }

    // ---- photos -----------------------------------------------------------------------------

    internal void AddPhotos(IEnumerable<string> paths)
    {
        var known = new HashSet<string>(Items.Select(i => i.Source), StringComparer.OrdinalIgnoreCase);
        var added = new List<CutItem>();
        foreach (var path in Expand(paths))
        {
            if (!known.Add(path)) continue;
            var item = new CutItem(path);
            _list.Items.Add(item);
            added.Add(item);
        }
        if (added.Count == 0) return;
        RefreshPhotos();
        if (_list.SelectedIndex < 0) _list.SelectedIndex = _list.Items.IndexOf(added[0]);
        _ = LoadThumbsAsync(added);
    }

    /// <summary>Files as they are; folders for the photos in them and below, but not the cut-outs already made there.</summary>
    private static IEnumerable<string> Expand(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            if (File.Exists(path))
            {
                if (Photos.IsPhoto(path)) yield return Path.GetFullPath(path);
            }
            else if (Directory.Exists(path))
            {
                IEnumerable<string> files;
                try
                {
                    files = Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
                        .Where(f => Photos.IsPhoto(f) && !f.Split(Path.DirectorySeparatorChar).Contains("cutouts", StringComparer.OrdinalIgnoreCase))
                        .Order(StringComparer.OrdinalIgnoreCase)
                        .ToList();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
                foreach (var file in files) yield return Path.GetFullPath(file);
            }
        }
    }

    private async Task LoadThumbsAsync(List<CutItem> items)
    {
        foreach (var item in items)
        {
            try
            {
                var (thumb, size) = await Task.Run(() =>
                {
                    using var upright = Photos.LoadUpright(item.Source);
                    return (Photos.ToScreen(upright, S(96)), new Size(upright.Width, upright.Height));
                });
                if (IsDisposed) { thumb.Dispose(); return; }
                item.Thumb = thumb;
                item.Pixels = size;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                item.State = CutState.Failed;
                item.Message = ex.Message;
            }
            _list.Refresh(item);
        }
    }

    private void RemoveSelected()
    {
        if (_running || Selected is not { } item) return;
        var index = _list.SelectedIndex;
        _list.Items.Remove(item);
        item.Thumb?.Dispose();
        if (_list.Items.Count > 0) _list.SelectedIndex = Math.Min(index, _list.Items.Count - 1);
        RefreshPhotos();
    }

    private void ClearList()
    {
        if (_running) return;
        foreach (var item in Items) item.Thumb?.Dispose();
        _list.Items.Clear();
        _shown = -1;
        _compare.Show(null, null);
        RefreshPhotos();
    }

    private void RefreshPhotos()
    {
        var total = _list.Items.Count;
        var waiting = Items.Count(i => i.State == CutState.Waiting);
        var done = Items.Count(i => i.State is CutState.Done or CutState.Warning);
        var failed = Items.Count(i => i.State == CutState.Failed);

        var any = total > 0;
        _list.Visible = any;
        _drop.Compact = any;
        _drop.Dock = any ? DockStyle.Top : DockStyle.Fill;
        _drop.Height = S(68);
        _gap.Visible = any;
        _drop.Invalidate();

        _photos.Subtitle = !any ? "Nothing added yet"
            : $"{total} photo{(total == 1 ? "" : "s")}  ·  {done} done" + (failed > 0 ? $"  ·  {failed} failed" : "") + (waiting > 0 ? $"  ·  {waiting} to do" : "");
        _run.Text = _running ? "Working..." : waiting == 0 ? "Remove backgrounds" : $"Remove {waiting} background{(waiting == 1 ? "" : "s")}";
        _run.Enabled = !_running && waiting > 0 && _model.IsOnDisk;
        _stop.Visible = _running;
        _clear.Enabled = any && !_running;
        RefreshResave();
        _listHost.PerformLayout();
    }

    // ---- preview ----------------------------------------------------------------------------

    private async Task ShowSelectedAsync()
    {
        var item = Selected;
        _shown = _list.SelectedIndex;
        if (item is null)
        {
            _preview.Title = "Preview";
            _preview.Subtitle = "Pick a photo in the list";
            _openFile.Visible = _openFolder.Visible = false;
            _compare.Show(null, null);
            return;
        }

        _preview.Title = item.Name;
        _preview.Subtitle = item.State switch
        {
            CutState.Done or CutState.Warning => (item.Message is null ? "Drag the handle to compare" : item.Message) + "  ·  saved in " + Path.GetFileName(Path.GetDirectoryName(item.Output)),
            CutState.Failed => item.Message ?? "Failed",
            CutState.Working => "Removing the background...",
            _ => item.Pixels.IsEmpty ? "Not cut yet" : $"{item.Pixels.Width} x {item.Pixels.Height}  ·  not cut yet",
        };
        _openFile.Visible = _openFolder.Visible = item.Output is not null && File.Exists(item.Output);
        _compare.Busy = item.State == CutState.Working;

        try
        {
            var side = Math.Max(_compare.Width, _compare.Height) * 2;
            var (before, after) = await Task.Run(() =>
            {
                using var upright = Photos.LoadUpright(item.Source);
                var b = Photos.ToScreen(upright, side);
                Bitmap? a = null;
                if (item.Cutout is not null && File.Exists(item.Cutout))
                {
                    using var cut = SkiaSharp.SKBitmap.Decode(item.Cutout);
                    if (cut is not null) a = Photos.ToScreen(cut, side);
                }
                return (b, a);
            });
            if (Selected != item || IsDisposed) { before.Dispose(); after?.Dispose(); return; }
            _compare.Show(before, after);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _compare.Show(null, null);
            _preview.Subtitle = ex.Message;
        }
    }

    // ---- cutting ----------------------------------------------------------------------------

    private OutputOptions Options() => new(
        _backdrop.SelectedIndex switch { 1 => Backdrop.White, 2 => Backdrop.Colour, _ => Backdrop.Transparent },
        _colour,
        _framing.SelectedIndex switch { 1 => Framing.Square, 2 => Framing.Roomy, _ => Framing.AsShot },
        _target.SelectedIndex == 1 ? _folder : null);

    internal async Task RunAsync()
    {
        if (_running) return;
        InferenceSession session;
        _running = true;
        _stopping = false;
        _stop.Enabled = true;
        SetOptionsEnabled(false);
        RefreshPhotos();
        try
        {
            try
            {
                _photos.Subtitle = "Getting the remover ready...";
                session = await _model.SessionAsync();
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or OnnxRuntimeException)
            {
                MessageBox.Show(this, "The background remover could not start:\n\n" + ex.Message, MainForm.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            while (!_stopping && Items.FirstOrDefault(i => i.State == CutState.Waiting) is { } item)
            {
                item.State = CutState.Working;
                _list.Refresh(item);
                if (Selected == item) await ShowSelectedAsync();
                var options = Options();
                try
                {
                    var (cutout, output, warning) = await Task.Run(() => Photos.Cut(item, session, options, _temp));
                    item.Cutout = cutout;
                    item.Output = output;
                    item.SavedWith = options;
                    item.Message = warning is null ? null : Explain(warning);
                    item.State = warning is null ? CutState.Done : CutState.Warning;
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or OnnxRuntimeException or OutOfMemoryException)
                {
                    item.State = CutState.Failed;
                    item.Message = ex.Message;
                }
                _list.Refresh(item);
                RefreshPhotos();
                if (Selected == item) await ShowSelectedAsync();
            }
        }
        finally
        {
            _running = false;
            _compare.Busy = false;
            SetOptionsEnabled(true);
            RefreshPhotos();
        }
    }

    /// <summary>The POS's warning codes, in words.</summary>
    private static string Explain(string warning) => warning switch
    {
        CutoutWarnings.LittleKept => "Very little was kept: check the cut-out",
        CutoutWarnings.NothingRemoved => "Almost nothing was removed: check the cut-out",
        CutoutWarnings.MiddleRemoved => "The middle was removed: check the cut-out",
        _ => "Check the cut-out",
    };

    // ---- output choices -----------------------------------------------------------------------

    private void BackdropChanged()
    {
        if (_backdrop.SelectedIndex == 2)
        {
            using var dialog = new ColorDialog { Color = _colour, FullOpen = true, AnyColor = true };
            if (dialog.ShowDialog(this) != DialogResult.OK)
            {
                _backdrop.SelectedIndex = _lastBackdrop;
                return;
            }
            _colour = dialog.Color;
            _backdrop.SetTitle(2, $"Colour #{_colour.R:X2}{_colour.G:X2}{_colour.B:X2}");
        }
        _lastBackdrop = _backdrop.SelectedIndex;
        _compare.SetBackdrop(_backdrop.SelectedIndex switch { 1 => Color.White, 2 => _colour, _ => null });
        OptionsChanged();
    }

    private void TargetChanged()
    {
        if (_target.SelectedIndex == 1)
        {
            using var dialog = new FolderBrowserDialog { Description = "Where should the cut-outs go?", UseDescriptionForTitle = true, SelectedPath = _folder ?? "" };
            if (dialog.ShowDialog(this) != DialogResult.OK)
            {
                _target.SelectedIndex = _lastTarget;
                return;
            }
            _folder = dialog.SelectedPath;
            _target.SetTitle(1, "Folder: " + (Path.GetFileName(_folder.TrimEnd(Path.DirectorySeparatorChar)) is { Length: > 0 } name ? name : _folder));
        }
        _lastTarget = _target.SelectedIndex;
        OptionsChanged();
    }

    private void OptionsChanged()
    {
        RefreshOutputHint();
        RefreshResave();
    }

    private void RefreshOutputHint()
    {
        var o = Options();
        var kind = o.Fill is null ? "Transparent PNG" : o.Backdrop == Backdrop.White ? "JPG on white" : "JPG on your colour";
        var frame = o.Framing switch { Framing.Square => ", centred on a square", Framing.Roomy => ", centred on a square with room around it", _ => "" };
        var where = o.Folder is null ? "in a \"cutouts\" folder next to each photo" : "in " + o.Folder;
        _outputHint.Say(Muted, $"{kind}{frame}, up to {Photos.WorkSide} px, saved {where}.");
    }

    private void RefreshResave()
    {
        var current = Options();
        var stale = Items.Count(i => i.Cutout is not null && i.SavedWith != current);
        _resave.Visible = stale > 0 && !_running;
        _resave.Text = stale == 1 ? "Save the cut photo again with these choices" : $"Save the {stale} cut photos again with these choices";
    }

    private async Task ResaveAsync()
    {
        var options = Options();
        _resave.Enabled = false;
        foreach (var item in Items.Where(i => i.Cutout is not null && i.SavedWith != options).ToList())
        {
            try
            {
                item.Output = await Task.Run(() => Photos.Save(item, item.Cutout!, options));
                item.SavedWith = options;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                item.State = CutState.Failed;
                item.Message = ex.Message;
            }
            _list.Refresh(item);
        }
        _resave.Enabled = true;
        RefreshResave();
        _outputHint.Say(Good, "Saved again with these choices.");
        await ShowSelectedAsync();
    }

    private void SetOptionsEnabled(bool enabled) => _backdrop.Enabled = _framing.Enabled = _target.Enabled = enabled;

    public override bool CanClose(IWin32Window owner)
    {
        if (!_running && _downloadCancel is null) return true;
        var answer = MessageBox.Show(owner, "The background remover is still working. Stop it and close?", MainForm.AppName,
            MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes) return false;
        _stopping = true;
        _downloadCancel?.Cancel();
        return true;
    }
}
