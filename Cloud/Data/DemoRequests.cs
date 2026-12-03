namespace Cloud.Data;

/// <summary>
/// A shop that asked for a demo from the public landing page (the slip under "Bring your Excel sheet"). The provider sees it in the
/// console's Demo requests page, with a badge on the rail until someone opens it, and calls or messages them back.
/// </summary>
public class DemoRequest
{
    public int Id { get; set; }
    /// <summary>Who asked, if they gave a name.</summary>
    public string? Name { get; set; }
    /// <summary>The number to call or WhatsApp back. Always there.</summary>
    public string Phone { get; set; } = "";
    /// <summary>What they sell and where, in their words ("a minimarket with two counters, in Hamra").</summary>
    public string Business { get; set; } = "";
    /// <summary>The plan they clicked on the page before asking (Basic, Pro, Online), if any.</summary>
    public string? Plan { get; set; }
    public DateTime CreatedAt { get; set; }
    /// <summary>When the provider first saw it in the console; null while it is new (the rail's badge counts these).</summary>
    public DateTime? SeenAt { get; set; }
    /// <summary>When the provider marked it handled (called back, demo given).</summary>
    public DateTime? DoneAt { get; set; }
}
