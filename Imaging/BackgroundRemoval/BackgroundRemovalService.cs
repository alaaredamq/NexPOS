using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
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
    public const string ModelFileName = "birefnet-lite-512.onnx";

    /// <summary>The exact file this feature was tuned and checked against (revision-pinned; the hash is checked after download).</summary>
    public const string DefaultModelUrl =
        "https://huggingface.co/studioludens/birefnet-lite-512/resolve/962e67969ec6acec9c19fab76acee4f5e22e990c/onnx/model.onnx";

    public const string DefaultModelSha256 = "1cb0fb360dadd15af77c639085d77a9df67db0c64315560c3de005f676345ac2";
    public const long DefaultModelBytes = 191_877_254;

    /// <summary>Photos are worked on at most this size (the till keeps 640 px, the menu 1000 px; the extra is for clean edges after shrinking).</summary>
    public const int MaxSide = 1600;

    private static readonly float[] Mean = [0.485f, 0.456f, 0.406f];
    private static readonly float[] Std = [0.229f, 0.224f, 0.225f];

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
        _url = o.ModelUrl is { Length: > 0 } url ? url : DefaultModelUrl;
        _sha256 = o.ModelSha256 is { Length: > 0 } sha ? sha.ToLowerInvariant() : DefaultModelSha256;
        _total = DefaultModelBytes;
        if (o.UnloadWhenIdleFor is { } idle && idle > TimeSpan.Zero)
        {
            _idle = idle;
            _unload = new Timer(_ => UnloadIfIdle(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
    }

    private string ModelPath => Path.Combine(_folder, ModelFileName);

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
            var cut = await Task.Run(() => Cut(session, rgb, w, h), cancellationToken);
            return new CutoutResult(EncodePng(cut.Foreground, cut.Alpha, w, h), w, h, cut.Warning);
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

    /// <summary>The whole cut on plain arrays: the model's mask, refined to full resolution, and the product's colours along its border.</summary>
    public static (float[] Alpha, float[] Foreground, string? Warning) Cut(InferenceSession session, float[] rgb, int w, int h)
    {
        var input = session.InputMetadata.First();
        var dims = input.Value.Dimensions;
        var size = dims.Length == 4 && dims[2] > 0 ? dims[2] : 512;

        // Model input: the photo squashed to size x size (bilinear), normalised like ImageNet, channels first.
        var tensor = new DenseTensor<float>([1, 3, size, size]);
        var small = ResizeRgb(rgb, w, h, size, size);
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        for (var c = 0; c < 3; c++)
            tensor[0, c, y, x] = (small[(y * size + x) * 3 + c] - Mean[c]) / Std[c];

        using var results = session.Run([NamedOnnxValue.CreateFromTensor(input.Key, tensor)]);
        var output = results.First().AsEnumerable<float>().ToArray();
        // The export gives logits; an export that already gives 0..1 is left as it is.
        if (output.Any(v => v < -0.01f || v > 1.01f))
            for (var i = 0; i < output.Length; i++) output[i] = CutoutMath.Sigmoid(output[i]);

        var mask = CutoutMath.Upsample(output, size, size, w, h);
        var radius = Math.Max(2, (int)Math.Round(Math.Max(w, h) / 300.0));
        var alpha = CutoutMath.Refine(rgb, mask, w, h, radius);
        var foreground = CutoutMath.EstimateForeground(rgb, alpha, w, h);
        return (alpha, foreground, CutoutMath.Check(alpha, w, h));
    }

    public static InferenceSession CreateSession(string path)
    {
        var options = new SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            IntraOpNumThreads = Math.Max(1, Environment.ProcessorCount - 1),
        };
        return new InferenceSession(path, options);
    }

    private InferenceSession Session()
    {
        lock (_gate) return _session ??= CreateSession(ModelPath);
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

            var scale = Math.Min(1.0, (double)MaxSide / Math.Max(upright.Width, upright.Height));
            var w = Math.Max(1, (int)Math.Round(upright.Width * scale));
            var h = Math.Max(1, (int)Math.Round(upright.Height * scale));
            using var rgba = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul));
            using (var canvas = new SKCanvas(rgba))
            {
                canvas.Clear(SKColors.White); // a transparent PNG is judged on white, as the owner sees it
                using var image = SKImage.FromBitmap(upright);
                canvas.DrawImage(image, new SKRect(0, 0, w, h), new SKSamplingOptions(SKCubicResampler.Mitchell));
            }

            var pixels = rgba.GetPixelSpan();
            var rgb = new float[w * h * 3];
            for (var i = 0; i < w * h; i++)
            for (var c = 0; c < 3; c++)
                rgb[i * 3 + c] = pixels[i * 4 + c] / 255f;
            return (rgb, w, h);
        }
        catch (Exception e) when (e is DllNotFoundException or TypeInitializationException or EntryPointNotFoundException or BadImageFormatException)
        {
            throw new BackgroundRemovalException("unavailable", "Pictures cannot be processed on this machine.");
        }
    }

    private static byte[] EncodePng(float[] foreground, float[] alpha, int w, int h)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        var pixels = bitmap.GetPixelSpan();
        var bytes = new byte[pixels.Length];
        for (var i = 0; i < w * h; i++)
        {
            for (var c = 0; c < 3; c++) bytes[i * 4 + c] = (byte)Math.Clamp(foreground[i * 3 + c] * 255f + 0.5f, 0, 255);
            bytes[i * 4 + 3] = (byte)Math.Clamp(alpha[i] * 255f + 0.5f, 0, 255);
        }
        System.Runtime.InteropServices.Marshal.Copy(bytes, 0, bitmap.GetPixels(), bytes.Length);
        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    /// <summary>
    /// Resize of an RGB array for the model's input. When shrinking, each channel is first averaged over about one target pixel, so the model
    /// sees a smooth picture rather than every third pixel (which would make fine patterns flicker into false edges).
    /// </summary>
    public static float[] ResizeRgb(float[] rgb, int sw, int sh, int dw, int dh)
    {
        var result = new float[dw * dh * 3];
        var channel = new double[sw * sh];
        var radius = (int)Math.Floor(Math.Max((double)sw / dw, (double)sh / dh) / 2);
        for (var c = 0; c < 3; c++)
        {
            for (var i = 0; i < sw * sh; i++) channel[i] = rgb[i * 3 + c];
            var smooth = radius > 0 ? CutoutMath.BoxMean(channel, sw, sh, radius) : channel;
            var scaled = CutoutMath.Upsample(Array.ConvertAll(smooth, v => (float)v), sw, sh, dw, dh);
            for (var i = 0; i < dw * dh; i++) result[i * 3 + c] = scaled[i];
        }
        return result;
    }

    public void Dispose()
    {
        _unload?.Dispose();
        _session?.Dispose();
        _run.Dispose();
    }
}
