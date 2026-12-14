using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Application.Services.Books;

/// <summary>Which years' books are closed (and not reopened). A document dated in one is posted on the first open day instead.</summary>
public static class BooksLock
{
    public static async Task<HashSet<int>> ClosedYearsAsync(ErpDbContext db)
        => (await db.FinancialYears.AsNoTracking().Where(y => y.ReopenedAt == null).Select(y => y.Year).ToListAsync()).ToHashSet();
}
