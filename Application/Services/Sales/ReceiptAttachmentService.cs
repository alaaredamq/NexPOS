using Core.Auditing;
using Core.Entities.Logging;
using Core.Entities.Sales;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Application.Services.Sales;

/// <summary>A file kept with a receipt, without its bytes.</summary>
public sealed record ReceiptAttachmentInfo(int Id, int ReceiptId, string FileName, string ContentType, long SizeBytes, string? Note, string? AddedBy, DateTime CreatedAtUtc);

/// <summary>Why a file was refused (<see cref="Code"/> is the API's error code).</summary>
public sealed class ReceiptAttachmentException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public interface IReceiptAttachmentService
{
    /// <summary>The files of a receipt, oldest first; null for an unknown receipt.</summary>
    Task<IReadOnlyList<ReceiptAttachmentInfo>?> ListAsync(int receiptId);

    /// <summary>Keeps a file with the receipt. Throws <see cref="ReceiptAttachmentException"/> for a file that is too big, empty, not an image
    /// or PDF, or one too many; null for an unknown receipt.</summary>
    Task<ReceiptAttachmentInfo?> AddAsync(int receiptId, string fileName, Stream content, string? note, int userId, string? username);

    /// <summary>The file and its bytes; null when the receipt has no such file.</summary>
    Task<(ReceiptAttachmentInfo Info, byte[] Content)?> GetAsync(int receiptId, int attachmentId);

    /// <summary>Removes the file for good; false when the receipt has no such file.</summary>
    Task<bool> RemoveAsync(int receiptId, int attachmentId, int userId);
}

/// <summary>
/// Files kept with receipts (a photo or scan of the signed paper). Only pictures (JPEG, PNG, WebP) and PDFs, recognised by their first bytes
/// rather than by what the browser says they are, up to <see cref="MaxBytes"/> each and <see cref="MaxPerReceipt"/> per receipt.
/// </summary>
public sealed class ReceiptAttachmentService(ErpDbContext db, IAuditTrail audit) : IReceiptAttachmentService
{
    public const long MaxBytes = 5 * 1024 * 1024;
    public const int MaxPerReceipt = 20;

    public async Task<IReadOnlyList<ReceiptAttachmentInfo>?> ListAsync(int receiptId)
    {
        if (!await ReceiptExistsAsync(receiptId)) return null;
        return await Infos(db.ReceiptAttachments.AsNoTracking().Where(a => a.ReceiptId == receiptId).OrderBy(a => a.CreatedAt).ThenBy(a => a.Id))
            .ToListAsync();
    }

    public async Task<ReceiptAttachmentInfo?> AddAsync(int receiptId, string fileName, Stream content, string? note, int userId, string? username)
    {
        var receipt = await db.Receipts.AsNoTracking().Where(r => r.Id == receiptId && !r.IsDeleted)
            .Select(r => new { r.Id, r.ReceiptNumber }).FirstOrDefaultAsync();
        if (receipt is null) return null;

        if (await db.ReceiptAttachments.CountAsync(a => a.ReceiptId == receiptId) >= MaxPerReceipt)
            throw new ReceiptAttachmentException("too_many_files", $"A receipt keeps at most {MaxPerReceipt} files.");

        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer);
        if (buffer.Length == 0)
            throw new ReceiptAttachmentException("file_empty", "The file is empty.");
        if (buffer.Length > MaxBytes)
            throw new ReceiptAttachmentException("file_too_big", "The file is bigger than 5 MB. Take the photo at a lower resolution or scan to PDF.");

        var bytes = buffer.ToArray();
        var type = Sniff(bytes)
            ?? throw new ReceiptAttachmentException("file_type_not_allowed", "Only pictures (JPEG, PNG, WebP) and PDF files can be kept with a receipt.");

        var name = CleanName(fileName, type);
        var attachment = new ReceiptAttachment
        {
            ReceiptId = receiptId,
            FileName = name,
            ContentType = type,
            SizeBytes = bytes.Length,
            Content = bytes,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim()[..Math.Min(note.Trim().Length, 200)],
            UserId = userId,
            AddedBy = username,
            CreatedAt = DateTime.UtcNow,
        };
        db.ReceiptAttachments.Add(attachment);
        await db.SaveChangesAsync();

