using System.Net;
using System.Net.Security;
using Common.Licensing;
using Web.Api.Infrastructure;
using Web.ShopNetwork;

namespace Web.ExtraPc;

/// <summary>
/// The extra PC's line to the main PC: which address answers, whether it is there, and one HTTP client that accepts the main PC's own
/// certificate and no other. A heartbeat finds out within seconds that the main PC is gone, so a pulled network cable gives a clear
/// message at once instead of a screen that hangs.
/// </summary>
public sealed class MainPcClient : BackgroundService
{
    private static readonly TimeSpan Beat = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan BeatLimit = TimeSpan.FromSeconds(3);

    private readonly ThisPc _thisPc;
    private readonly ILogger<MainPcClient> _logger;
    private readonly HttpClient _http;
    private CancellationTokenSource _line = new();
    private string? _address;

    public MainPcClient(ThisPc thisPc, ILogger<MainPcClient> logger)
    {
        _thisPc = thisPc;
        _logger = logger;
        _http = NewClient((certificate, _) => ShopCertificate.Fingerprint(certificate) == _thisPc.Link?.Certificate);
    }

    /// <summary>The main PC answered the last heartbeat.</summary>
    public bool IsUp { get; private set; }

    /// <summary>Why the main PC turned this one away (an <c>ApiCodes</c> value), or null.</summary>
    public string? RefusedWith { get; private set; }

    /// <summary>Cancelled the moment the main PC is lost: everything waiting for it stops waiting.</summary>
    public CancellationToken Line => _line.Token;

