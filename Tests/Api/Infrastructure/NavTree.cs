using System.Text.Json;

namespace Tests.Api.Infrastructure;

/// <summary>Reads the session's menu tree (pages and groups, up to three levels) in tests.</summary>
internal static class NavTree
{
    /// <summary>Every page of the session's menu (the <c>item</c> of each page entry, at any depth), in menu order.</summary>
    public static List<JsonElement> Pages(JsonElement session)
    {
        var pages = new List<JsonElement>();
        void Walk(JsonElement nodes)
        {
            foreach (var node in nodes.EnumerateArray())
            {
                if (node.TryGetProperty("item", out var item) && item.ValueKind == JsonValueKind.Object) pages.Add(item);
                else Walk(node.GetProperty("children"));
            }
        }
        Walk(session.GetProperty("nav"));
        return pages;
    }
}
