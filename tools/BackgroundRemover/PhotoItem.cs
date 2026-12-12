using System.ComponentModel;
using System.IO;
using System.Windows.Media;

namespace BackgroundRemover;

public enum PhotoState
{
    Waiting,
    Working,
    Done,
    Check,
    Failed,
}

/// <summary>One dropped photo and its result, as a card in the window.</summary>
public sealed class PhotoItem(string sourcePath, string root) : INotifyPropertyChanged
{
    private static readonly Brush MutedBrush = Frozen(0x5B, 0x64, 0x78);
    private static readonly Brush GoodBrush = Frozen(0x17, 0x80, 0x4A);
    private static readonly Brush WarnBrush = Frozen(0xA1, 0x5C, 0x00);
    private static readonly Brush BadBrush = Frozen(0xC0, 0x26, 0x2D);

    private PhotoState _state;
    private string? _message;
    private string? _targetPath;
    private ImageSource? _before;
    private ImageSource? _after;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>The photo as dropped.</summary>
    public string SourcePath { get; } = sourcePath;

    /// <summary>The dropped folder it was found in (results keep the sub-folders under it), or its own folder.</summary>
    public string Root { get; } = root;

    public string Name => Path.GetFileName(SourcePath);

    public PhotoState State
    {
        get => _state;
        set => Set(ref _state, value, nameof(State), nameof(StatusText), nameof(StatusBrush), nameof(IsBusy), nameof(HasResult), nameof(CanRetry));
    }

    /// <summary>Why it failed, or what to check.</summary>
    public string? Message
    {
        get => _message;
        set => Set(ref _message, value, nameof(Message), nameof(StatusText));
    }

    /// <summary>Where the finished picture was saved.</summary>
    public string? TargetPath
    {
        get => _targetPath;
        set => Set(ref _targetPath, value, nameof(TargetPath), nameof(HasResult));
    }

    public ImageSource? Before
    {
        get => _before;
        set => Set(ref _before, value, nameof(Before));
    }

    public ImageSource? After
    {
        get => _after;
        set => Set(ref _after, value, nameof(After));
    }

    public string StatusText => State switch
    {
        PhotoState.Waiting => "Waiting",
        PhotoState.Working => "Removing the background…",
        PhotoState.Done => "Done",
        PhotoState.Check => "Check it: " + Message,
        _ => "Failed: " + Message,
    };

    public Brush StatusBrush => State switch
    {
        PhotoState.Done => GoodBrush,
        PhotoState.Check => WarnBrush,
        PhotoState.Failed => BadBrush,
        _ => MutedBrush,
    };

    public bool IsBusy => State == PhotoState.Working;

    public bool HasResult => TargetPath is not null && State is PhotoState.Done or PhotoState.Check;

    public bool CanRetry => State is PhotoState.Failed or PhotoState.Check;

    /// <summary>Sets a property and tells the window, with the other properties that follow from it.</summary>
    private void Set<T>(ref T field, T value, string name, params string[] alsoChanged)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Raise(name);
        foreach (var other in alsoChanged) Raise(other);
    }

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private static Brush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
