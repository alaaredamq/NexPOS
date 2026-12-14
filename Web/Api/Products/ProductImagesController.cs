using Application.Services.Products;
using Imaging.BackgroundRemoval;
using Microsoft.AspNetCore.Mvc;
using Swashbuckle.AspNetCore.Annotations;
using Web.Api.Infrastructure;
using Web.Attributes;
using Web.Helpers;

namespace Web.Api.Products;

/// <summary>The product's picture address after a change; null once it is removed.</summary>
public sealed record ProductImageDto
{
    public string? ImageUrl { get; init; }
}

/// <summary>Whether this computer can remove backgrounds yet. The model is downloaded once, on first use (about 190 MB).</summary>
public sealed record BackgroundRemovalStatusDto
{
    /// <summary><c>missing</c> (not downloaded), <c>downloading</c>, <c>ready</c> or <c>failed</c> (see <see cref="Error"/>).</summary>
    public required string State { get; init; }

    public required long DownloadedBytes { get; init; }

    public required long TotalBytes { get; init; }

    public string? Error { get; init; }

    /// <summary>Where the model file goes; a shop without internet can copy it there by hand.</summary>
    public required string ModelFolder { get; init; }
}

/// <summary>A picture sent as multipart form data.</summary>
public sealed class ProductImageForm
{
    public IFormFile? File { get; set; }
}

/// <summary>
/// A product's picture, shown on its key at the till. JPEG, PNG or WebP up to 8 MB; the server turns it upright and keeps a WebP of at most
/// 640 px (the browser normally shrinks it before sending). Pictures live in the shop's database, so every backup carries them.
/// Refusals: 400 <c>file_empty</c>, <c>file_too_big</c>, <c>file_type_not_allowed</c>, <c>file_unreadable</c>; 404 for an unknown product.
/// </summary>
[Route("api/v1/products")]
[SwaggerTag("Products")]
public sealed class ProductImagesController : ApiControllerBase
{
    private readonly IProductImageService _images;
    private readonly IBackgroundRemovalService _cutouts;

    public ProductImagesController(IProductImageService images, IBackgroundRemovalService cutouts)
    {
        _images = images;
        _cutouts = cutouts;
    }

