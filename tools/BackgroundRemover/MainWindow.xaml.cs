using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Imaging.BackgroundRemoval;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace BackgroundRemover;

/// <summary>
/// Drop photos in, get them back without their background. Photos are done one at a time, in the order dropped, by the same shared service
/// as the POS (<see cref="IBackgroundRemovalService"/>); the window stays usable meanwhile, and more photos can be dropped at any time.
/// </summary>
public partial class MainWindow : Window
{
    private static readonly string[] PhotoExtensions = [".jpg", ".jpeg", ".png", ".webp"];
    private const int ThumbSize = 280;

    private readonly ObservableCollection<PhotoItem> _items = [];
    private readonly ServiceProvider _services;
    private readonly IBackgroundRemovalService _remover;
    private readonly DispatcherTimer _modelWatch = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly Settings _settings = Settings.Load();
    private bool _running;
    private bool _loading = true;
    private bool _draggingOut;
    private Point _pressedAt;

    public MainWindow()
    {
        InitializeComponent();
        Photos.ItemsSource = _items;
        _items.CollectionChanged += (_, _) => Refresh();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddLogging(b => b.SetMinimumLevel(LogLevel.Warning));
        services.AddBackgroundRemoval(o => o.ModelFolder = Settings.ModelFolder);
        _services = services.BuildServiceProvider();
        _remover = _services.GetRequiredService<IBackgroundRemovalService>();

        BackgroundBox.SelectedIndex = (int)_settings.Background;
        ShapeBox.SelectedIndex = (int)_settings.Shape;
        SizeBox.SelectedItem = SizeBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == _settings.MaxSide.ToString())
                               ?? SizeBox.Items[2];
        if (_settings.OutFolder is null) NextToPhotoRadio.IsChecked = true;
        else OneFolderRadio.IsChecked = true;
        _loading = false;

