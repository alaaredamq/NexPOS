using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.ML.OnnxRuntime;
using SkiaSharp;

namespace Imaging.BackgroundRemoval;

/// <summary>
/// Where the background-removal model stands on this machine: <c>missing</c> (not downloaded), <c>downloading</c>, <c>ready</c>,
/// <c>failed</c> (see <see cref="Error"/>) or <c>off</c> (turned off in settings).
/// </summary>
public sealed record BackgroundModelStatus(string State, long DownloadedBytes, long TotalBytes, string? Error, string ModelFolder);

/// <summary>A subject cut out of its photo: a PNG with transparency, and a warning when the result looks doubtful (see <see cref="CutoutWarnings"/>).</summary>
public sealed record CutoutResult(byte[] Png, int Width, int Height, string? Warning);

/// <summary>
/// Why a removal could not run. <see cref="Code"/> is meant for the API's error code: <c>off</c>, <c>model_missing</c>, <c>file_unreadable</c>
/// or <c>unavailable</c> (the image or model library cannot load on this machine).
/// </summary>
public sealed class BackgroundRemovalException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>
/// Removes the background from a photo (a product, a dish), leaving a PNG with transparency. One shared service for every app: the POS
/// server, the Cloud's online-menu editor, or anything else that registers it with
/// <see cref="BackgroundRemovalServiceCollectionExtensions.AddBackgroundRemoval"/>.
/// </summary>
public interface IBackgroundRemovalService
{
    BackgroundModelStatus Status();

    /// <summary>Starts the one-time model download in the background (nothing happens when it is ready or already downloading).</summary>
    void Prepare();

    /// <summary>The subject cut out of <paramref name="image"/> (JPEG, PNG or WebP). Throws <see cref="BackgroundRemovalException"/>.</summary>
    Task<CutoutResult> RemoveAsync(byte[] image, CancellationToken cancellationToken = default);
}

/// <summary>
/// Removes the background from photos on the machine the app runs on (the shop's own computer, or the Cloud server): no photo goes to a
/// third party and nothing is paid per picture.
/// <para>
/// The model is BiRefNet Lite (MIT licence, github.com/ZhengPeng7/BiRefNet) in a fixed 512 x 512 ONNX export. It is about 190 MB, so it is not
/// shipped with the app: the first use downloads it once into <see cref="BackgroundRemovalOptions.ModelFolder"/>, and the file must match a
/// pinned SHA-256 before it is ever loaded. A machine without internet can copy the same file into that folder by hand.
/// </para>
/// <para>
/// One photo is processed at a time (the model uses several cores already); a photo takes a few seconds on an ordinary till PC. The model
/// only gives a 512 px mask; <see cref="CutoutMath"/> lifts it to the photo's full resolution with clean, halo-free edges. On a server,
/// <see cref="BackgroundRemovalOptions.UnloadWhenIdleFor"/> gives the model's memory back between uses.
/// </para>
/// </summary>
public sealed class BackgroundRemovalService : IBackgroundRemovalService, IDisposable
{
    /// <summary>The model file's name in the models folder (copy it there by hand on a machine without internet).</summary>
    public const string ModelFileName = CutoutEngine.ModelFileName;

    /// <summary>Photos are worked on at most this size (the till keeps 640 px, the menu 1000 px; the extra is for clean edges after shrinking).</summary>
    public const int MaxSide = 1600;

    private readonly IHttpClientFactory _http;
    private readonly ILogger<BackgroundRemovalService> _log;
    private readonly bool _enabled;
    private readonly string _folder;
    private readonly string _url;
    private readonly string _sha256;
    private readonly TimeSpan? _idle;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _run = new(1, 1);
    private readonly Timer? _unload;

    private Task? _download;
    private long _downloaded;
    private long _total;
    private string? _error;
    private bool _verified;
    private InferenceSession? _session;