    /// <summary>The picture itself. Any signed-in user may read it (cashiers see it on the till's keys).</summary>
    /// <remarks>The address carries a version (<c>?v=</c>) that changes with every new picture, so it is cached for a year.</remarks>
    [HttpGet("{id:int}/image")]
    [AnySignedInUser]
    [Produces("image/webp", "application/json")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK, "image/webp")]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "getProductImage")]
    public async Task<IActionResult> Image(int id)
    {
        if (await _images.GetAsync(id) is not { } image) return NotFound();
        Response.Headers.CacheControl = "private, max-age=31536000, immutable";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(image.Content, image.ContentType);
    }

    /// <summary>Sets (or replaces) the product's picture (multipart: <c>file</c>).</summary>
    [HttpPut("{id:int}/image")]
    [RequireAnyPermission(PermissionHelper.Permissions.Products_Create, PermissionHelper.Permissions.Products_Edit)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(ProductImageService.MaxBytes + 64 * 1024)]
    [ProducesResponseType<ProductImageDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "setProductImage")]
    public async Task<ActionResult<ProductImageDto>> Set(int id, [FromForm] ProductImageForm form)
    {
        if (form.File is not { } file) return ValidationFailure("file", "Choose a picture.");
        if (file.Length > ProductImageService.MaxBytes) return Refused("file_too_big", "The picture is bigger than 8 MB.");

        try
        {
            await using var stream = file.OpenReadStream();
            return await _images.SetAsync(id, stream) is { } url ? new ProductImageDto { ImageUrl = url } : NotFound();
        }
        catch (ProductImageException ex)
        {
            return Refused(ex.Code, ex.Message);
        }
    }

    /// <summary>Removes the product's picture (the key goes back to its lettered tile).</summary>
    [HttpDelete("{id:int}/image")]
    [RequireAnyPermission(PermissionHelper.Permissions.Products_Create, PermissionHelper.Permissions.Products_Edit)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "removeProductImage")]
    public async Task<IActionResult> Remove(int id) => await _images.RemoveAsync(id) ? NoContent() : NotFound();

    /// <summary>Whether background removal is ready on this computer, and the progress of its one-time download.</summary>
    [HttpGet("background-removal")]
    [RequireAnyPermission(PermissionHelper.Permissions.Products_Create, PermissionHelper.Permissions.Products_Edit)]
    [ProducesResponseType<BackgroundRemovalStatusDto>(StatusCodes.Status200OK)]
    [SwaggerOperation(OperationId = "getBackgroundRemovalStatus")]
    public BackgroundRemovalStatusDto BackgroundRemovalStatus() => ToDto(_cutouts.Status());

    /// <summary>Starts the one-time model download (no-op when it is ready or already downloading); poll the status for progress.</summary>
    [HttpPost("background-removal/prepare")]
    [RequireAnyPermission(PermissionHelper.Permissions.Products_Create, PermissionHelper.Permissions.Products_Edit)]
    [ProducesResponseType<BackgroundRemovalStatusDto>(StatusCodes.Status200OK)]
    [SwaggerOperation(OperationId = "prepareBackgroundRemoval")]
    public BackgroundRemovalStatusDto PrepareBackgroundRemoval()
    {
        _cutouts.Prepare();
        return ToDto(_cutouts.Status());
    }

    /// <summary>
    /// The product cut out of a photo (multipart: <c>file</c>), as a PNG with transparency at up to 1600 px. Nothing is saved: the owner
    /// looks at the result and sets it as the picture if it is right. The <c>X-Cutout-Warning</c> header says when the result looks doubtful:
    /// <c>little_kept</c>, <c>nothing_removed</c> or <c>middle_removed</c>.
    /// </summary>
    /// <remarks>Refusals: 409 <c>model_missing</c> (download it first); 400 <c>file_type_not_allowed</c>, <c>file_unreadable</c>, <c>file_too_big</c>.</remarks>
    [HttpPost("background-removal")]
    [RequireAnyPermission(PermissionHelper.Permissions.Products_Create, PermissionHelper.Permissions.Products_Edit)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(ProductImageService.MaxBytes + 64 * 1024)]
    [Produces("image/png", "application/json")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK, "image/png")]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status409Conflict, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "removeBackground")]
    public async Task<IActionResult> RemoveBackground([FromForm] ProductImageForm form, CancellationToken cancellationToken)
    {
        if (form.File is not { } file) return ValidationFailure("file", "Choose a picture.");
        if (file.Length > ProductImageService.MaxBytes) return Refused("file_too_big", "The picture is bigger than 8 MB.");

        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, cancellationToken);
        var bytes = buffer.ToArray();
        if (ProductImageService.Sniff(bytes) is null) return Refused("file_type_not_allowed", "Only JPEG, PNG and WebP pictures can be used.");

        try
        {
            var cut = await _cutouts.RemoveAsync(bytes, cancellationToken);
            if (cut.Warning is not null) Response.Headers["X-Cutout-Warning"] = cut.Warning;
            Response.Headers.CacheControl = "no-store";
            return File(cut.Png, "image/png");
        }
        catch (BackgroundRemovalException ex) when (ex.Code == "model_missing")
        {
            return Failure(StatusCodes.Status409Conflict, ex.Code, ex.Message);
        }
        catch (BackgroundRemovalException ex)
        {
            return Refused(ex.Code, ex.Message);
        }
    }

    private static BackgroundRemovalStatusDto ToDto(BackgroundModelStatus s) => new()
    {
        State = s.State,
        DownloadedBytes = s.DownloadedBytes,
        TotalBytes = s.TotalBytes,
        Error = s.Error,
        ModelFolder = s.ModelFolder,
    };

    private ObjectResult Refused(string code, string message) => Failure(StatusCodes.Status400BadRequest, code, message);
}