        _modelWatch.Tick += (_, _) => ShowModel();
        ShowModel();
        Refresh();
    }

    // ---- adding photos -----------------------------------------------------------------------------------

    private void OnDragEnter(object sender, DragEventArgs e)
    {
        OnDragOver(sender, e);
        if (e.Effects != DragDropEffects.None) DropOverlay.Visibility = Visibility.Visible;
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = !_draggingOut && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDragLeave(object sender, DragEventArgs e)
    {
        // Moving between the window's own parts also "leaves" one of them: only hide once the pointer is outside the window.
        var p = e.GetPosition(this);
        if (p.X <= 0 || p.Y <= 0 || p.X >= ActualWidth || p.Y >= ActualHeight) DropOverlay.Visibility = Visibility.Collapsed;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        DropOverlay.Visibility = Visibility.Collapsed;
        e.Handled = true;
        if (_draggingOut || e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
        Add(paths);
    }

    private void OnChoosePhotos(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Choose photos",
            Multiselect = true,
            Filter = "Photos (*.jpg;*.jpeg;*.png;*.webp)|*.jpg;*.jpeg;*.png;*.webp",
        };
        if (dialog.ShowDialog(this) == true) Add(dialog.FileNames);
    }

    /// <summary>Queues the photos (folders are searched); a photo already on the list is done again rather than listed twice.</summary>
    private void Add(IEnumerable<string> paths)
    {
        var found = new List<(string Photo, string Root)>();
        var skipped = 0;
        foreach (var path in paths)
        {
            if (Directory.Exists(path))
            {
                found.AddRange(Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
                    .Where(f => IsPhoto(f) && !IsEarlierResult(path, f))
                    .Order(StringComparer.OrdinalIgnoreCase)
                    .Select(f => (f, path)));
            }
            else if (File.Exists(path) && IsPhoto(path)) found.Add((path, Path.GetDirectoryName(path)!));
            else skipped++;
        }

        foreach (var (photo, root) in found)
        {
            var existing = _items.FirstOrDefault(i => string.Equals(i.SourcePath, photo, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                if (existing.State != PhotoState.Working) existing.State = PhotoState.Waiting;
                continue;
            }
            var item = new PhotoItem(photo, root);
            item.PropertyChanged += (_, a) => { if (a.PropertyName == nameof(PhotoItem.State)) Refresh(); };
            _items.Add(item);
            _ = LoadBeforeAsync(item);
        }

        if (found.Count == 0)
            MessageBox.Show(this, skipped > 0 ? "Those are not JPEG, PNG or WebP photos." : "No photos were found there.", Title,
                MessageBoxButton.OK, MessageBoxImage.Information);
        _ = RunAsync();
    }

    private static bool IsPhoto(string file) => PhotoExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase);

    /// <summary>A result from an earlier run (inside a "no-background" folder) is never taken as a new photo.</summary>
    private static bool IsEarlierResult(string root, string file) =>
        Path.GetRelativePath(root, file).Split(Path.DirectorySeparatorChar)
            .Contains(Settings.NextToPhotoFolder, StringComparer.OrdinalIgnoreCase);

    private static async Task LoadBeforeAsync(PhotoItem item)
    {
        try
        {
            var data = await File.ReadAllBytesAsync(item.SourcePath);
            item.Before = await Task.Run(() => Thumbnails.Make(data, ThumbSize));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The card shows no preview; the removal itself reports the problem.
        }
    }

    // ---- the work ----------------------------------------------------------------------------------------

    /// <summary>Works through the waiting photos, one at a time. Waits for the model first (and starts its download).</summary>
    private async Task RunAsync()
    {
        if (_running) return;
        _running = true;
        try
        {
            while (_items.FirstOrDefault(i => i.State == PhotoState.Waiting) is { } next)
            {
                if (_remover.Status().State != "ready")
                {
                    _remover.Prepare(); // resumed by the model watch once it is ready
                    ShowModel();
                    break;
                }
                await ProcessAsync(next);
            }
        }
        finally
        {
            _running = false;
            Refresh();
        }
    }

    private async Task ProcessAsync(PhotoItem item)
    {
        var frame = _settings.Frame;
        var target = TargetFor(item, frame);
        item.State = PhotoState.Working;
        item.Message = null;
        try
        {
            var photo = await File.ReadAllBytesAsync(item.SourcePath);
            var cut = await _remover.RemoveAsync(photo);
            var output = await Task.Run(() => CutoutFrame.Finish(cut.Png, frame))
                         ?? throw new BackgroundRemovalException("empty", "nothing was left after removing the background.");
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await File.WriteAllBytesAsync(target, output);

            item.After = await Task.Run(() => Thumbnails.Make(output, ThumbSize));
            item.TargetPath = target;
            item.Message = cut.Warning is null ? null : Explain(cut.Warning);
            item.State = cut.Warning is null ? PhotoState.Done : PhotoState.Check;
        }
        catch (Exception e) when (e is BackgroundRemovalException or IOException or UnauthorizedAccessException)
        {
            item.Message = e is BackgroundRemovalException { Code: "file_unreadable" } ? "the photo could not be read." : Lower(e.Message);
            item.State = PhotoState.Failed;
        }
    }

    private string TargetFor(PhotoItem item, CutoutFrameOptions frame)
    {
        var name = Path.GetFileNameWithoutExtension(item.SourcePath) + frame.Extension;
        var photoFolder = Path.GetDirectoryName(item.SourcePath)!;
        return _settings.OutFolder is { } one
            ? Path.GetFullPath(Path.Combine(one, Path.GetRelativePath(item.Root, photoFolder), name))
            : Path.Combine(photoFolder, Settings.NextToPhotoFolder, name);
    }

    private static string Explain(string warning) => warning switch
    {
        CutoutWarnings.LittleKept => "almost everything was removed. Is the item still there?",
        CutoutWarnings.NothingRemoved => "hardly anything was removed. The photo may have no clear background.",
        CutoutWarnings.MiddleRemoved => "the middle was removed. Is the item still there?",
        _ => warning,
    };

    private static string Lower(string message) => message.Length > 0 ? char.ToLowerInvariant(message[0]) + message[1..] : message;

    // ---- the model ---------------------------------------------------------------------------------------

    private void ShowModel()
    {
        var status = _remover.Status();
        var waiting = _items.Any(i => i.State == PhotoState.Waiting);
        ModelProgress.Visibility = Visibility.Collapsed;
        ModelButton.Visibility = Visibility.Visible;
        switch (status.State)
        {
            case "ready":
                ModelBanner.Visibility = Visibility.Collapsed;
                _modelWatch.Stop();
                if (waiting) _ = RunAsync();
                return;
            case "downloading":
                var share = status.TotalBytes > 0 ? (double)status.DownloadedBytes / status.TotalBytes : 0;
                ModelText.Text = $"Downloading the background remover, once: {status.DownloadedBytes / 1_048_576} of {status.TotalBytes / 1_048_576} MB. "
                                 + "Photos you drop wait and start by themselves.";
                ModelProgress.Value = share;
                ModelProgress.Visibility = Visibility.Visible;
                ModelButton.Visibility = Visibility.Collapsed;
                _modelWatch.Start();
                break;
            case "failed":
                ModelText.Text = $"The download did not finish: {status.Error} Without internet, copy {BackgroundRemovalService.ModelFileName} into the models folder.";
                ModelButton.Content = "Try again";
                _modelWatch.Stop();
                break;
            default:
                ModelText.Text = $"The background remover needs a one-time download (about {status.TotalBytes / 1_048_576} MB). After that it works without internet.";
                ModelButton.Content = "Download";
                _modelWatch.Stop();
                break;
        }
        ModelBanner.Visibility = Visibility.Visible;
    }

    private void OnDownloadModel(object sender, RoutedEventArgs e)
    {
        _remover.Prepare();
        ShowModel();
    }

    private void OnOpenModelFolder(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(Settings.ModelFolder);
        Shell(Settings.ModelFolder);
    }

    // ---- options -----------------------------------------------------------------------------------------

    private void OnOptionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        _settings.Background = (CutoutBackground)Math.Max(0, BackgroundBox.SelectedIndex);
        _settings.Shape = (CutoutShape)Math.Max(0, ShapeBox.SelectedIndex);
        if (SizeBox.SelectedItem is ComboBoxItem { Tag: string size }) _settings.MaxSide = int.Parse(size);
        _settings.Save();
        Refresh();
    }

    private void OnOutChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (OneFolderRadio.IsChecked == true && _settings.OutFolder is null && !ChooseOutFolder())
        {
            NextToPhotoRadio.IsChecked = true; // nothing chosen: stay next to the photos
            return;
        }
        if (NextToPhotoRadio.IsChecked == true) _settings.OutFolder = null;
        _settings.Save();
        Refresh();
    }

    private void OnChooseOutFolder(object sender, RoutedEventArgs e)
    {
        if (ChooseOutFolder()) OneFolderRadio.IsChecked = true;
    }

    private bool ChooseOutFolder()
    {
        var dialog = new OpenFolderDialog { Title = "Where should the pictures go?" };
        if (_settings.OutFolder is { } current && Directory.Exists(current)) dialog.InitialDirectory = current;
        if (dialog.ShowDialog(this) != true) return false;
        _settings.OutFolder = dialog.FolderName;
        _settings.Save();
        Refresh();
        return true;
    }

    // ---- a photo's card ----------------------------------------------------------------------------------

    private static PhotoItem? ItemOf(object sender) => (sender as FrameworkElement)?.Tag as PhotoItem;

    private void OnOpen(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender)?.TargetPath is { } path && File.Exists(path)) Shell(path);
    }

    private void OnShowInFolder(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender)?.TargetPath is { } path && File.Exists(path))
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
    }

    private void OnRetry(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is not { } item) return;
        item.State = PhotoState.Waiting;
        _ = RunAsync();
    }

    private void OnRemoveItem(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { State: not PhotoState.Working } item) _items.Remove(item);
    }

    private void OnResultMouseDown(object sender, MouseButtonEventArgs e)
    {
        _pressedAt = e.GetPosition(this);
        if (e.ClickCount == 2) OnOpen(sender, e);
    }

    /// <summary>A finished picture can be dragged straight out: onto the desktop, into a folder, or onto a page that takes files.</summary>
    private void OnResultMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || ItemOf(sender) is not { HasResult: true, TargetPath: { } path } || !File.Exists(path)) return;
        var moved = e.GetPosition(this) - _pressedAt;
        if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        _draggingOut = true;
        try
        {
            DragDrop.DoDragDrop((DependencyObject)sender, new DataObject(DataFormats.FileDrop, new[] { path }), DragDropEffects.Copy);
        }
        finally
        {
            _draggingOut = false;
        }
    }

    // ---- the list as a whole -----------------------------------------------------------------------------

    private void OnRedoAll(object sender, RoutedEventArgs e)
    {
        foreach (var item in _items.Where(i => i.State != PhotoState.Working)) item.State = PhotoState.Waiting;
        _ = RunAsync();
    }

    private void OnClear(object sender, RoutedEventArgs e)
    {
        foreach (var item in _items.Where(i => i.State != PhotoState.Working).ToList()) _items.Remove(item);
    }

    private void OnOpenOutFolder(object sender, RoutedEventArgs e)
    {
        var lastResult = _items.Select(i => i.TargetPath).LastOrDefault(p => p is not null);
        var folder = _settings.OutFolder ?? (lastResult is null ? null : Path.GetDirectoryName(lastResult));
        if (folder is null) return;
        Directory.CreateDirectory(folder);
        Shell(folder);
    }

    private void Refresh()
    {
        var any = _items.Count > 0;
        EmptyState.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        ListScroller.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        RedoButton.IsEnabled = ClearButton.IsEnabled = any;
        OutFolderText.Text = _settings.OutFolder ?? "";
        OpenOutButton.IsEnabled = _settings.OutFolder is not null || _items.Any(i => i.TargetPath is not null);

        int done = _items.Count(i => i.State == PhotoState.Done), check = _items.Count(i => i.State == PhotoState.Check),
            failed = _items.Count(i => i.State == PhotoState.Failed),
            left = _items.Count(i => i.State is PhotoState.Waiting or PhotoState.Working);
        SummaryText.Text = !any ? "" : string.Join("  ·  ", new[]
        {
            left > 0 ? $"{left} to go" : null,
            $"{done} done",
            check > 0 ? $"{check} to check" : null,
            failed > 0 ? $"{failed} failed" : null,
        }.Where(s => s is not null));
    }

    private static void Shell(string path) => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_items.Any(i => i.State is PhotoState.Waiting or PhotoState.Working)
            && MessageBox.Show(this, "Some photos are not done yet. Close anyway?", Title, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            e.Cancel = true;
            return;
        }
        _modelWatch.Stop();
        _services.Dispose();
    }
}
