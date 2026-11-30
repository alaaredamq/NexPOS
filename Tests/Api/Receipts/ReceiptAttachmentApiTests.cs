using System.Net;
using System.Net.Http.Headers;
using Tests.Api.Infrastructure;
using Xunit;
using static Tests.Api.Pos.PosTestKit;

namespace Tests.Api.Receipts;

/// <summary>
/// Files kept with a receipt (the signed paper): added as multipart, recognised by their bytes (a renamed .exe is not a picture), listed,
/// read back byte for byte, and removed. Only pictures and PDFs, 5 MB at most.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class ReceiptAttachmentApiTests
{
    private const int Usd = 1, Cash = 1, Product = 46;

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52, 1, 2, 3];
    private static readonly byte[] Pdf = "%PDF-1.4\n%test\n"u8.ToArray();

    private readonly ApiFactory _factory;

    public ReceiptAttachmentApiTests(ApiFactory factory) => _factory = factory;

    private async Task<(HttpClient Admin, int ReceiptId)> SaleAsync()
    {
        var host = Selling(_factory);
        var (till, _) = await Cashier(host);
        var (admin, _) = await SignedIn(host, ApiFactory.AdminUser, ApiFactory.AdminPin);
        var cart = Cart(Usd, [Line(Product)]);
        var total = (await Price(till, cart)).GetProperty("total").GetDecimal();
        var sold = await till.SendAsync(Json(HttpMethod.Post, "/api/v1/pos/sales/checkout", Checkout(cart, total, Cash, allowInsufficientStock: true)));
        Assert.True(sold.StatusCode == HttpStatusCode.OK, await sold.Content.ReadAsStringAsync());
        return (admin, (await Body(sold)).GetProperty("receiptId").GetInt32());
    }

    private static Task<HttpResponseMessage> Upload(HttpClient client, int receiptId, byte[] bytes, string fileName, string? note = null)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", fileName);
        if (note is not null) form.Add(new StringContent(note), "note");
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/receipts/{receiptId}/attachments") { Content = form };
        request.Headers.Add("X-NexPOS-Client", "web");
        return client.SendAsync(request);
    }

    [Fact]
    public async Task A_picture_and_a_pdf_are_kept_listed_read_back_and_removed()
    {
        var (admin, receiptId) = await SaleAsync();

        var picture = await Upload(admin, receiptId, Png, @"C:\scans\signed.png", "Signed by Elias");
        Assert.Equal(HttpStatusCode.Created, picture.StatusCode);
        var pictureBody = await Body(picture);
        Assert.Equal("signed.png", pictureBody.GetProperty("fileName").GetString()); // no folder from the client's disk
        Assert.Equal("image/png", pictureBody.GetProperty("contentType").GetString());
        Assert.Equal("Signed by Elias", pictureBody.GetProperty("note").GetString());

        var pdf = await Upload(admin, receiptId, Pdf, "paper.jpg"); // the name says jpg, the bytes say PDF
        Assert.Equal(HttpStatusCode.Created, pdf.StatusCode);
        Assert.Equal("paper.pdf", (await Body(pdf)).GetProperty("fileName").GetString());

        var listResponse = await admin.GetAsync($"/api/v1/receipts/{receiptId}/attachments");
        var list = await Body(listResponse);
        Assert.True(list.ValueKind == System.Text.Json.JsonValueKind.Array, list.ToString());
        Assert.Equal(2, list.GetArrayLength());

        var url = pictureBody.GetProperty("url").GetString()!;
        var read = await admin.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal("image/png", read.Content.Headers.ContentType?.MediaType);
        Assert.Equal(Png, await read.Content.ReadAsByteArrayAsync());

        Assert.Equal(HttpStatusCode.NoContent, (await admin.SendAsync(Json(HttpMethod.Delete, url))).StatusCode);
        Assert.Equal(1, (await Body(await admin.GetAsync($"/api/v1/receipts/{receiptId}/attachments"))).GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Only_pictures_and_pdfs_up_to_5_mb_are_taken()
    {
        var (admin, receiptId) = await SaleAsync();

        await AssertProblem(await Upload(admin, receiptId, "MZ fake program"u8.ToArray(), "photo.png"), HttpStatusCode.BadRequest, "file_type_not_allowed");
        var big = new byte[5 * 1024 * 1024 + 1];
        Png.CopyTo(big, 0);
        await AssertProblem(await Upload(admin, receiptId, big, "huge.png"), HttpStatusCode.BadRequest, "file_too_big");
        Assert.Equal(HttpStatusCode.NotFound, (await Upload(admin, 999999, Png, "x.png")).StatusCode);
        Assert.Equal(0, (await Body(await admin.GetAsync($"/api/v1/receipts/{receiptId}/attachments"))).GetArrayLength());
    }

    [Fact]
    public async Task Files_follow_the_receipts_permissions()
    {
        var (admin, receiptId) = await SaleAsync();
        var (till, _) = await Cashier(Selling(_factory)); // the shipped Cashier role cannot open receipts (no Sales.View)

        var added = await Upload(admin, receiptId, Pdf, "signed.pdf");
        Assert.Equal(HttpStatusCode.Created, added.StatusCode);
        var url = (await Body(added)).GetProperty("url").GetString()!;
        Assert.Equal(HttpStatusCode.Forbidden, (await Upload(till, receiptId, Pdf, "other.pdf")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await till.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await till.SendAsync(Json(HttpMethod.Delete, url))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.SendAsync(Json(HttpMethod.Delete, url))).StatusCode);
    }
}
