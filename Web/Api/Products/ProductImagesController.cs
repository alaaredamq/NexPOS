using Application.Services.Products;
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

    public ProductImagesController(IProductImageService images) => _images = images;

    /// <summary>The picture itself. Any signed-in user may read it (cashiers see it on the till's keys).</summary>
    /// <remarks>The address carries a version (<c>?v=</c>) that changes with every new picture, so it is cached for a year.</remarks>
    [HttpGet("{id:int}/image")]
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

    private ObjectResult Refused(string code, string message) => Failure(StatusCodes.Status400BadRequest, code, message);
}
