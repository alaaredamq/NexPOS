using System.Text.Json;
using Microsoft.Extensions.Primitives;

namespace Web.ShopNetwork;

/// <summary>
/// The main PC's "other PCs may connect" switch, kept beside the database, and the Kestrel endpoints that follow from it: the usual
/// local address always, plus the encrypted shop network one while the switch is on. Kestrel watches these, so turning the
/// switch opens or closes the port at once, without a restart.
/// </summary>
public sealed class ShopNetworkSettings
{
    public const string EndpointName = "ShopNetwork";
    public const int DefaultPort = 5643;

    private readonly string _path;
    private readonly Endpoints _endpoints;

    public ShopNetworkSettings(string path, string? localUrls)
    {
        _path = path;
        Port = int.TryParse(Environment.GetEnvironmentVariable("NEXPOS_SHOP_PORT"), out var port) ? port : DefaultPort;
        Enabled = Read();
        _endpoints = new Endpoints(localUrls, Port);
        _endpoints.Set(Enabled);
        Kestrel = new ConfigurationRoot([_endpoints]);
    }

    public int Port { get; }

    public bool Enabled { get; private set; }

    /// <summary>What Kestrel is configured from (and watches).</summary>
    public IConfiguration Kestrel { get; }

    public void Save(bool enabled)
    {
        File.WriteAllText(_path, JsonSerializer.Serialize(new Stored(enabled)));
        Enabled = enabled;
        _endpoints.Set(enabled);
    }

    private bool Read()
    {
        try { return File.Exists(_path) && JsonSerializer.Deserialize<Stored>(File.ReadAllText(_path))?.Enabled == true; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return false; } // closed is the safe reading
    }

    private sealed record Stored(bool Enabled);

    private sealed class Endpoints(string? localUrls, int port) : ConfigurationProvider, IConfigurationSource
    {
        public IConfigurationProvider Build(IConfigurationBuilder builder) => this;

        public void Set(bool open)
        {
            var data = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            // Endpoints named here replace "Urls", so the local address has to be among them.
            var local = (localUrls ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            for (var i = 0; i < local.Length; i++) data[$"Endpoints:Local{i}:Url"] = local[i];
            if (open) data[$"Endpoints:{EndpointName}:Url"] = $"https://*:{port}";
            Data = data;
            OnReload();
        }
    }
}
