using System.Net;
using Application.IServices.Licensing;

namespace Web.ShopNetwork;

/// <summary>The extra PC behind a request, put there by <see cref="ShopNetworkGate"/>; nobody else may set it.</summary>
public sealed class CurrentPc(IHttpContextAccessor accessor) : ICurrentPc
{
    private static readonly object Key = new();

    private sealed record Pc(int Id, string Name);

    public int? Id => Of(accessor.HttpContext)?.Id;
    public string? Name => Of(accessor.HttpContext)?.Name;

    public static void Set(HttpContext context, int id, string name) => context.Items[Key] = new Pc(id, name);

    public static string? NameOf(HttpContext context) => Of(context)?.Name;

    private static Pc? Of(HttpContext? context) => context?.Items[Key] as Pc;

    /// <summary>
    /// True for requests from this PC itself. Only the socket address counts, never <c>X-Forwarded-For</c>, which any PC could forge
    /// (so a reverse proxy on this PC would make every request look local: do not put one in front). A missing address (the in-process
    /// test host) cannot come from the network, so it is local too.
    /// </summary>
    public static bool IsMainPc(HttpContext context)
    {
        var ip = context.Connection.RemoteIpAddress;
        return ip is null || IPAddress.IsLoopback(ip);
    }
}