    public BackgroundRemovalService(IHttpClientFactory http, IOptions<BackgroundRemovalOptions> options, ILogger<BackgroundRemovalService> log)
    {
        var o = options.Value;
        _http = http;
        _log = log;
        _enabled = o.Enabled;
        _folder = Path.GetFullPath(string.IsNullOrWhiteSpace(o.ModelFolder) ? "models" : o.ModelFolder);
        // A shop may mirror the file (an office without internet on the tills); a different file needs its own hash.
        _url = o.ModelUrl is { Length: > 0 } url ? url : CutoutEngine.DefaultModelUrl;
        _sha256 = o.ModelSha256 is { Length: > 0 } sha ? sha.ToLowerInvariant() : CutoutEngine.DefaultModelSha256;
        _total = CutoutEngine.DefaultModelBytes;
        if (o.UnloadWhenIdleFor is { } idle && idle > TimeSpan.Zero)
        {
            _idle = idle;
            _unload = new Timer(_ => UnloadIfIdle(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
    }

    private string ModelPath => Path.Combine(_folder, CutoutEngine.ModelFileName);

    public BackgroundModelStatus Status()
    {
        lock (_gate)
        {
            if (!_enabled) return new BackgroundModelStatus("off", 0, _total, null, _folder);
            var state = _download is { IsCompleted: false } ? "downloading"
                : IsReady() ? "ready"
                : _error is not null ? "failed"
                : "missing";
            return new BackgroundModelStatus(state, Interlocked.Read(ref _downloaded), _total, _error, _folder);
        }
    }

    public void Prepare()
    {
        lock (_gate)
        {
            if (!_enabled || _download is { IsCompleted: false } || IsReady()) return;
            _error = null;
            _downloaded = 0;
            _download = Task.Run(DownloadAsync);
        }
    }

    public async Task<CutoutResult> RemoveAsync(byte[] image, CancellationToken cancellationToken = default)
    {
        if (!_enabled) throw new BackgroundRemovalException("off", "Background removal is turned off here.");
        if (!IsReady()) throw new BackgroundRemovalException("model_missing", "The background remover is not downloaded yet.");

        var (rgb, w, h) = Decode(image) ?? throw new BackgroundRemovalException("file_unreadable", "The picture could not be read.");

        await _run.WaitAsync(cancellationToken);
        try
        {
            var session = Session();
            var cut = await Task.Run(() => CutoutEngine.Cut(session, rgb, w, h), cancellationToken);
            return new CutoutResult(CutoutEngine.EncodePng(cut.Foreground, cut.Alpha, w, h), w, h, cut.Warning);
        }
        catch (Exception e) when (e is DllNotFoundException or TypeInitializationException or EntryPointNotFoundException or BadImageFormatException
                                       or OnnxRuntimeException or OutOfMemoryException)
        {
            _log.LogWarning(e, "Background removal could not run");
            throw new BackgroundRemovalException("unavailable", "Backgrounds cannot be removed on this machine right now.");
        }
        finally
        {
            _unload?.Change(_idle!.Value, Timeout.InfiniteTimeSpan);
            _run.Release();
        }
    }

    /// <summary>Lets the model go when no photo is being cut (a photo arriving meanwhile simply waits for the next idle check).</summary>
    private void UnloadIfIdle()
    {
        if (!_run.Wait(0))
        {
            _unload?.Change(_idle!.Value, Timeout.InfiniteTimeSpan);
            return;
        }
        try
        {
            InferenceSession? session;
            lock (_gate)
            {
                session = _session;
                _session = null;
            }
            if (session is null) return;
            session.Dispose();
            _log.LogInformation("Background removal model unloaded after {Idle} idle", _idle);
        }
        finally
        {
            _run.Release();
        }
    }

    private InferenceSession Session()
    {
        lock (_gate) return _session ??= CutoutEngine.CreateSession(ModelPath);
    }

    /// <summary>True when the model file is there and (once per run of the app) matched its hash.</summary>
    private bool IsReady()
    {
        lock (_gate)
        {
            if (_verified) return true;
            if (_download is { IsCompleted: false } || !File.Exists(ModelPath)) return false;
            // A file copied in by hand is checked the first time it is needed; a wrong file is set aside, never loaded.
            if (!HashMatches(ModelPath))
            {
                _error = "The model file in the models folder is not the expected one; it was set aside.";
                TryMove(ModelPath, ModelPath + ".rejected");
                return false;
            }
            _verified = true;
            return true;
        }
    }

    private bool HashMatches(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).Equals(_sha256, StringComparison.OrdinalIgnoreCase);
    }

    private async Task DownloadAsync()
    {
        var temp = ModelPath + ".download";
        try
        {
            Directory.CreateDirectory(_folder);
            using var client = _http.CreateClient(nameof(BackgroundRemovalService));
            client.Timeout = TimeSpan.FromMinutes(30);
            using var response = await client.GetAsync(_url, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is { } length) Interlocked.Exchange(ref _total, length);

            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var source = await response.Content.ReadAsStreamAsync())
            await using (var target = File.Create(temp))
            {
                var buffer = new byte[1 << 16];
                int read;
                while ((read = await source.ReadAsync(buffer)) > 0)
                {
                    await target.WriteAsync(buffer.AsMemory(0, read));
                    sha.AppendData(buffer, 0, read);
                    Interlocked.Add(ref _downloaded, read);
                }
            }

            if (!Convert.ToHexString(sha.GetHashAndReset()).Equals(_sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The downloaded model does not match its expected fingerprint.");

            File.Move(temp, ModelPath, overwrite: true);
            lock (_gate) _verified = true;
            _log.LogInformation("Background removal model downloaded to {Path}", ModelPath);
        }
        catch (Exception e)
        {
            _log.LogWarning(e, "Background removal model download failed");
            lock (_gate) _error = e.Message;
            try { File.Delete(temp); } catch (IOException) { }
        }
    }

    private static void TryMove(string from, string to)
    {
        try { File.Move(from, to, overwrite: true); } catch (IOException) { }
    }

    // ---- pictures in and out ----------------------------------------------------------------------------

    /// <summary>The photo upright, at most <see cref="MaxSide"/>, as RGB in 0..1; null when it cannot be read.</summary>
    private static (float[] Rgb, int W, int H)? Decode(byte[] data)
    {
        if (Pictures.Sniff(data) is null) return null;
        try
        {
            using var codec = SKCodec.Create(new MemoryStream(data));
            if (codec is null || (long)codec.Info.Width * codec.Info.Height > Pictures.MaxPixels) return null;
            using var decoded = SKBitmap.Decode(codec);
            if (decoded is null) return null;
            using var upright = Pictures.Upright(decoded, codec.EncodedOrigin);
            return CutoutEngine.ToRgb(upright, MaxSide);
        }
        catch (Exception e) when (e is DllNotFoundException or TypeInitializationException or EntryPointNotFoundException or BadImageFormatException)
        {
            throw new BackgroundRemovalException("unavailable", "Pictures cannot be processed on this machine.");
        }
    }

    public void Dispose()
    {
        _unload?.Dispose();
        _session?.Dispose();
        _run.Dispose();
    }
}