        audit.LogBusiness(AuditActions.ReceiptFileAdded, $"File '{name}' kept with receipt {receipt.ReceiptNumber}", "Receipt",
            entityId: receiptId, entityLabel: receipt.ReceiptNumber,
            details: new { attachmentId = attachment.Id, fileName = name, contentType = type, sizeBytes = bytes.Length });

        return ToInfo(attachment);
    }

    public async Task<(ReceiptAttachmentInfo Info, byte[] Content)?> GetAsync(int receiptId, int attachmentId)
    {
        var a = await db.ReceiptAttachments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == attachmentId && x.ReceiptId == receiptId);
        return a is null ? null : (ToInfo(a), a.Content);
    }

    public async Task<bool> RemoveAsync(int receiptId, int attachmentId, int userId)
    {
        var info = await Infos(db.ReceiptAttachments.AsNoTracking().Where(x => x.Id == attachmentId && x.ReceiptId == receiptId)).FirstOrDefaultAsync();
        if (info is null) return false;

        await db.ReceiptAttachments.Where(x => x.Id == attachmentId).ExecuteDeleteAsync();
        var number = await db.Receipts.AsNoTracking().Where(r => r.Id == receiptId).Select(r => r.ReceiptNumber).FirstOrDefaultAsync();
        audit.LogBusiness(AuditActions.ReceiptFileRemoved, $"File '{info.FileName}' removed from receipt {number}", "Receipt",
            entityId: receiptId, entityLabel: number,
            details: new { attachmentId, info.FileName, info.SizeBytes, removedBy = userId });
        return true;
    }

    private Task<bool> ReceiptExistsAsync(int receiptId) => db.Receipts.AnyAsync(r => r.Id == receiptId && !r.IsDeleted);

    private static IQueryable<ReceiptAttachmentInfo> Infos(IQueryable<ReceiptAttachment> query)
        => query.Select(a => new ReceiptAttachmentInfo(a.Id, a.ReceiptId, a.FileName, a.ContentType, a.SizeBytes, a.Note, a.AddedBy, a.CreatedAt));

    private static ReceiptAttachmentInfo ToInfo(ReceiptAttachment a)
        => new(a.Id, a.ReceiptId, a.FileName, a.ContentType, a.SizeBytes, a.Note, a.AddedBy, a.CreatedAt);

    /// <summary>The real type of the bytes, or null when it is not one that may be kept.</summary>
    internal static string? Sniff(byte[] b)
    {
        bool Starts(params byte[] sig) => b.Length >= sig.Length && sig.Select((x, i) => b[i] == x).All(x => x);
        if (Starts(0xFF, 0xD8, 0xFF)) return "image/jpeg";
        if (Starts(0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A)) return "image/png";
        if (Starts(0x25, 0x50, 0x44, 0x46, 0x2D)) return "application/pdf"; // %PDF-
        if (b.Length >= 12 && Starts(0x52, 0x49, 0x46, 0x46) && b[8] == 0x57 && b[9] == 0x45 && b[10] == 0x42 && b[11] == 0x50) return "image/webp";
        return null;
    }

    /// <summary>The file's own name without any folder, and with the extension that matches what it really is.</summary>
    private static string CleanName(string fileName, string type)
    {
        var name = Path.GetFileName((fileName ?? "").Replace('\\', '/').Split('/').Last()).Trim();
        var extension = type switch
        {
            "image/jpeg" => ".jpg",
            "image/png" => ".png",
            "image/webp" => ".webp",
            _ => ".pdf",
        };
        var stem = Path.GetFileNameWithoutExtension(name);
        if (string.IsNullOrWhiteSpace(stem)) stem = "receipt-file";
        if (stem.Length > 200) stem = stem[..200];
        var current = Path.GetExtension(name).ToLowerInvariant();
        var keep = current == extension || (extension == ".jpg" && current == ".jpeg");
        return keep ? stem + current : stem + extension;
    }
}
