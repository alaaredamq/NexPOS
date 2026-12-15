using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Data;

/// <summary>
/// The branch code (<c>B2</c>, <c>B3</c>...) a shop PC puts in front of its receipt and invoice numbers, so two branches of one company
/// never issue the same number (<c>B2-INV-2026-000001</c>). The first branch has none and keeps its numbers as they are. Coduo Cloud gives
/// it on the branch's regular check-in (it numbers a client's branches); it is kept in the shop's own database so it survives a restart
/// and an offline day, and it never changes for a branch.
/// </summary>
public static partial class BranchCode
{
    /// <summary>The <see cref="Core.Entities.Configuration.AppSetting"/> row that holds it.</summary>
    public const string SettingName = "BranchCode";

    [GeneratedRegex("^B[0-9]{1,4}$")]
    private static partial Regex Shape();

    /// <summary>The code if it has the expected shape (B and a number); anything else is treated as none.</summary>
    public static string? Clean(string? code)
    {
        var trimmed = code?.Trim().ToUpperInvariant();
        return trimmed is not null && Shape().IsMatch(trimmed) ? trimmed : null;
    }

    /// <summary>What a number starts with: <c>"B2-"</c>, or nothing for the first branch.</summary>
    public static string Prefix(string? code) => Clean(code) is { } c ? c + "-" : "";

    public static async Task<string?> ReadAsync(ErpDbContext db)
        => Clean(await db.AppSettings.AsNoTracking().Where(s => s.Name == SettingName).Select(s => s.Value).FirstOrDefaultAsync());

    /// <summary>
    /// Keeps the code the cloud gave. A missing or malformed one changes nothing: a branch that once had a code keeps it, so its numbers
    /// never collide with an earlier series. Returns whether the stored code changed.
    /// </summary>
    public static bool Save(SqliteConnection connection, string? code)
    {
        if (Clean(code) is not { } clean) return false;
        using var read = connection.CreateCommand();
        read.CommandText = "SELECT Value FROM AppSettings WHERE Name = $n LIMIT 1";
        read.Parameters.AddWithValue("$n", SettingName);
        var current = read.ExecuteScalar() as string;
        if (current == clean) return false;

        using var write = connection.CreateCommand();
        write.CommandText = current is null
            ? "INSERT INTO AppSettings (Name, Value, Description, Type) VALUES ($n, $v, 'The branch code in receipt and invoice numbers, from Coduo Cloud', 'string')"
            : "UPDATE AppSettings SET Value = $v WHERE Name = $n";
        write.Parameters.AddWithValue("$n", SettingName);
        write.Parameters.AddWithValue("$v", clean);
        write.ExecuteNonQuery();
        return true;
    }
}
