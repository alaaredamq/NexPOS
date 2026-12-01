using Microsoft.AspNetCore.Mvc;
using Swashbuckle.AspNetCore.Annotations;
using Web.Api.Infrastructure;
using Web.Attributes;

namespace Web.Api.Pos;

/// <summary>
/// Proforma invoices from the till: the cart priced exactly as checkout would price it, on paper for the customer before they buy. Nothing is
/// saved and no stock or money moves. Same refusals as <c>pos/price</c> (unknown product, price below cost ...), plus 400 for an empty cart and
/// 409 <c>customer_not_found</c>.
/// </summary>
[Route("api/v1/pos/proforma")]
public sealed class PosProformaController : PosControllerBase
{
    private readonly IPosProformaService _proforma;

    public PosProformaController(IPosProformaService proforma) => _proforma = proforma;

    /// <summary>Prints the proforma on the receipt printer. <c>printed: false</c> when the printer is unavailable.</summary>
    [HttpPost("print")]
    [AnySignedInUser]
    [ProducesResponseType<PosProformaPrintResultDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status409Conflict, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "printProforma")]
    public async Task<PosProformaPrintResultDto> Print(PosProformaRequest request) => await _proforma.PrintAsync(request);

    /// <summary>The proforma as an A4 PDF (a POST: the cart is the body).</summary>
    [HttpPost("pdf")]
    [AnySignedInUser]
    [Produces("application/pdf", "application/json")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK, "application/pdf")]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status409Conflict, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "downloadProformaPdf")]
    public async Task<IActionResult> Pdf(PosProformaRequest request)
    {
        var (pdf, fileName) = await _proforma.PdfAsync(request);
        return File(pdf, "application/pdf", fileName);
    }
}
