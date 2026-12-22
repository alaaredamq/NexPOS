using Cloud.Data;
using Cloud.Services;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Sync;

namespace Cloud.Api;

/// <summary>
/// What the owner's phone reads: the cloud copy of the shop, as of the last sync. Every answer says how fresh it is
/// (<c>asOfUtc</c>), because a shop PC that is switched off leaves the copy behind and an old figure must not look current.
/// </summary>
internal static class OwnerReadEndpoints
{
    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/lookups", Lookups);
        group.MapGet("/rows", Rows);
        group.MapPost("/read", ReadMany);
        group.MapGet("/row-ids", RowIds);
    }

    /// <summary>Signs the caller in and checks the shop and the plan. Either the principal to serve, or the refusal to send.</summary>
    private static async Task<(OwnerPrincipal? Who, IResult? Refusal)> GateAsync(HttpContext http, ControlDbContext db, TimeProvider time)
    {
        var who = await OwnerAuth.AuthenticateAsync(http, db, time);
        if (who is null)
            return (null, Results.Json(new SyncError(SyncErrorCodes.Unauthorized, "Please sign in again."), SyncWire.Json, statusCode: StatusCodes.Status401Unauthorized));
        if (who.Site is null) return (null, OwnerAuth.NoBranch(who));

        // Reading follows the plan too: once it has lapsed for good the copy is no longer kept up to date.
        if (who.State is SubscriptionState.Expired or SubscriptionState.Suspended or SubscriptionState.None)
            return (null, Results.Json(new SyncError(SyncErrorCodes.SubscriptionInactive, "The online plan is not active. Contact your provider."),
                SyncWire.Json, statusCode: StatusCodes.Status402PaymentRequired));

        return (who, null);
    }

    /// <summary>Signs the caller in, opens their shop's copy, runs <paramref name="read"/>, and wraps the answer with its age.</summary>
    private static async Task<IResult> ReadShopAsync(
        HttpContext http, ControlDbContext db, TimeProvider time, MirrorReader reader,
        Func<ErpDbContext, Task<object>> read)
    {
        var (who, refusal) = await GateAsync(http, db, time);
        if (refusal is not null) return refusal;

        // These server-side reads (only possible for a shop that is not encrypted) are not split per table, so they are for full logins only.
        if (who!.User.Can != OwnerPermissions.All) return NotAllowed();

        // An end-to-end encrypted copy cannot be read here, by design. Saying so beats answering with empty lists.
        if (reader.HasEncryptedRows(who!.Site!.Id))
            return Results.Json(new SyncError("encrypted_copy", "This shop's data is end-to-end encrypted; the app must read it with the shop's key."),
                SyncWire.Json, statusCode: StatusCodes.Status409Conflict);

        await using var context = reader.Open(who.Site.Id);
        var data = await read(context);
        return Results.Json(new { asOfUtc = AsUtc(who.Site.LastSyncAt), data }, SyncWire.Json);
    }

    // ---- the encrypted copy: ciphertext out, decrypted on the phone with the shop's key ----

    private const int MaxRowsPerPage = 1000;

    /// <summary>
    /// One page of a table's encrypted rows after a cursor. The server only ever hands back what it was given; the phone holds the key.
    /// <c>nextCursor</c> is opaque: send it back as <c>cursor</c> to continue. <c>hasMore</c> says whether another page exists.
    /// </summary>
    private static async Task<IResult> Rows(HttpContext http, ControlDbContext db, TimeProvider time, MirrorStore mirrors,
        string? table, string? cursor, int? limit, bool? newest, long? before)
    {
        var (who, refusal) = await GateAsync(http, db, time);
        if (refusal is not null) return refusal;
        if (string.IsNullOrWhiteSpace(table) || table.Length > 100)
            return Results.Json(new SyncError("bad_request", "Say which table to read."), SyncWire.Json, statusCode: StatusCodes.Status400BadRequest);
        if (!OwnerRoles.MayRead(who!.User.Can, table)) return NotAllowed();
        if (!TryParseCursor(cursor, out _, out _)) return BadCursor();

        using var copy = mirrors.OpenCopy(who.Site!.Id);
        if (newest == true)
        {
            var (rows, more, nextBefore, changes) = NewestPage(copy, table, before, limit ?? 100);
            return Results.Json(new
            {
                asOfUtc = AsUtc(who.Site.LastSyncAt),
                shopPlan = who.Site.ShopPlan,
                rows,
                hasMore = more,
                nextBefore,
                changesCursor = changes,
            }, SyncWire.Json);
        }

        var page = ChangesPage(copy, table, cursor, limit ?? 500);
        return Results.Json(new
        {
            asOfUtc = AsUtc(who.Site.LastSyncAt),
            // Basic or Pro (null until the shop PC reports it): the phone hides what the plan does not include.
            shopPlan = who.Site.ShopPlan,
            rows = page.Rows,
            nextCursor = page.NextCursor,
            hasMore = page.HasMore,
        }, SyncWire.Json);
    }

    private sealed record RowView(long Id, string Payload);

    /// <summary>A page of what arrived or changed after <paramref name="cursor"/> (already checked), oldest arrival first.</summary>
    private static (List<RowView> Rows, bool HasMore, string? NextCursor) ChangesPage(MirrorStore.EncryptedCopy copy, string table, string? cursor, int limit)
    {
        TryParseCursor(cursor, out var afterUpdatedAt, out var afterId);
        var take = Math.Clamp(limit, 1, MaxRowsPerPage);
        // One extra row tells us whether there is another page without a second query.
        var found = copy.After(table, afterUpdatedAt, afterId, take + 1);
        var page = found.Take(take).ToList();
        return (View(page), found.Count > take, page.Count == 0 ? cursor : FormatCursor(page[^1]));
    }

    /// <summary>
    /// <c>?newest=true</c>: one page of a table's rows, highest row id first, below <c>before</c>. This is how the owner site reads a
    /// table that only grows (receipts and their lines): a page at a time, newest first, instead of the shop's whole history on every visit.
    /// The first page (no <c>before</c>) also carries <c>changesCursor</c>: the ordinary <c>cursor</c> to ask later for what arrived or
    /// changed since (a new receipt, a void), so a refresh does not start over.
    /// </summary>
    private static (List<RowView> Rows, bool HasMore, long? NextBefore, string? ChangesCursor) NewestPage(MirrorStore.EncryptedCopy copy, string table, long? before, int limit)
    {
        var take = Math.Clamp(limit, 1, MaxRowsPerPage);
        var found = copy.Newest(table, before, take + 1);
        var page = found.Take(take).ToList();
        var last = before is null ? copy.LastArrival(table) : null;
        return (View(page), found.Count > take, page.Count == 0 ? before : page[^1].Id, last is null ? null : FormatCursor(last));
    }

    private static List<RowView> View(List<MirrorStore.EncryptedRow> rows) => rows.Select(r => new RowView(r.Id, r.Payload)).ToList();

    // ---- many tables in one trip ----

    private const int MaxReads = 40;
    /// <summary>Once an answer holds this many rows the reads left in it come back <c>skipped</c>: ask for them again.</summary>
    private const int MaxRowsPerAnswer = 6000;

    /// <summary>
    /// One thing to read. <c>Newest</c>/<c>Before</c>, <c>Cursor</c> and <c>Limit</c> are as in <see cref="Rows"/>. <c>Count</c> also returns
    /// how many rows the table has (from row id <c>CountFrom</c> up), which tells a browser that keeps a copy whether the shop deleted
    /// some; <c>Ids</c> returns every row id instead of rows, to find out which.
    /// </summary>
    public sealed record ReadItem(string? Table, string? Cursor = null, bool Newest = false, long? Before = null, int? Limit = null,
        bool Count = false, long? CountFrom = null, bool Ids = false);

    public sealed record ReadRequest(IReadOnlyList<ReadItem>? Reads);

    /// <summary>
    /// Everything the owner site needs in one trip: <c>me</c> (the same as GET /me) and one result per read, in the order asked, all from one
    /// snapshot. Asking table by table costs a trip to the cloud each, and on a phone the trips are what one waits for. A table this login
    /// may not read is <c>denied</c> in its own result instead of failing the rest.
    /// </summary>
    private static async Task<IResult> ReadMany(ReadRequest request, HttpContext http, ControlDbContext db, TimeProvider time, MirrorStore mirrors)
    {
        var (who, refusal) = await GateAsync(http, db, time);
        if (refusal is not null) return refusal;
        var reads = request?.Reads ?? [];
        if (reads.Count > MaxReads || reads.Any(r => r is null || string.IsNullOrWhiteSpace(r.Table) || r.Table.Length > 100))
            return Results.Json(new SyncError("bad_request", $"Say which tables to read, at most {MaxReads} at a time."), SyncWire.Json, statusCode: StatusCodes.Status400BadRequest);
        if (reads.Any(r => !TryParseCursor(r.Cursor, out _, out _))) return BadCursor();

        using var copy = mirrors.OpenCopy(who!.Site!.Id);
        var sent = 0;
        var results = new List<object>(reads.Count);
        foreach (var read in reads)
        {
            var table = read.Table!;
            if (!OwnerRoles.MayRead(who.User.Can, table)) { results.Add(new { table, denied = true }); continue; }
            if (read.Ids) { results.Add(new { table, ids = copy.Ids(table) }); continue; }
            if (sent >= MaxRowsPerAnswer) { results.Add(new { table, skipped = true }); continue; }

            long? count = read.Count ? copy.Count(table, read.CountFrom) : null;
            if (read.Newest)
            {
                var (rows, hasMore, nextBefore, changesCursor) = NewestPage(copy, table, read.Before, read.Limit ?? 100);
                sent += rows.Count;
                results.Add(new { table, rows, hasMore, nextBefore, changesCursor, count });
            }
            else
            {
                var (rows, hasMore, nextCursor) = ChangesPage(copy, table, read.Cursor, read.Limit ?? 500);
                sent += rows.Count;
                results.Add(new { table, rows, hasMore, nextCursor, count });
            }
        }
        return Results.Json(new { asOfUtc = AsUtc(who.Site.LastSyncAt), me = OwnerEndpoints.MeView(who), results }, SyncWire.Json);
    }

    private static IResult BadCursor()
        => Results.Json(new SyncError("bad_request", "That cursor is not one the cloud gave out."), SyncWire.Json, statusCode: StatusCodes.Status400BadRequest);

    /// <summary>Every row id the cloud holds for a table, so the phone can forget rows the shop deleted.</summary>
    private static async Task<IResult> RowIds(HttpContext http, ControlDbContext db, TimeProvider time, MirrorStore mirrors, string? table)
    {
        var (who, refusal) = await GateAsync(http, db, time);
        if (refusal is not null) return refusal;
        if (string.IsNullOrWhiteSpace(table) || table.Length > 100)
            return Results.Json(new SyncError("bad_request", "Say which table to read."), SyncWire.Json, statusCode: StatusCodes.Status400BadRequest);
        if (!OwnerRoles.MayRead(who!.User.Can, table)) return NotAllowed();

        return Results.Json(new { asOfUtc = AsUtc(who!.Site!.LastSyncAt), ids = mirrors.EncryptedRowIds(who.Site.Id, table) }, SyncWire.Json);
    }

    /// <summary>This login is not allowed to read that table. The phone skips it and hides the screens that need it.</summary>
    private static IResult NotAllowed()
        => Results.Json(new SyncError("forbidden", "This login is not allowed to see that."), SyncWire.Json, statusCode: StatusCodes.Status403Forbidden);

    private static string FormatCursor(MirrorStore.EncryptedRow row) => $"{row.UpdatedAt}|{row.Id}";

    private static bool TryParseCursor(string? cursor, out string? updatedAt, out long id)
    {
        updatedAt = null;
        id = 0;
        if (string.IsNullOrEmpty(cursor)) return true;
        var cut = cursor.LastIndexOf('|');
        if (cut <= 0 || !long.TryParse(cursor[(cut + 1)..], out id)) return false;
        updatedAt = cursor[..cut];
        return true;
    }

    private static DateTime? AsUtc(DateTime? value) => value is null ? null : DateTime.SpecifyKind(value.Value, DateTimeKind.Utc);

    private static Task<IResult> Lookups(HttpContext http, ControlDbContext db, TimeProvider time, MirrorReader reader)
        => ReadShopAsync(http, db, time, reader, async context =>
        {
            var categories = await context.ProductCategories.Where(c => c.IsActive).OrderBy(c => c.Name)
                .Select(c => new { id = c.Id, name = c.Name }).ToListAsync();
            var suppliers = await context.Suppliers.Where(s => s.IsActive).OrderBy(s => s.OrderNumber == null).ThenBy(s => s.OrderNumber).ThenBy(s => s.Name)
                .Select(s => new { id = s.Id, name = s.Name }).ToListAsync();
            var currencies = await context.Currencies.Where(c => c.IsActive).OrderByDescending(c => c.IsDefault).ThenBy(c => c.Name)
                .Select(c => new { id = c.Id, code = c.Code, notation = c.Notation, isDefault = c.IsDefault }).ToListAsync();

            return (object)new
            {
                categories,
                suppliers,
                currencies,
                defaultCurrencyId = currencies.FirstOrDefault(c => c.isDefault)?.id,
            };
        });
}
