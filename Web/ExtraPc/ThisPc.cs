using System.Text.Json;

namespace Web.ExtraPc;

/// <summary>How an extra PC reaches its main PC. The token is this PC's right to connect: it stays in this file and is never shown to the browser.</summary>
/// <param name="Addresses">Where the main PC was last known to be, its computer name first.</param>
/// <param name="Certificate">SHA-256 of the main PC's certificate: anything else that answers is not the main PC.</param>
public sealed record MainPcLink(IReadOnlyList<string> Addresses, int Port, string Certificate, string Token, string Name, string MainPc);

/// <summary>
/// What this PC is: the shop's main PC (it has the database and serves the others) or an extra one (it only opens the main PC's screens and prints).
/// Kept in <c>this-pc.json</c> beside the database. No file means main PC: every PC installed before this existed is one.
/// </summary>
public sealed class ThisPc
{
    /// <summary>The desktop app starts the server again when it ends with this code (see electron-main.js).</summary>
    public const int RestartExitCode = 75;

    private readonly string _path;
    private Stored? _stored;

    public ThisPc(string path)
    {
        _path = path;
        try { _stored = File.Exists(path) ? JsonSerializer.Deserialize<Stored>(File.ReadAllText(path)) : null; }
        catch (JsonException) { _stored = new Stored(true, null); } // damaged: only an extra PC keeps anything here worth damaging, so ask again
    }

    private sealed record Stored(bool Extra, MainPcLink? Link);

    /// <summary>Nobody has said yet what this PC is.</summary>
    public bool Unknown => _stored is null;

    public bool IsExtra => _stored?.Extra == true;

    /// <summary>Null on the main PC, and on an extra PC that is not connected yet.</summary>
    public MainPcLink? Link => _stored?.Link;

    public void BecomeMain() => Save(new Stored(false, null));
    public void BecomeExtra() => Save(new Stored(true, null));
    public void Connect(MainPcLink link) => Save(new Stored(true, link));

    private void Save(Stored value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(value));
        File.Move(temp, _path, overwrite: true);
        _stored = value;
    }
}
