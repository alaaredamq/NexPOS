using System.Security.Cryptography;
using Application.Services.Products.Cutout;
using Microsoft.ML.OnnxRuntime;

namespace CoduoStudio.Cutout;

/// <summary>
/// The background-removal model on this PC. It is the same file, in the same folder, as the POS uses (%LocalAppData%\NexPOS\models), so a PC
/// that already removed a background in the POS needs no download here, and the other way round.
/// </summary>
internal sealed class ModelStore : IDisposable
{
    public static readonly string Folder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NexPOS", "models");

    public static string FilePath => Path.Combine(Folder, CutoutEngine.ModelFileName);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private InferenceSession? _session;

    public bool IsOnDisk => File.Exists(FilePath);

    /// <summary>The loaded model; the file's fingerprint is checked before it is loaded the first time.</summary>
    public async Task<InferenceSession> SessionAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (_session is not null) return _session;
            _session = await Task.Run(() =>
            {
                if (!File.Exists(FilePath)) throw new FileNotFoundException("The model is not on this PC yet.");
                using (var stream = File.OpenRead(FilePath))
                    if (!Convert.ToHexString(SHA256.HashData(stream)).Equals(CutoutEngine.DefaultModelSha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("The model file in the models folder is not the expected one. Delete it and download it again.");
                return CutoutEngine.CreateSession(FilePath);
            });
            return _session;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Downloads the pinned model once, checking its fingerprint before it is put in place.</summary>
    public static async Task DownloadAsync(IProgress<(long Done, long Total)> progress, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Folder);
        var temp = FilePath + ".download";
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("CoduoStudio");
            using var response = await client.GetAsync(CutoutEngine.DefaultModelUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? CutoutEngine.DefaultModelBytes;

            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long done = 0;
            await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken))
            await using (var target = File.Create(temp))
            {
                var buffer = new byte[1 << 16];
                int read;
                var last = Environment.TickCount64;
                while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    sha.AppendData(buffer, 0, read);
                    done += read;
                    if (Environment.TickCount64 - last > 100)
                    {
                        progress.Report((done, total));
                        last = Environment.TickCount64;
                    }
                }
            }
            progress.Report((done, total));

            if (!Convert.ToHexString(sha.GetHashAndReset()).Equals(CutoutEngine.DefaultModelSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The downloaded model does not match its expected fingerprint, so it was not kept.");
            File.Move(temp, FilePath, overwrite: true);
        }
        finally
        {
            try { File.Delete(temp); } catch (IOException) { }
        }
    }

    public void Dispose()
    {
        _session?.Dispose();
        _gate.Dispose();
    }
}
