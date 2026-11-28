using System.Security.Claims;
using Application.Services.Sales;
using Microsoft.AspNetCore.Mvc;
using Swashbuckle.AspNetCore.Annotations;
using Web.Api.Infrastructure;
using Web.Attributes;
using Web.Helpers;

namespace Web.Api.Receipts;

public sealed record ReceiptAttachmentDto
{
    public required int Id { get; init; }

    public required string FileName { get; init; }

    /// <summary><c>image/jpeg</c>, <c>image/png</c>, <c>image/webp</c> or <c>application/pdf</c>.</summary>
    public required string ContentType { get; init; }

    public required long SizeBytes { get; init; }

    public string? Note { get; init; }

    public string? AddedBy { get; init; }

    public required DateTime CreatedAt { get; init; }

    /// <summary>Where to read the file (inline, so a picture or PDF opens in the browser).</summary>
    public required string Url { get; init; }
}

/// <summary>A file sent as multipart form data.</summary>
public sealed class ReceiptAttachmentForm
{
    public IFormFile? File { get; set; }

    public string? Note { get; set; }
}

/// <summary>
/// Files kept with a receipt, such as a photo or scan of the paper the customer signed. Pictures (JPEG, PNG, WebP) and PDFs up to 5 MB, 20 per
/// receipt; they are part of the shop's database, so every backup carries them. Refusals: 400 <c>file_empty</c>, <c>file_too_big</c>,
/// <c>file_type_not_allowed</c>, <c>too_many_files</c>; 404 for an unknown receipt or file.
/// </summary>
[Route("api/v1/receipts")]
[SwaggerTag("Receipts")]
public sealed class ReceiptAttachmentsController : ApiControllerBase
{
    private readonly IReceiptAttachmentService _files;

    public ReceiptAttachmentsController(IReceiptAttachmentService files) => _files = files;

    /// <summary>The files kept with a receipt, oldest first.</summary>
    [HttpGet("{id:int}/attachments")]
    [RequirePermission(PermissionHelper.Permissions.Sales_View)]
    [ProducesResponseType<IReadOnlyList<ReceiptAttachmentDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "listReceiptAttachments")]
    public async Task<ActionResult<IReadOnlyList<ReceiptAttachmentDto>>> List(int id)
        => await _files.ListAsync(id) is { } files ? files.Select(ToDto).ToList() : NotFound();

    /// <summary>Keeps a file with the receipt (multipart: <c>file</c>, optional <c>note</c>).</summary>
    [HttpPost("{id:int}/attachments")]
    [RequirePermission(PermissionHelper.Permissions.Sales_View)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(ReceiptAttachmentService.MaxBytes + 64 * 1024)]
    [ProducesResponseType<ReceiptAttachmentDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "addReceiptAttachment")]
    public async Task<ActionResult<ReceiptAttachmentDto>> Add(int id, [FromForm] ReceiptAttachmentForm form)
    {
        if (form.File is not { } file)
            return ValidationFailure("file", "Choose a file to keep with the receipt.");
        if (file.Length > ReceiptAttachmentService.MaxBytes)
            return Refused("file_too_big", "The file is bigger than 5 MB. Take the photo at a lower resolution or scan to PDF.");

        try
        {
            await using var stream = file.OpenReadStream();
            var saved = await _files.AddAsync(id, file.FileName, stream, form.Note, CurrentUserId, User.FindFirstValue(ClaimTypes.Name));
            return saved is null ? NotFound() : StatusCode(StatusCodes.Status201Created, ToDto(saved));
        }
        catch (ReceiptAttachmentException ex)
        {
            return Refused(ex.Code, ex.Message);
        }
    }

    /// <summary>The file itself, inline (a picture or PDF opens in the browser; the download keeps its name).</summary>
    [HttpGet("{id:int}/attachments/{attachmentId:int}")]
    [RequirePermission(PermissionHelper.Permissions.Sales_View)]
    [Produces("application/octet-stream", "application/json")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK, "application/octet-stream")]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "getReceiptAttachment")]
    public async Task<IActionResult> Get(int id, int attachmentId)
    {
        if (await _files.GetAsync(id, attachmentId) is not { } file) return NotFound();
        Response.Headers.ContentDisposition = new System.Net.Mime.ContentDisposition { Inline = true, FileName = file.Info.FileName }.ToString();
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(file.Content, file.Info.ContentType);
    }

    /// <summary>Removes the file for good.</summary>
    [HttpDelete("{id:int}/attachments/{attachmentId:int}")]
    [RequirePermission(PermissionHelper.Permissions.Sales_Edit)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "removeReceiptAttachment")]
    public async Task<IActionResult> Remove(int id, int attachmentId)
        => await _files.RemoveAsync(id, attachmentId, CurrentUserId) ? NoContent() : NotFound();

    private ObjectResult Refused(string code, string message) => Failure(StatusCodes.Status400BadRequest, code, message);

    private static ReceiptAttachmentDto ToDto(ReceiptAttachmentInfo a) => new()
    {
        Id = a.Id,
        FileName = a.FileName,
        ContentType = a.ContentType,
        SizeBytes = a.SizeBytes,
        Note = a.Note,
        AddedBy = a.AddedBy,
        CreatedAt = DateTime.SpecifyKind(a.CreatedAtUtc, DateTimeKind.Utc),
        Url = $"/api/v1/receipts/{a.ReceiptId}/attachments/{a.Id}",
    };
}
