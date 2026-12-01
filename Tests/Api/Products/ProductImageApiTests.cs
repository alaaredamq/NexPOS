using System.Net;
using System.Net.Http.Headers;
using SkiaSharp;
using Tests.Api.Infrastructure;
using Xunit;
using static Tests.Api.Pos.PosTestKit;

namespace Tests.Api.Products;

/// <summary>
/// A product's picture: uploaded as multipart, recognised by its bytes, shrunk to a WebP of at most 640 px, served to any signed-in user
/// (the cashier sees it on the till's keys), carried on the product and POS payloads as <c>imageUrl</c>, and removed again.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class ProductImageApiTests
{
    private const int Product = 47;

    private readonly ApiFactory _factory;

    public ProductImageApiTests(ApiFactory factory) => _factory = factory;

    private static byte[] Png(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap)) canvas.Clear(SKColors.Coral);
        using var image = SKImage.FromBitmap(bitmap);
        return image.Encode(SKEncodedImageFormat.Png, 100).ToArray();
    }

    private static Task<HttpResponseMessage> Upload(HttpClient client, int productId, byte[] bytes)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", "photo.png");
        var request = new HttpRequestMessage(HttpMethod.Put, $"/api/v1/products/{productId}/image") { Content = form };
        request.Headers.Add("X-NexPOS-Client", "web");
        return client.SendAsync(request);
    }

    [Fact]
    public async Task A_picture_is_shrunk_served_to_the_till_and_removed()
    {
        var host = Selling(_factory);
        var (admin, _) = await SignedIn(host, ApiFactory.AdminUser, ApiFactory.AdminPin);
        var (till, _) = await Cashier(host);

        var set = await Upload(admin, Product, Png(1600, 1000));
        Assert.True(set.StatusCode == HttpStatusCode.OK, await set.Content.ReadAsStringAsync());
        var url = (await Body(set)).GetProperty("imageUrl").GetString()!;
        Assert.StartsWith($"/api/v1/products/{Product}/image?v=", url);

        Assert.Equal(url, (await Body(await admin.GetAsync($"/api/v1/products/{Product}"))).GetProperty("imageUrl").GetString());

        // The cashier reads it, shrunk and as WebP, cached for good (the address changes with the picture).
        var read = await till.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal("image/webp", read.Content.Headers.ContentType?.MediaType);
        Assert.Contains("immutable", read.Headers.CacheControl?.ToString());
        using (var codec = SKCodec.Create(new MemoryStream(await read.Content.ReadAsByteArrayAsync())))
        {
            Assert.Equal(640, codec.Info.Width);
            Assert.Equal(400, codec.Info.Height);
        }

        // The till's payload carries it (after the product cache was refreshed by the change).
        Assert.Equal(url, (await Body(await till.GetAsync($"/api/v1/pos/products/{Product}"))).GetProperty("imageUrl").GetString());

        // A new picture gets a new address.
        var again = await Body(await Upload(admin, Product, Png(300, 300)));
        Assert.NotEqual(url, again.GetProperty("imageUrl").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await admin.SendAsync(Json(HttpMethod.Delete, $"/api/v1/products/{Product}/image"))).StatusCode);
        Assert.Equal(System.Text.Json.JsonValueKind.Null,
            (await Body(await admin.GetAsync($"/api/v1/products/{Product}"))).GetProperty("imageUrl").ValueKind);
        Assert.Equal(HttpStatusCode.NotFound, (await till.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Only_real_pictures_are_taken_and_the_cashier_cannot_change_them()
    {
        var host = Selling(_factory);
        var (admin, _) = await SignedIn(host, ApiFactory.AdminUser, ApiFactory.AdminPin);
        var (till, _) = await Cashier(host);

        await AssertProblem(await Upload(admin, Product, "MZ fake program"u8.ToArray()), HttpStatusCode.BadRequest, "file_type_not_allowed");
        await AssertProblem(await Upload(admin, Product, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3]), HttpStatusCode.BadRequest, "file_unreadable");
        Assert.Equal(HttpStatusCode.NotFound, (await Upload(admin, 999999, Png(10, 10))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Upload(till, Product, Png(10, 10))).StatusCode);
    }
}
