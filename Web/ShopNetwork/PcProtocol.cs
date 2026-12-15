using System.Text.Json;

namespace Web.ShopNetwork;

/// <summary>
/// What an extra PC and the main PC say to each other besides the app's own pages, all under <see cref="Prefix"/>. The two may run
/// different versions for a while (the screens always come from the main PC), so only ever add to this.
/// </summary>
public static class PcProtocol
{
    public const string Prefix = "/_pc";
    public const string Pair = Prefix + "/pair";
    public const string Hello = Prefix + "/hello";
    public const string NextJob = Prefix + "/jobs/next";
    public const string JobDone = Prefix + "/jobs/done";

    /// <summary>The extra PC's token. Added by its connector; the browser there never sees it.</summary>
    public const string TokenHeader = "X-Till-Token";

    /// <summary>On a refusal: why (an <c>ApiCodes</c> value), so the connector can tell it from an answer of the app.</summary>
    public const string RefusedHeader = "X-Coduo-Pc-Refused";

    /// <summary>How long the main PC holds a question for work before answering "nothing".</summary>
    public static readonly TimeSpan JobWait = TimeSpan.FromSeconds(20);

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
}

public sealed record PairPcRequest(string Nonce, string Proof);

public sealed record PairPcAnswer(string Token, string Proof, string Name, string MainPc, IReadOnlyList<string> Addresses);

/// <param name="Addresses">Where the main PC can be reached now: an extra PC keeps the newest list, for when the router hands out new ones.</param>
public sealed record HelloAnswer(string Name, string MainPc, IReadOnlyList<string> Addresses);

public enum PrintJobKind { Bytes, Text, IsAvailable, Printers }

/// <summary>Something for the extra PC's own printer.</summary>
public sealed record PrintJob(string Id, PrintJobKind Kind, string Printer = "", string Name = "", byte[]? Bytes = null, string? Text = null, bool QuickFail = false);

public sealed record PrintJobResult(string Id, bool Ok, IReadOnlyList<string>? Printers = null);