    private static HttpClient NewClient(Func<System.Security.Cryptography.X509Certificates.X509Certificate, SslPolicyErrors, bool> trust) => new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        AutomaticDecompression = DecompressionMethods.None,
        ConnectTimeout = TimeSpan.FromSeconds(3),
        PooledConnectionIdleTimeout = TimeSpan.FromMinutes(1),
        SslOptions = new SslClientAuthenticationOptions
        {
            RemoteCertificateValidationCallback = (_, certificate, _, errors) => certificate is not null && trust(certificate, errors),
        },
    })
    { Timeout = Timeout.InfiniteTimeSpan };

    private static Uri At(string address, int port, string pathAndQuery) =>
        new($"https://{(address.Contains(':') ? $"[{address}]" : address)}:{port}{pathAndQuery}");

    /// <summary>Sends to the main PC with this PC's token. Throws <see cref="HttpRequestException"/> / <see cref="OperationCanceledException"/> when it is gone.</summary>
    public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, string pathAndQuery, CancellationToken ct)
    {
        var link = _thisPc.Link ?? throw new HttpRequestException("This PC is not connected to a main PC.");
        request.RequestUri = At(_address ?? link.Addresses[0], link.Port, pathAndQuery);
        request.Headers.Remove(PcProtocol.TokenHeader);
        request.Headers.Add(PcProtocol.TokenHeader, link.Token);
        var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.Headers.TryGetValues(PcProtocol.RefusedHeader, out var why)) Refuse(why.First());
        return response;
    }

    private void Refuse(string why)
    {
        if (RefusedWith != why) _logger.LogWarning("The main PC refused this PC: {Reason}", why);
        RefusedWith = why;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            // One slow answer is not an outage, so a miss is checked once more, at every address this PC knows.
            if (_thisPc.Link is not null && !await CheckAsync(stoppingToken) && !stoppingToken.IsCancellationRequested) Lost();
            try { await Task.Delay(Beat, stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>One heartbeat: the address that worked last, then all of them at once. True when the main PC answered (also when it refused).</summary>
    public async Task<bool> CheckAsync(CancellationToken ct)
    {
        if (_thisPc.Link is not { } link) return false;
        if (_address is { } last && await AskAsync(link, last, ct)) return true;

        using var answered = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var asking = link.Addresses.Select(address => AskAsync(link, address, answered.Token)).ToList();
        while (asking.Count > 0)
        {
            var done = await Task.WhenAny(asking);
            if (await done)
            {
                answered.Cancel();
                return true;
            }
            asking.Remove(done);
        }
        return false;
    }

    private async Task<bool> AskAsync(MainPcLink link, string address, CancellationToken ct)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(BeatLimit);
            using var request = new HttpRequestMessage(HttpMethod.Get, At(address, link.Port, PcProtocol.Hello));
            request.Headers.Add(PcProtocol.TokenHeader, link.Token);
            using var response = await _http.SendAsync(request, limit.Token);
            if (response.Headers.TryGetValues(PcProtocol.RefusedHeader, out var why))
            {
                Refuse(why.First());
            }
            else
            {
                if (!response.IsSuccessStatusCode || await response.Content.ReadFromJsonAsync<HelloAnswer>(PcProtocol.Json, limit.Token) is not { } hello) return false;
                RefusedWith = null;
                Remember(link, address, hello);
            }

            _address = address;
            if (!IsUp) _logger.LogInformation("Connected to the main PC at {Address}", address);
            IsUp = true;
            return true;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or System.Text.Json.JsonException or OperationCanceledException)
        {
            _logger.LogDebug(e, "No answer from the main PC at {Address}", address);
            return false;
        }
    }

    /// <summary>Keeps the newest list of addresses: routers hand out new ones, and the main PC may get a new name.</summary>
    private void Remember(MainPcLink link, string worked, HelloAnswer hello)
    {
        var addresses = Addresses(hello.MainPc, hello.Addresses, worked);
        if (_thisPc.Link != link || (link.Name == hello.Name && link.MainPc == hello.MainPc && link.Addresses.SequenceEqual(addresses))) return;
        _thisPc.Connect(link with { Name = hello.Name, MainPc = hello.MainPc, Addresses = addresses });
    }

    private static List<string> Addresses(string mainPc, IEnumerable<string> others, string worked) =>
        new[] { mainPc }.Concat(others).Append(worked).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private void Lost()
    {
        if (!IsUp) return;
        IsUp = false;
        _logger.LogWarning("The main PC does not answer");
        var old = Interlocked.Exchange(ref _line, new CancellationTokenSource());
        old.Cancel();
    }

    // ---- connecting --------------------------------------------------------------------------------------------

    /// <summary>
    /// Pairs with the main PC at <paramref name="typed"/> (its name or address). Neither side sends the code: see <see cref="PairingProof"/>.
    /// The returned code is an <c>ApiCodes</c> value from the main PC, or one of the connector's own.
    /// </summary>
    public async Task<string?> PairAsync(string typed, string code, CancellationToken ct)
    {
        if (PairingProof.Normalize(code) is not { } normalized) return ApiCodes.InvalidPairingCode;
        var (address, port) = Split(typed);
        if (address.Length == 0) return ApiCodes.MainPcUnreachable;

        // The certificate this PC really talks to goes into the proof, so a PC in between cannot pass it on.
        string? seen = null;
        using var http = NewClient((certificate, _) => { seen = ShopCertificate.Fingerprint(certificate); return true; });
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(20));
            // Asked once to see the certificate (the answer is a refusal, this PC has no token yet).
            using (await http.GetAsync(At(address, port, PcProtocol.Hello), limit.Token)) { }
            var certificate = seen!;

            var key = PairingProof.KeyOf(normalized);
            var nonce = PairingProof.NewNonce();
            using var response = await http.PostAsJsonAsync(At(address, port, PcProtocol.Pair),
                new PairPcRequest(nonce, PairingProof.OfExtraPc(key, certificate, nonce)), PcProtocol.Json, limit.Token);
            if (!response.IsSuccessStatusCode)
            {
                var problem = await response.Content.ReadFromJsonAsync<System.Text.Json.Nodes.JsonObject>(limit.Token);
                return (string?)problem?["code"] ?? ApiCodes.InternalError;
            }

            var answer = await response.Content.ReadFromJsonAsync<PairPcAnswer>(PcProtocol.Json, limit.Token);
            if (answer is null || seen != certificate || !PairingProof.Matches(PairingProof.OfMainPc(key, certificate, nonce, answer.Token), answer.Proof))
                return ApiCodes.InvalidPairingCode;

            _thisPc.Connect(new MainPcLink(Addresses(answer.MainPc, answer.Addresses, address), port, certificate, answer.Token, answer.Name, answer.MainPc));
            _address = address;
            RefusedWith = null;
            IsUp = true;
            return null;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or System.Text.Json.JsonException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            _logger.LogWarning("Could not reach a main PC at {Address}: {Reason}", address, e.Message);
            return ApiCodes.MainPcUnreachable;
        }
    }

    /// <summary>The main PC moved to an address this PC cannot find on its own: try the one typed, with the link it already has.</summary>
    public async Task<bool> MoveToAsync(string typed, CancellationToken ct)
    {
        if (_thisPc.Link is not { } link) return false;
        var (address, port) = Split(typed);
        if (address.Length == 0) return false;
        _thisPc.Connect(link with { Addresses = link.Addresses.Prepend(address).Distinct(StringComparer.OrdinalIgnoreCase).ToList(), Port = port });
        _address = address;
        return await CheckAsync(ct);
    }

    public void Disconnect()
    {
        _thisPc.BecomeExtra();
        _address = null;
        RefusedWith = null;
        Lost();
    }

    private static (string Address, int Port) Split(string typed)
    {
        typed = typed.Trim();
        if (Uri.TryCreate(typed.Contains("://", StringComparison.Ordinal) ? typed : "https://" + typed, UriKind.Absolute, out var uri)
            && Uri.CheckHostName(uri.Host) != UriHostNameType.Unknown)
            return (uri.Host.Trim('[', ']'), uri.IsDefaultPort ? ShopNetworkSettings.DefaultPort : uri.Port);
        return ("", 0);
    }
}
