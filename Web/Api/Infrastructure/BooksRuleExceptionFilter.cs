using System.Globalization;
using Application.Services.Sales;
using Application.Services.Vat;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Web.Api.Infrastructure;

/// <summary>
/// For every API controller: a change that would touch a filed VAT period (<see cref="FiledPeriodException"/>, thrown deep in a void,
/// a purchase or an expense) and a broken rule of a return (<see cref="CreditNoteRuleException"/>, also thrown by the void of a sale that
/// has returns) become problem JSON in the language of the request, wherever they come from.
/// </summary>
public sealed class BooksRuleExceptionFilter : IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        var http = context.HttpContext;
        if (!http.Request.Path.StartsWithSegments("/api")) return;

        (int Status, string Code, string Message)? answer = context.Exception switch
        {
            FiledPeriodException filed => (StatusCodes.Status409Conflict, FiledPeriodException.Code,
                string.Format(CultureInfo.CurrentCulture, ApiProblem.Localize(http, "Vat_PeriodFiled"), filed.FiledThrough.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))),
            CreditNoteRuleException rule => (StatusOf(rule.Code), rule.Code, ApiProblem.Localize(http, "Return_" + rule.Code)),
            Application.IServices.Finance.VoucherRuleException voucher => (VoucherStatus(voucher.Code), voucher.Code, ApiProblem.Localize(http, "Voucher_" + voucher.Code)),
            _ => null,
        };
        if (answer is not { } a) return;

        var problem = ApiProblem.Create(http, a.Status, a.Code, a.Message);
        problem.Extensions["code"] = a.Code;
        context.Result = new ObjectResult(problem) { StatusCode = a.Status, ContentTypes = { ApiProblem.ContentType } };
        context.ExceptionHandled = true;
    }

    private static int StatusOf(string code) => code switch
    {
        CreditNoteRuleException.ReceiptNotFound => StatusCodes.Status404NotFound,
        CreditNoteRuleException.ReceiptVoid or CreditNoteRuleException.DrawerNotOpen or CreditNoteRuleException.NoWhishWallet
            or CreditNoteRuleException.HasReturns or CreditNoteRuleException.TooMany => StatusCodes.Status409Conflict,
        _ => StatusCodes.Status400BadRequest,
    };

    private static int VoucherStatus(string code) => code switch
    {
        Application.IServices.Finance.VoucherRuleException.AccountNotFound => StatusCodes.Status404NotFound,
        Application.IServices.Finance.VoucherRuleException.DrawerNotOpen or Application.IServices.Finance.VoucherRuleException.NoWhishWallet
            or Application.IServices.Finance.VoucherRuleException.AlreadyCancelled => StatusCodes.Status409Conflict,
        _ => StatusCodes.Status400BadRequest,
    };
}
