using System.ComponentModel.DataAnnotations;
using Core.Auditing;
using Core.Entities.Base;

namespace Core.Entities.Sales;

/// <summary>
/// A file kept with a receipt: typically a photo or scan of the paper the customer signed. The bytes live in the business database (their own
/// table, never loaded with the receipt) so a backup and a restore always bring the files back with the sales they belong to.
/// Adding and removing one is written to the audit trail by the service; the row itself is left out of it (the bytes would flood it).
/// </summary>
[AuditIgnoreEntity]
public class ReceiptAttachment : BaseEntity, IEntityBase<int>
{
    public int ReceiptId { get; set; }

    public Receipt Receipt { get; set; } = null!;

    /// <summary>The name the file had when it was added (shown and used on download).</summary>
    [StringLength(255)]
    public string FileName { get; set; } = null!;

    /// <summary>What the bytes really are (checked from their first bytes, not trusted from the browser).</summary>
    [StringLength(100)]
    public string ContentType { get; set; } = null!;

    public long SizeBytes { get; set; }

    public byte[] Content { get; set; } = [];

    [StringLength(200)]
    public string? Note { get; set; }

    public int UserId { get; set; }

    /// <summary>Who added it, copied so the line outlives the user.</summary>
    [StringLength(100)]
    public string? AddedBy { get; set; }
}
