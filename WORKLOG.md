# ERP / POS — Work Log

Single source of truth for ongoing work across sessions. Supersedes the old scattered
status files (`ALL_FIXES_COMPLETE.md`, `APPLY_THREE_FIXES.md`, etc. — deleted).

**How to use:** at the start of a session, read "Open Questions" and "Backlog".
At the end of a session, add a dated entry to "Session Log" and tick off backlog items.
Keep this file as the *only* status doc — don't create new ones.

---

## Project Snapshot

| | |
|---|---|
| Stack | .NET 9, ASP.NET MVC + Razor, EF Core 9, SQL Server, Electron wrapper |
| Architecture | Clean-ish: `Core` (entities/interfaces) → `Application` (services/DTOs) → `Infrastructure` (EF/repos) → `Web` (MVC) |
| Front-end | Razor + jQuery + Bootstrap + DataTables + Select2 + SweetAlert2. **No build step.** |
| Localization | English + Arabic (RTL) via `.resx`, ~60 view-level resource pairs |
| Deployment | Electron spawns `Web.exe`, serves on `http://localhost:5000` |
| Tests | `Tests/` (xUnit + Moq + SQLite in-memory) — 8 tests covering S2 repricing, S5 stock deduction, cash-drawer reconciliation (see A9) + 82 licensing tests (see L1 in the Session Log). |
| Scale assumption | Single store. **Tills per store: UNCONFIRMED — see Open Questions** |

---

## Open Questions (blockers)

| # | Question | Blocks | Status |
|---|---|---|---|
| Q1 | Do any clients run **more than one till against a shared database**? | Database choice (SQLite vs PostgreSQL) | **Answered: maybe — some clients may run multiple PCs against one shared DB.** Treat as "yes" for design purposes. Rules out plain SQLite (no real concurrent-writer story over a network share); F1 should target PostgreSQL, not SQLite, if pursued. Also means S6's checkout idempotency guard (in-process `ConcurrentDictionary`) is **not sufficient** for multi-till deployments and needs to move to the DB before this scenario is supported for real. |
| Q2 | PIN-only auth for all roles, or PIN for cashiers + password for SuperAdmin/settings/reports? | PIN auth design | **Answered: PIN for all roles**, including SuperAdmin/settings/reports. F2 should build one PIN-based login path, no separate password flow to maintain. |
| Q3 | Existing client installs with live data to migrate, or all deployments greenfield? | Migration strategy | **Answered: all test data, no live data to migrate.** No migration strategy needed for any schema/provider change (incl. F1's SQL Server → other-provider move) — safe to make breaking schema changes without a data-migration plan. |

---

## Backlog

Status key: `TODO` · `WIP` · `DONE` · `BLOCKED` · `WONTFIX`

### P0 — Security / data integrity (exploitable or corrupting today)

| ID | Item | Where | Status |
|---|---|---|---|
| S1 | ~~Passwords compared in plaintext.~~ `ValidatePasswordAsync` now calls `BCrypt.Net.BCrypt.Verify(password, user.PasswordHash)`. Verified the only account-creation path (`UserService.CreateAsync`, used by `UsersController`) already hashed with BCrypt, so no plaintext rows existed to migrate — the seeded admin (already BCrypt-hashed) can now log in. | `Application/Services/Users/UserService.cs:69-73` | DONE |
| S2 | ~~Client sets the price.~~ Root cause was `CartService.AddItemToCartAsync` persisting whatever `unitPrice` the caller passed. It now ignores that parameter and always reprices from `Product.SellingPrice` (a private `AddItemToCartWithTrustedPriceAsync` keeps `AddItemToCartWithCurrencyAsync`'s currency-converted price working). Fixes all three call sites that fed it client input: `POSCheckoutService`'s "Items" checkout path, `POSController.HoldCart`, and `CartsController.AddItem`. `POSCheckoutService` also now bounds `request.TotalAmount` to within the greater of $1 or 2% of the server-computed total and throws otherwise — the "editable total" is a rounding tolerance, not a client-set price. **Found and fixed in consolidated review:** `AddItemToCartWithCurrencyAsync`'s claim of "keeps the currency-converted price working" was wrong as originally written — it called the *public* `AddItemToCartAsync(cartId, productId, quantity, productPrice)`, which (correctly, per S2) ignores its `unitPrice` argument and re-derives from `Product.SellingPrice` itself, silently discarding the currency conversion. Confirmed via `git diff` that this method was untouched by the S2 change, so it's a real regression, not pre-existing — and confirmed it's a live call site (`CartsController`'s currency-aware add-to-cart action). Fixed by routing it through `AddItemToCartWithTrustedPriceAsync` directly instead. **Not done:** the adjustment audit trail is still the pre-existing prose-in-`DiscountCode` hack (A7); making it a real reportable column is separate scope. Also see A12 — an adjacent, pre-existing (not caused by S2) dead-code bug found during the same review pass. | `Application/Services/Inventory/CartService.cs`, `Application/Services/Sales/POSCheckoutService.cs` | DONE |
| S3 | ~~Unauthenticated cashier fallback~~ — `GetCurrentUserId()` now throws `UnauthorizedAccessException` instead of defaulting to user 1 when the claim is missing/unparseable (controller is already `[Authorize]`-protected, so this should never trigger in practice; failing loudly beats silent misattribution). | `Web/Controllers/POSController.cs:239-243` | DONE |
| S4 | ~~No database transactions anywhere.~~ `POSCheckoutService.ProcessCheckoutAsync` now wraps everything in `_dbContext.Database.BeginTransactionAsync()`, injecting `ErpDbContext` directly (confirmed `CartService`/`OrderService`/`ReceiptService`/`CashDrawerService`/`ProductRepository` all resolve the same scoped instance via DI — only `CacheService` uses `IDbContextFactory` for a separate context, and it's not in this call path). Commits right after the order/receipt/stock-deduction work, before the unrelated printer I/O; an unhandled exception anywhere in between rolls everything back via the transaction's dispose. Receipt-creation failure is still deliberately swallowed and doesn't roll back the sale (pre-existing behavior, kept intentionally — a POS shouldn't undo a completed, paid sale over a receipt hiccup). | `Application/Services/Sales/POSCheckoutService.cs` | DONE |
| S5 | ~~Stock can go negative / races.~~ Replaced the log-only check with `IProductRepository.TryDeductStockAsync`, a single atomic `UPDATE ... WHERE StockQuantity >= quantity` (via EF Core `ExecuteUpdateAsync`) — closes the race without needing a concurrency-token column/migration. `OrderService` now throws `InvalidOperationException` and aborts the order when it returns false. Now that S4 wraps checkout in a transaction, a multi-item cart that fails partway through is fully rolled back instead of partially deducting stock. | `Application/Services/Sales/OrderService.cs`, `Infrastructure/Repositories/Products/ProductRepository.cs` | DONE |
| S6 | ~~No checkout idempotency.~~ Added `ICheckoutIdempotencyGuard` (new `CheckoutIdempotencyGuard`, singleton — must outlive the scoped request it's protecting), an in-process atomic claim (`ConcurrentDictionary.AddOrUpdate`) keyed on `CartId` when one exists, or a content signature (`UserId`+`CustomerId`+`PaymentMethodId`+`TotalAmount`+sorted items) for the ad-hoc "Items" checkout path that has no cart to key off. A duplicate submission within a 30s window is rejected outright; the claim is released on failure so a genuine retry (e.g. after a declined payment) isn't blocked for the rest of the window, but stays claimed after success. **Caveat:** this is in-process/single-instance by design, matching the stated single-store/single-process deployment (Q1 unresolved) — it would need to move to the database (or a shared cache) if multiple app instances ever share one DB. | `Application/Services/Sales/POSCheckoutService.cs`, `Application/Services/Sales/CheckoutIdempotencyGuard.cs` | DONE |
| S7 | ~~JWT secret committed in appsettings.json + hardcoded fallback key in code.~~ Both `Program.cs`'s `AddJwtBearer` and `JwtService`'s constructor fell back to the same hardcoded string when `Jwt:SecretKey` was missing — and that exact string was *also* the value committed in `appsettings.json`, so the fallback was already public. Removed the value from `appsettings.json` (kept the key with a comment explaining where it must come from); both places now throw `InvalidOperationException` at startup if `Jwt:SecretKey` is missing or under 32 chars, instead of silently signing/validating with a known key. Set a freshly-generated random secret via `dotnet user-secrets` for this dev checkout (added `<UserSecretsId>` to `Web.csproj` via `dotnet user-secrets init`) so local `dotnet run` keeps working. **For the user:** the old secret is permanently compromised (git history) — never reuse it anywhere, including other environments. Production/Electron packaging needs its own independently-generated value via the `Jwt__SecretKey` environment variable (`openssl rand -base64 48` or equivalent) before shipping. **Also worth knowing:** grepped for consumers — nothing in the app actually sends `Authorization: Bearer`, so this JWT scheme is currently dead infrastructure (Cookie auth is what gates everything); fixing it was still correct, but it's not blocking anything today. | `Web/Program.cs`, `Web/appsettings.json`, `Application/Services/Auth/JwtService.cs` | DONE |
| S8 | ~~7 controllers with no auth attribute at all~~: `AppSettings`, `Carts`, `CodeLists`, `Discounts`, `ExchangeRates`, `PaymentMethods`, `Taxes`. Added `[RequirePermission]` (class-level `View`, method-level `Manage`/`Create`/`Edit`/`Delete` on mutations, mirroring `ProductsController`'s convention). Added new `Discounts.View`/`Discounts.Manage` and `PaymentMethods.View`/`PaymentMethods.Manage` permissions (no existing const fit); reused `Settings.*`, `POS.Manage`, `Currency.*`, `Tax.*` for the rest. Granted the new/reused view perms to Manager too so back-office access isn't regressed. | `Web/Controllers/` | DONE |
| S9 | ~~Rate limiting fully configured in appsettings but never registered.~~ Wired up `AddInMemoryRateLimiting()` + `IRateLimitConfiguration` and `app.UseIpRateLimiting()`, placed after `UseRouting()` (needs endpoint metadata) and before `UseAuthentication()` (so login is throttled too). | `Web/Program.cs` | DONE |
| S10 | ~~Both exception middlewares were dead code~~, never registered, and both leaked `ex.Message` to clients even in their unused state. Deleted `GlobalExceptionMiddleware.cs` (redundant, wrong response shape). Hardened `ExceptionHandlingMiddleware`: registered first in the pipeline; AJAX/JSON requests get `{success:false, message}` with the real exception message only in Development; non-AJAX requests are rethrown so the existing dev/prod exception page handling still runs. | `Web/Middlewares/` | DONE |
| S11 | ~~Serilog imported but never configured.~~ Added `builder.Host.UseSerilog(...)` — console + rolling daily file under `Web/logs/`, 14-day retention, `Microsoft.AspNetCore` capped at Warning. All existing `ILogger<T>` calls now flow through it automatically (Serilog.AspNetCore replaces the default provider). | `Web/Program.cs:14` | DONE |
| S12 | ~~Permissions referenced but never seeded~~ — real bug was worse than described: runtime authorization doesn't read the DB `Permission`/`RolePermission` tables at all (`AuthService.HasPermissionAsync`/`GetUserPermissionsAsync` are dead code, never called). Claims are built at login from the static `PermissionHelper.RolePermissions` dict, which had **no entry for role "SuperAdmin"** — the seeded SuperAdmin user got zero permission claims and was locked out of every `[RequirePermission]` screen. Also `Alerts.Read`/`AuditLogs.Read` weren't defined/assigned to any role. | `Web/Helpers/PermissionHelper.cs` | DONE |

### P1 — The four requested features

| ID | Item | Effort | Status |
|---|---|---|---|
| **F3** | ~~Printer picker in Settings.~~ `IPrinterTransport`/`Win32PrinterTransport` gained `GetAvailablePrinters()` (reuses the enumeration `ListAvailablePrinters()` already did for console debug output). `ThermalPrinterService` now resolves the default printer from the `ReceiptPrinterName` system setting via a new `ResolveDefaultPrinterAsync()`, falling back to the old hardcoded name only if nothing's configured yet; renamed the const `FallbackPrinter` to make that explicit. Added `SettingsController.GetAvailablePrinters`/`TestPrinter` endpoints and wired `AppSettings.cshtml`'s free-text `ReceiptPrinterName` input into a `<select>` (AJAX-populated, keeps a "(not detected)" option if the saved printer isn't currently installed) plus a Test button. **Note:** `GetDefaultSettings()`'s POS category still has no `ReceiptPrinterName` entry, so it won't show up on the category-driven `Settings/Index` widget (only on `Settings/AppSettings`, which is where the field already lived) — left as-is since that page's generic `renderSettingInput()` switch has no "printer" case and adding one is separate scope. | ~0.5 day | DONE |
| **F2** | **PIN auth** ~~+ role/permission admin.~~ PIN login shipped; permission-matrix admin UI **deferred at the user's explicit choice** (see below) since it needs a separate, riskier change first. Added `User.PinHash`/`MustChangePin`; `IUserService.SetPinAsync`/`ValidatePinAsync` (BCrypt, mirrors the password methods); `IAuthService.LoginWithPinAsync`. `AccountController.Login` (the actual working web login) now authenticates by PIN via a numeric on-screen keypad instead of a password field; `AuthController`'s JSON API keeps the password path unchanged since it's already dead/unused infra (per S7's note — nothing sends `Authorization: Bearer`), not worth touching for this. A forced `ChangePin` screen appears right after login when `MustChangePin` is true (seeded admin, or any admin-reset user). Admin side: `UsersController.ResetPin` sets a new PIN + `MustChangePin=true` for a user, exposed as a "Reset PIN" button next to the existing (pre-existing, already-decorative/unwired) "Reset Password" button — matching that button's existing level of front-end wiring, not going further. **Found and fixed in passing:** `UserService.UpdateAsync` silently dropped `LastLoginAt` (never included in the field-copy list) — affected both the password and new PIN login paths identically; added it to the copy list. Also fixed a stray broken jQuery selector in `Login.cshtml`'s inline script (`button[type="submit").ToString()')` — dead/non-functional button-disable-on-submit logic, unrelated to PIN but in a file I was rewriting anyway. **Bigger finding, not fixed:** generating an EF migration for the two new columns swept in months of unrelated, already-existing-but-never-migrated schema drift (new `Receipts`/`CashDrawerSession`/`CashDrop`/`ReceiptItems`/`ReceiptPayments` tables, `Product.StockQuantity` int→decimal, `IsPack`/`PackSize`/`SingleProductId`, etc.) because `ErpDbContextModelSnapshot.cs` is far behind the actual `OnModelCreating` model. Removed that migration rather than apply it blindly. Instead added just the two columns via a minimal hand-run SQL script against the dev DB (`ALTER TABLE Users ADD PinHash/MustChangePin`, both additive/nullable-or-defaulted) — confirmed both columns were missing beforehand and seeded the existing admin row's PIN to "0000" (same BCrypt hash used in the C# seed, verified it actually validates) with `MustChangePin=1`. **Also discovered while doing that:** the real dev DB's admin user has `Id=2`, not `Id=1` like `ErpDbContext`'s `HasData` seed assumes — the seed-vs-reality mismatch is consistent with the same drift problem, so the update targeted `WHERE Username='admin'` instead. **This snapshot/drift problem is bigger than F2 and affects everyone** — the next person to run `dotnet ef migrations add` for anything (including F1's Postgres work) will hit the same bundling. Needs someone to deliberately reconcile the snapshot against reality before that happens, ideally reviewed against the real dev DB schema rather than assumed. | ~3-5 days (PIN done; permission admin deferred) | DONE (PIN) / TODO (permission admin, deferred) |
| **F4** | ~~Replace thermal receipt pipeline.~~ Deleted `ReceiptRenderer`/`IReceiptRenderer` (Puppeteer), `IThermalPrinterService.PrintHtmlAsync`, `EscPosBuilder.BuildImage`/`BuildFromHtmlImage`/`Resize`/`ToMonochrome` (all dead once the HTML path was gone), and `PuppeteerSharp` from both csproj files. `IEscPosBuilder.BuildReceipt(Receipt, StoreSettings)` is now the single entry point: it scans the store name/address/footer/every item name for Arabic and internally picks fast CP437 text (unchanged) or a new SkiaSharp-rendered image path — callers don't need to know which happened. The image path uses `SKFontManager.Default.MatchCharacter(0x0627)` to find whatever installed font actually has Arabic glyphs (don't hardcode a font name - varies by machine), `SkiaSharp.HarfBuzz`'s `SKShaper`/`DrawShapedText` for correct Arabic joining-form shaping, forces Arabic lines right-aligned regardless of their nominal alignment (RTL), and encodes the result via ESC/POS `GS v 0` raster (simpler than the old `ESC *` strip-based mode it replaces). **Verified by actually rendering a test receipt to PNG** (temporary debug hook + throwaway console harness referencing the real `Infrastructure`/`Core` projects, deleted after) with mixed Arabic/English content and looking at it — correct glyph joining, correct RTL alignment, bold total, clean separators, no clipping. Cleaned up `OrdersController`: deleted `TestThermalPrint`/`TestTextPrint`/`TestMinimalPrint` (pure debug scaffolding for probing the old HTML path, no external callers, fully superseded by F3's `TestPrintAsync`), simplified `PrintReceipt` to drop the now-meaningless `useHtmlView` parameter (always uses the direct/robust path via `PrintReceiptFallback`, which was already there as the fallback), and removed the now-unused `IViewRenderService` field/constructor param from that controller (left the service itself registered - it's a generic "render a view to string" utility with no other current caller, not exclusively a printing concern, so removing it project-wide is out of scope here). **Found and logged as A14, not fixed:** `ThermalPrinterService.BuildDirectOrderReceiptAsync` (used by `OrdersController`'s reprint/diagnostic actions, not the live checkout path) is a *second*, independent CP437-only text builder that duplicates `EscPosBuilder.BuildReceipt`'s job from `Order`/`Cart` data instead of a `Receipt` row, and it still can't do Arabic - out of scope for this pass since unifying it means touching a dozen-plus `OrdersController` actions each with their own formatting quirks. | ~3-4 days | DONE |
| **F1** | ~~Drop the SQL Server dependency.~~ **Reversed from PostgreSQL to SQLite.** Q1's "maybe" (multiple tills against a shared DB) was previously treated as yes, ruling out SQLite in favor of PostgreSQL. The user has since explicitly accepted single-till-per-database-file as a scope boundary — multi-till/shared-DB deployments are out of scope, not a gap to solve — which puts SQLite back in play and is the simpler, truly zero-install option for client machines. **Phase 1 (provider swap, done):** `UseSqlServer` → `UseSqlite` in `Program.cs`/`ErpDbContextFactory.cs`; new `AppDataPathProvider` resolves the `.db` file to `%LocalAppData%\NexPOS\nexpos.db` (no more hardcoded dev connection string shipping in the Electron build); added `Database.Migrate()` at startup since packaged clients have no `dotnet ef`; dropped all 15 `HasDefaultValueSql("GETUTCDATE()")` calls (redundant — `BaseEntity.CreatedAt` already defaults client-side, `UpdatedAt` is always set explicitly where it matters); regenerated `Infrastructure/Migrations` from scratch as a SQLite-targeted `InitialBaseline`. **Case-sensitivity fix:** SQLite compares strings case-sensitively by default (SQL Server's default collation doesn't) — fixed via an allow-list-driven `NOCASE` collation convention at the end of `ErpDbContext.OnModelCreating` covering every column the app relies on case-insensitive matching for (`Username`/`Email`, `Barcode`, `ReceiptNumber`, config-key lookups, etc.) plus their unique indexes; verified end to end (`WHERE Username = 'ADMIN'` matches a stored `admin` row). Also fixed `ReportService.cs`'s three `EF.Functions.DateFromParts` calls (SQL-Server-only, no SQLite translation) by materializing rows first and week-bucketing in-memory. Solution builds clean, `dotnet ef database update` applies against a fresh file, existing `Tests/` suite (already SQLite-based) passes 8/8. **Phase 3 (not started):** `BackupService.cs` (~2000 lines of native `BACKUP`/`RESTORE DATABASE` T-SQL via raw `SqlConnection`) still needs a full SQLite-native rewrite (`VACUUM INTO` for backup, file-copy for restore) — kept building for now via an explicit (no longer transitive) `Microsoft.Data.SqlClient` package reference on `Application.csproj`, but it will fail at runtime since there's no SQL Server to talk to. The 81-decimal-aggregate-calls concern from the original Postgres plan doesn't apply to SQLite (decimals map via SQLite's own string-based converter, no precision-loss migration needed). S6's in-process idempotency guard is fine as-is given the accepted single-till scope. | ~1-2 weeks (Phase 1 done; Phase 3 BackupService rewrite remains) | IN PROGRESS |

### P2 — Architecture / maintainability

| ID | Item | Status |
|---|---|---|
| A1 | ~~`BaseRepository` rethrows `new Exception(e.Message)`.~~ Removed the pointless try/catch/rethrow wrapping in `SaveAsync`, both `DeleteAsync` overloads, `SoftDeleteAsync`, `DeleteRangeAsync`, `SoftDeleteRangeAsync`, `DeleteByIdAsync`, `DeleteRangeByIdsAsync` — each one only caught `Exception` and rethrew `new Exception(e.Message[, e])`, which preserved the message text but destroyed the real exception type and (for the 4 without `, e`) the stack trace too. The 280 existing `catch (Exception)` call sites are unaffected (still catch everything, same `Message`); the only change is that a caller that ever wants to catch a *specific* type (e.g. `DbUpdateException` for unique-constraint violations) now can, since the original exception now actually propagates. | DONE |
| A2 | ~~`Program.cs` manual DI — commented-out registrations, `IBackupService` twice.~~ Removed the duplicate `IBackupService` registration and the two commented-out "namespace issues" blocks. The `AppSetting`/`CodeList` stacks in those blocks weren't actually dead — `AppSettingsController` and `CodeListsController` constructor-inject `IAppSettingService`/`ICodeListService`/`ICodeListValueService`, so with the registrations commented out **both controllers threw `InvalidOperationException` at request time** (and S8 had since added `[RequirePermission]` to them assuming they worked). The namespaces in the commented lines all match reality and every dependency resolves through the same pattern as the other ~40 registrations, so they're now registered normally — verified by build (interface conformance is compile-checked by `AddScoped<TInterface,TImpl>`) and a live startup. **Found + fixed a real blocker while testing:** the app wouldn't start from `dotnet user-secrets` alone (only with a `Jwt__SecretKey` env var) — `Web.csproj` has `<GenerateAssemblyInfo>false</GenerateAssemblyInfo>`, which also suppresses the `[assembly: UserSecretsId]` attribute the SDK emits from `<UserSecretsId>`, so `WebApplication.CreateBuilder` never located the secret store and S7's `Jwt:SecretKey` never loaded. Added `Web/Properties/AssemblyInfo.cs` declaring `[assembly: UserSecretsId("707edb39-…")]` by hand; `dotnet run` now boots on the user-secrets value with no env var. **Not done (deliberately):** did *not* delete the `UrlRoute`/`UrlHelperService` stack (`IUrlRouteService`/`UrlRouteService`/`IUrlRouteRepository`/`UrlRouteRepository`/`Web.Services.UrlHelperService`) — it is genuinely 100% dead (no controller, nothing injects `UrlHelperService`, only `UrlRoutes` *seed* data exists) but it's plausibly half-built localization-routing infra (there's `LanguageRouteConstraint`/`LanguageMiddleware`), so removing it is a product call, not a cleanup. Same for whether `AppSettingsController`/`CodeListsController` should exist at all — they have no views or JS callers today; registering their services was the low-risk fix, deleting the feature is a separate decision. Also left the DI block's overall order/sectioning mostly as-is — reordering 120 lines risks a silent drop for little gain. | DONE (dead UrlRoute stack + unused-controller question left as noted) |
| A3 | ~~Duplicates: `ErpDbContext`, `EntityMapper`, `General.cs`.~~ Deleted `Core/Data/ErpDbContext.cs` (9 lines, zero references anywhere — confirmed via `using Core.Data` grep returning nothing vs 46 files using the real `Infrastructure/Data/ErpDbContext.cs`), `Infrastructure/Common/Helpers/Mapper/EntityMapper.cs` (byte-identical to the actually-used `Common/Mapper/EntityMapper.cs`, its own namespace never imported anywhere), and `Common/Helpers/General.cs` (an empty `public class General {}` stub — the real extension methods everything actually calls, `IsNullOrEmpty`/`IsNullOrEmptyOrDefault`, live in the *different* file `Common/Helpers/Entensions.cs`'s `ObjectExtensions`, same namespace). **Bonus find while tracing this:** the whole `Infrastructure/Common/` folder was an orphaned second `Common.csproj` project — never referenced by any other `.csproj` or the `.sln` — whose `.cs` files were nonetheless being silently compiled *into* `Infrastructure.csproj` via its default recursive glob. Deleted the entire orphaned project (it had no other content once its two duplicate files above were pulled: just the stray `.csproj`, empty `bin`/`obj`, and an empty `Helpers/Specifications` folder). None of the four deleted files were even git-tracked except `Common/Helpers/General.cs` — the rest never made it into a commit. Full solution rebuild after: 0 errors, same warning set. **Tax duplication — resolved 2026-09-19, see that Session Log entry:** the user picked "wire up `TaxRate`" (keep the rich admin page at `Views/Tax/Index.cshtml`, since it's the one the live UI depends on). `TaxRate` now has a real `DbSet<TaxRate> TaxRates` + FK config + migration; `TaxesController`'s route moved to `api/sales-taxes` so it no longer collides with `TaxController`'s `api/taxes`. Both stacks still exist side-by-side (this only fixed the collision + missing-EF-mapping half of A3's finding, not the "should one of these be deleted" question) — checkout still hardcodes `TaxRate = 0` (A6) rather than calling either service, so wiring an actual tax calculation into checkout remains open. | `Core/Data/`, `Common/Mapper/`, `Common/Helpers/`, `Infrastructure/Common/` (removed); `Infrastructure/Data/ErpDbContext.cs`, `Web/Controllers/TaxesController.cs`, `Infrastructure/Migrations/` (Tax fix) | DONE (dup cleanup + Tax route/EF collision fixed; checkout still doesn't call either tax service — separate item) |
| A4 | `CartItem.Quantity` is `int` while `Product.StockQuantity` is `decimal` — root cause of the whole `WeightOrVolume` workaround. Code comments admit `TotalPrice` is wrong for weighed goods. Fix: make `Quantity` decimal, delete `WeightOrVolume`. | TODO |
| A5 | ~~Dashboard headline figures are hardcoded mock values.~~ `GetDashboardStatsAsync` now computes everything from real data: `TotalSales`/`TotalOrders`/`TodaySales`/`TodayOrders` via the existing `ISalesReportService` (this-month-to-date and today, respectively); `*Change` percentages compare against a like-for-like prior-period window (same number of days into last month); `Profit` sums `(UnitPrice - Product.CostPrice) * quantity` over items actually sold this month (via `IOrderService.GetByDateRangeAsync`, which already eager-loads `Cart.CartItems.Product`) — items whose product has no `CostPrice` set contribute 0 rather than a guessed margin. `TotalCustomersChange`/`TotalProductsChange` are left at `0`, not faked: neither `Customer` nor `Product` has a `CreatedAt` (they don't inherit `BaseEntity`), so there's no real data to compute a period-over-period count from without a schema change — that's out of A5's scope. **Found, not fixed — logged as A13:** every *other* method in `DashboardService.cs` (`GetTopProductsAsync`, `GetTopCustomersAsync`, `GetRecentOrdersAsync`, `GetRevenueTrendAsync`, `GetProfitAnalysisAsync`) is still fully or partially mocked; A5's backlog description only called out the headline stats, and fixing the rest is a comparably-sized job on its own. | DONE |
| A6 | ~~Any non-empty discount code grants a flat 10%.~~ Turned out to be one symptom of a bigger, actually-live bug chain in the discount feature — the flat-10% hack was close to unreachable in practice because discounts never reliably made it to the backend at all. Root causes found and fixed: **(1)** `POSController.HoldCart` set `cart.DiscountAmount`/`DiscountCode`/`DiscountPercentage` on its local in-memory `cart` object but never called `_cartRepository.SaveAsync(cart)` — `HoldCartAsync` (only called when `!IsForCheckout`) re-fetches its own copy from the DB and only touches `IsActive`, so the discount fields were silently dropped, and for the live "pay now" flow (`IsForCheckout: true`, which is what `POS.js`'s main `checkout()` always sends) *nothing* persisted them at all. **(2)** The same method's walk-in/notes handling did `cart.DiscountCode = notes`, unconditionally overwriting any discount label just set two lines above — now appends instead. **(3)** `POS.js`'s `checkout()` built the discount payload from `this.currentDiscount?.amount/.code/.percentage`, but `currentDiscount` is always shaped `{type, value, name}` — those properties don't exist, so the payload was always `null` regardless of what the cashier picked in the "Apply Discount" dialog (the *other* checkout path, `holdCart()`/the hold-then-resume flow, already derived it correctly from `.type`/`.value` — this one code path just never got the memo). **(4)** `POSCheckoutService.ProcessCheckoutAsync` only ever subtracted `cart.DiscountAmount` from the subtotal, so even a *correctly persisted* `DiscountPercentage` was silently ignored at the one place that actually charges the customer. **(5)** The flat-10%-for-any-code hack itself, in `CalculateTotalAsync` (an endpoint `POS.js` doesn't currently call, but fixed for correctness/next-caller safety) — replaced with the same amount/percentage logic as everywhere else; `discountCode` is now treated purely as a label, never a numeric lookup, since `Discount` entities are per-supplier rates with no customer-redeemable-code concept at all. **Interaction with S2 worth knowing:** before this fix, a discounted checkout would have started **hard-failing** under my S2 total-bound check (client sends a correctly-discounted `TotalAmount`, server computes a full-price `cartTotal` since the discount never persisted → bound exceeded → rejected) instead of the pre-S2 behavior of silently undercharging. Found this by tracing the interaction, not by a report — worth a live checkout-with-discount smoke test since I did not run the app for this (shared dev DB, several other sessions mid-edit — didn't want to risk it; see A3's note on the live `Tax` duplication for the same reason `taxAmount` is still hardcoded, deliberately not touched here). | `Web/Controllers/POSController.cs`, `Web/wwwroot/js/Pages/POS/POS.js`, `Application/Services/Sales/POSCheckoutService.cs`, `Application/IServices/Sales/IPOSCheckoutService.cs`, `Application/DTOs/Sales/CalculateTotalRequest.cs` | DONE (discount half only — tax half blocked on A3's Tax-duplication decision) |
| A7 | Manual price adjustments stored as prose appended to `cart.DiscountCode` ("Adjustment: +$3.00") — unreportable. Needs a real column. | TODO |
| A8 | `.gitignore` contains only `/.idea/` — **11,918 tracked `bin`/`obj`/`dist` files** including DLLs and Electron `win-unpacked` output. | TODO |
| A9 | ~~No tests anywhere.~~ Added `Tests/Tests.csproj` (xUnit + Moq + `Microsoft.EntityFrameworkCore.Sqlite`), covering the three priorities named in this row: **checkout pricing** (`CartServiceTests` — S2's `AddItemToCartAsync` ignores a caller-supplied price and always repriced from `Product.SellingPrice`, both for a new cart item and for accumulating an existing one), **stock deduction** (`ProductRepositoryTests` — S5's `TryDeductStockAsync` deducts and returns true with sufficient/exact stock, returns false and leaves stock untouched when insufficient), and **cash-drawer reconciliation** (`CashDrawerServiceTests` — `CalculateExpectedCashAsync` = opening cash + sales − drops, including the zero-activity and unknown-session cases). Used a real SQLite in-memory `ErpDbContext` (via `SqliteInMemoryDbContextFactory`, `EnsureCreated()` — not a migration) rather than EF's InMemory provider, since `TryDeductStockAsync` needs `ExecuteUpdateAsync` translated to real SQL, which InMemory doesn't support. **Caught one test-harness bug against itself while writing these:** re-reading a product via `context.Products.FindAsync` on the *same* `DbContext` that ran `ExecuteUpdateAsync` returned the stale tracked instance from the change tracker's identity map instead of the post-update DB value (`ExecuteUpdateAsync` bypasses change tracking entirely) — not a product bug, fixed by verifying through a fresh `DbContext` on the same underlying connection, which is also how real request-scoped contexts behave in production. | `Tests/` (new project) | DONE |
| A10 | ~~`async void` in `BackupSchedulingService.cs:48`.~~ The method body was already wrapped in try/catch/finally, but the `await _executionLock.WaitAsync(0)` call happened *before* that try block — an exception there (e.g. `ObjectDisposedException`) would have been unhandled in an `async void` context and crashed the process. Moved the wait into its own try/catch so nothing between method entry and the `finally` can escape. | DONE |
| A11 | Oversized units: `POS/Index.cshtml` 1,714 lines · `POS.js` 2,734 lines · `POSController.cs` 1,128 lines. | TODO |
| A12 | ~~Pre-existing: `UpdateCartItemQuantityWithCurrencyAsync` computed a converted price and never applied it.~~ Extracted a shared private `UpdateCartItemQuantityInternalAsync(cartId, productId, quantity, trustedUnitPrice, weightOrVolume)` — mirrors the `AddItemToCartWithTrustedPriceAsync` pattern S2 already established. The public `UpdateCartItemQuantityAsync` passes `trustedUnitPrice: null` (unchanged behavior: quantity-only updates don't touch price); `UpdateCartItemQuantityWithCurrencyAsync` now passes its computed `convertedUnitPrice` through instead of discarding it. Safe by construction: the price being converted (`cartItem.UnitPrice`) is itself always server-trusted post-S2, never client input. | `Application/Services/Inventory/CartService.cs` | DONE |
| A14 | Found during F4: `ThermalPrinterService.BuildDirectOrderReceiptAsync` (used only by `OrdersController`'s reprint/diagnostic actions, not the live checkout path) is a second, independent CP437-only text builder duplicating `EscPosBuilder.BuildReceipt`'s job from `Order`/`Cart` data instead of a `Receipt` row — also can't do Arabic. Unifying it means touching a dozen-plus `OrdersController` actions each with their own formatting quirks; out of F4's scope. **Correction (2026-09-26):** it *was* the live checkout path — `POS.js` sent `printReceipt: false` and then called `OrdersController.PrintReceiptForCheckout` → `PrintDirectReceiptAsync`, so F4's builder never ran at the till. Fixed: POS now sends `printReceipt: true`, `POSCheckoutService` prints via `PrintReceiptAsync` (EscPosBuilder) and returns `CheckoutResponse.ReceiptPrinted`; the browser receipt tab opens only when that's false. **Done (2026-09-26):** deleted the CP437 order builder. Reprints/previews now go `GetReceiptForOrderAsync` (the order's stored non-void `Receipt`, else an unsaved one built from the order) → `EscPosBuilder`. `EscPosBuilder` now prints the full layout from real data (customer, cashier, line totals, subtotal/discount/tax, payment, paid, change) from one line list shared by the text and image paths; switches to the image path whenever *any* character doesn't fit CP437 (not just Arabic — e.g. a `ل.ل` notation); shrinks over-wide lines to fit; feeds before cutting. `PrintReceiptAsync` reloads the receipt by id so navigation props are populated; `PrintTextAsync` rasterizes non-CP437 text. Verified by rendering Arabic/Latin/free-text jobs to PNG via a throwaway harness (deleted). | DONE |
| A13 | ~~Found during A5: `DashboardService.cs`'s other methods still mocked.~~ De-mocked all of them against real data via `_orderService.GetByDateRangeAsync` (already eager-loads `Cart.CartItems.Product`, `Customer`, `Currency`). **`GetTopProductsAsync`** — trailing 90 days, grouped by `ProductId`, ranked by real revenue (`Σ UnitPrice·qty`), `qty` = `WeightOrVolume` when set else `Quantity`. **`GetTopCustomersAsync`** — trailing 12 months grouped by `CustomerId` (walk-in / null-customer sales excluded), real `TotalSpent`/`TotalOrders`/`LastOrderDate`. **`GetRecentOrdersAsync`** — real recent orders; payment method resolved by mapping `Receipt.OrderId → PaymentMethod.Name` (injected `IReceiptService`, `Order` has no payment field), status from `(OrderStatus)o.Status`, `"Walk-in"` for null customer. **`GetSalesAnalyticsAsync`** — replaced the flat `Sales · 0.3` profit guess with real gross profit per bucket (`revenue − COGS` from `Product.CostPrice`). **`GetRevenueTrendAsync`/`GetProfitAnalysisAsync`** (interface-only, no controller/view/JS caller today, but de-mocked for honesty) — real per-period buckets; "expense"/"cost" = COGS since the system has no operating-expense data (documented in code). Shared helpers added: `EffectiveQuantity`, `LineCost`, `IsCompletedSale` (excludes Cancelled/Returned — POS writes orders as `Delivered`), `ResolvePeriodWindow`, `BuildTrendBuckets`. `GetCategoryAnalyticsAsync`/`GetInventoryStatusAsync`/`GetDashboardStatsAsync` (A5) already real — untouched. The Dashboard view renders none of the changed fields' new values incorrectly (it reads `Id`/`CustomerName`/`AmountFormatted`/`OrderDate`, and hardcodes the "Completed" badge — no string-matching on `Status`). **Verification:** `Application.csproj` builds clean (0 errors, 0 warnings in `DashboardService`); `Tests` 8/8. Full-solution build + live dashboard smoke-test **not done** — a Rider debug session (`Web.exe` live on :5000) held `Web/bin` DLLs locked; the change is `Application`-only and `IDashboardService` is unchanged, so Web needs no recompile for correctness, but a clean full build should be re-run once the debugger is stopped. | DONE (full build + smoke-test pending debugger release) |
| A15 | ~~**High priority — found during F2.** `ErpDbContextModelSnapshot.cs` far behind the actual EF model — a trivial `migrations add` scaffolded months of unrelated already-real drift.~~ Reconciled. A prior (unlogged) session had already done the bulk: replaced the single stale `20251005145244_AddCartSessionEntities` migration with one `20260905140238_InitialBaseline` (full-schema `CreateTable` for all 40 tables, generated from the current model), regenerated `ErpDbContextModelSnapshot.cs` (+819/−92) to match, and added `Infrastructure/Data/ErpDbContextFactory.cs` (`IDesignTimeDbContextFactory` — lets `dotnet ef` build the context directly without running `Program.cs`'s JWT-secret fail-fast et al). **This session verified + finished it:** (1) scaffolded a throwaway `migrations add` → **empty `Up()`/`Down()`**, proving model == snapshot == `InitialBaseline.Designer` with zero remaining drift (the only designer-vs-snapshot delta is the cosmetic `ToTable("X")` vs `ToTable("X", (string)null)` EF codegen quirk — functionally identical), then removed it. (2) Confirmed the dev DB (`POS`) had **no `__EFMigrationsHistory` at all** — it was built by `EnsureCreated()`/hand-run SQL, never EF migrations — and was missing `CartSessions`/`CartSessionItems` (the old migration was never applied here). (3) Applied `InitialBaseline` to a throwaway fresh DB: clean, 40 tables + history row + seed data. (4) Per the user's call (Q3: all test data), **dropped and recreated `POS` from `dotnet ef database update`** — now 41 tables, `__EFMigrationsHistory` = `InitialBaseline`, admin seeded at `Id=1` with working PIN hash (`MustChangePin=1`), all previously-missing tables present. Deleted the obsolete unreferenced `Infrastructure/Migrations/Script_BackupTables.sql` (hand-patch relic with a schema that didn't even match the model — `BackupType` vs `Type`). Full solution build + `Tests` (8/8) green after. **For anyone else with a pre-A15 `POS` DB:** same fix — drop it and run `dotnet ef database update` (nothing to preserve per Q3). Future `migrations add` now produces clean, drift-free diffs — F1's Postgres work included. | DONE |
| A17 | ~~Language switch took two clicks / one refresh to take effect.~~ `LanguageMiddleware` resolves the language (URL path → query → cookie → session) and set `IRequestCultureFeature` + the `.AspNetCore.Culture` response cookie, but the very next middleware `app.UseRequestLocalization()` ran its **default providers** (QueryString → Cookie → Accept-Language) and *rebuilt* the culture feature from scratch — `CookieRequestCultureProvider` read the **incoming request** cookie, still holding the pre-switch language, and won. So `GET /ar/…` rendered in English (wrong `<html lang>`/`dir`, English `.resx` strings, `rtl.css` disabled) and only picked up Arabic on the *following* request once the cookie caught up. Worse with the `lang-switch.js` partial-swap path: the first click changed the URL + the switcher's active state but swapped in an English fragment, so the page just looked stuck. Fixed by adding `CurrentLanguageItemRequestCultureProvider` (in `LanguageMiddleware.cs`) — reads `HttpContext.Items["CurrentLanguage"]` (which `LanguageMiddleware` already sets) — and `options.RequestCultureProviders.Insert(0, …)` in `Program.cs` so it outranks the default providers. Now the two middlewares agree on the same request. **Verified** with a headless-Chromium repro (login admin / driven UI) + raw-curl HTTP repro against a patched build on :5001: single click switches EN↔AR↔EN immediately, `<html lang/dir>`, title, `<h1>`, table headers and `rtl.css` all flip on the first click; unauthenticated `/ar/Account/Login` full-nav still correct. | DONE |
| A18 | ~~Found while testing A17.~~ **(1) Partial-swap re-init** — after a `lang-switch.js` shell swap, per-page `<script src=…>` in `@section Scripts` were never re-executed, so page JS stayed bound to the replaced DOM (chart period-buttons dead until a hard reload). Fixed: `reExecuteScripts` now re-runs scripts whose src is under `/js/pages/` (app page controllers — all written as re-runnable IIFE + `$(document).ready`), while libraries / CDN scripts still load once. `wwwroot/js/Pages/Backup/Index.js` had a script-scope `let operationId` (would be a re-declare `SyntaxError` on re-run) → changed to `var`. **(2) chart.js** — `dist/chart.min.js` was the **ESM** build served as a classic script (`Cannot use import statement outside a module` → `Chart is not defined` → Dashboard/Reports/StockValue charts never rendered, any language, even on full load). Replaced with `dist/chart.umd.min.js` (v4.4.0 UMD, defines the `Chart` global); updated `_Layout.cshtml` + `POS/Index.cshtml`; deleted the ESM file; removed the now-redundant per-page `https://cdn.jsdelivr.net/npm/chart.js` includes from `StockValueReport`/`Reports/Index`/`Reports/SalesReport` (the layout loads it globally, and the CDN ref broke offline); `libman.json` updated. **(3a) Shared `.resx` never resolved** — `SharedResource` lived in namespace `Web.Resources` while `options.ResourcesPath = "Resources"`, so the localizer factory looked for `Web.Resources.Resources.SharedResource` and **every `@SharedLocalizer[...]` returned its key** — the entire sidebar + topbar were untranslated in *both* languages (English only "looked" right; Arabic showed English). Moved the marker class to `Web/SharedResource.cs` (namespace `Web`); updated `Program.cs` + removed the dead `@using Web.Resources` from `_ViewImports`/`_Layout`/`Login`. **(3b)** Added missing `PointOfSale`/`AddProduct`/`ViewAll` to `Resources/Views/Dashboard/Index.{en,ar}.resx` (quick-action cards). **(3c) Font Awesome 404** — `_Layout` + `Orders/Receipt` loaded `/css/font-awesome.css`, whose `@font-face url(../webfonts/…)` resolved to `/webfonts/…` (nonexistent); repointed both to the libman copy `/lib/font-awesome/css/all.min.css` (fonts resolve) and deleted the stray `wwwroot/css/font-awesome.css`. **Verified** end-to-end on a patched :5001 build (headless Chromium + curl): charts render, single-click EN↔AR↔AR switch, chart period-button works after a switch, sidebar/topbar/quick-actions all localized, no `Chart`/import errors, no font 404s. **Still open:** the Dashboard clock only re-paints per-minute so a fast toggle *looks* frozen (it isn't); and 7 list views (`Products`/`Categories`/`Customers`/`Orders`/`Suppliers`/`Receipts`/`Inventory`) still 404 on `~/lib/datatables/js/jquery.dataTables.min.js` + `dataTables.bootstrap5.*` (files don't exist at that path; DataTables works from the `_Layout` copy — dead includes, pre-existing, left alone). | DONE (DataTables dead-include 404s noted, not fixed) |
| A16 | Found during F2: `UsersController.GetUserActionButtons`' "Edit"/"Reset Password"/"Disable" buttons (and `GetRoleActionButtons`'s "Edit"/"Permissions") are pure decoration — no `data-id`/`onclick` wiring in the emitted HTML at all, and `ResetPassword` is a stub that always returns success without touching the DB (`// Implementation for password reset would need to be added to IUserService`). Added a "Reset PIN" button in the same style for F2's admin-reset flow (backed by a real endpoint, `UsersController.ResetPin`) to match the existing convention, but didn't fix the pre-existing dead buttons around it — that's the whole Users admin table's interactivity, a separate and fairly large job. | TODO |

### P3 — Front-end direction

| ID | Item | Status |
|---|---|---|
| FE1 | **React for the POS screen only** (see Notes). Rest stays Razor. | PROPOSED |
| FE2 | Fix the actual POS latency causes before/independently of any rewrite: `CommandTimeout(10)`, Puppeteer blocking the print path, full product list loaded on page load, heavy theme assets. | TODO |

---

## Notes & Decisions

### F4 — why the receipt pipeline gets replaced, not patched

Three parallel print paths exist today. The HTML one is the problem:
`PrintHtmlAsync` → downloads & launches **headless Chromium** → screenshots at 272px → sends as ESC/POS raster.

- `BrowserFetcher().DownloadAsync()` = ~150-200MB download triggered on first print, at the till, possibly mid-sale; then 1-3s browser launch **per receipt**.
- **Width mismatch:** viewport 272px (72mm) vs CSS wrapper `80mm`/302px → cut-off and misaligned receipts.
- A **debug PNG is written to temp on every print** (`ReceiptRenderer.cs:86-96`), never cleaned up.
- `await Task.Delay(500)` hoping fonts loaded — a race, not a wait.
- Rasterized text thresholded at `gray < 160` is why output looks fuzzy vs the printer's built-in fonts.
- `ToMonochrome()` — 40 lines of `unsafe` pointer code — is **dead**, never called.
- Text fallback encodes as **codepage 437**, which cannot represent Arabic at all.

### FE1 — React scope decision

React for the POS terminal only (genuinely stateful, and already effectively an SPA —
`POSController` has 69 JSON endpoints and `POS.js` is 2,734 lines). Razor stays for admin CRUD,
where server-rendered tables + DataTables + `.resx` localization + permission-driven rendering
already work and a rewrite buys nothing.

Caveat recorded at proposal time: React will not fix the things that make the POS feel slow today
(see FE2). Those are server- and pipeline-side, not rendering-side.

---

## Session Log

### 2026-12-16 — Sales chart on "All branches"

- The website's and the phone's Overview tab now chart the period's sales, stacked by branch: by hour for one day, by day up to 92
  days, by week past that. Hover (website) or tap (phone) a bar for each branch's figure; the website also has a table view.
  Rules in `docs/online/BRANCHES-PLAN.md`, Phase 4.
- Checked: `flutter analyze` clean, all 177 phone tests pass (2 new: hour/day/week buckets adding up to the Sales figure, the
  chart's scale). On the local test cloud with two demo shops, every period's bars add up to the Sales figure on both.

### 2026-12-16 — VAT amounts before VAT on "All branches"

- The website's and the phone's VAT tab now also show column 1 of each branch's declaration: boxes 100, 130, 140, 200 and 210, per
  branch and in total. Rules in `docs/online/BRANCHES-PLAN.md`, Phase 4.
- Checked: `flutter analyze` clean, all 175 phone tests pass (1 new: discount sharing, zero-rated, exempt, returns, rates). On the
  local test cloud with two demo shops, every box equals the POS's own VAT report.

### 2026-12-16 — Cash and VAT on "All branches" (website and phone)

- Committed the phone app's branches as `0842763`.
- New Cash and VAT tabs on the website's and the phone's "All branches", plus a "This quarter" period. Rules in
  `docs/online/BRANCHES-PLAN.md`, Phase 4.
- Fixed while there:
  - Expenses in the All-branches totals were counted on their UTC calendar day. They are moments, so they now count on the local day.
  - The phone showed "$5.9" for $5.90 (the money helper dropped a trailing zero); amounts with cents now show both digits.
- Checked:
  - `flutter analyze` is clean, and all 174 phone tests pass (2 new: drawer and VAT sums).
  - Against the local test cloud and two demo shops, after real POS calls for drawers, sales, a drop, a VAT purchase, a VAT expense,
    a return, a short close and a filed month: both the website and the phone equal the POS's own drawer and VAT return figures.
- Not yet: the VAT boxes' before-VAT amounts; no real phone tried.

### 2026-12-15 — Branches in the phone app, and "All branches" there

- Committed the owner-website page as `cbb441c`.
- Phone app (`mobile/`):
  - Admins open every branch they added with one sign-in. Each branch key is kept separately on the phone.
  - Each call names the chosen branch. A branch login is unchanged.
  - The branch picker is a chip on Today and a card on Manage.
  - The "All branches" screen matches the website page.
  - Details are in `docs/online/BRANCHES-PLAN.md`, Phase 4.
- Fixed while there:
  - The shared `Fact` row put short amounts mid-row. They now sit at the end.
  - The All-branches totals no longer show partial sums while a branch is still being read.
- Checked:
  - `flutter analyze` is clean, and all 172 tests pass (9 new in `test/branches_test.dart`).
  - Against the local test cloud: the same figures as the website, and a branch login refused for another branch (404).
  - Leaving a branch key with the cloud works, and the next sign-in opens that branch.
- Not yet: cash and VAT per branch; no real phone tried (no emulator here; the screens were drawn in a test with real fonts and data).

### 2026-12-15 — Branches phase 4, first part: "All branches" on the owner website

- Committed phase 3 and the sale numbers as `4749e1a`. The owner's own seed edits were left out.
- New admin-only page `#branches` in `Cloud/wwwroot/owner/owner.js`. The browser reads each branch with that branch's key and adds
  them up. Tabs: Overview, Products sold, Stock and prices, Expiry. Periods: today, yesterday, 7 days, this month, or picked dates.
  Products are matched on the barcode only. A branch that is locked, failed or quiet is named next to the totals. Details are in
  `docs/online/BRANCHES-PLAN.md`, Phase 4.
- Styles: `.mt` tables and `.mkpi` tiles at the end of `owner.css`. New `i-branches` icon. Cache version is now `20261215d`.
- Checked on the local smoke setup (Cloud on 5192, Beirut on 5711, Jounieh on 5712):
  - The totals equal each branch's Today page.
  - A price difference, expiry batches and a branch not open in the browser all show.
  - Arabic and phone layouts work, and a branch login cannot reach the page.
  - `OwnerSiteTests` and `EncryptedSyncTests` pass (16/16).
- Not yet: phone app, cash per branch, VAT totals.

### 2026-12-15 — Smoke test of branches, and branch-serial sale numbers

- **Smoke test** with a fresh local Cloud and two demo POS copies linked as Beirut and Jounieh: console added branch 2 and the logins; the
  Jounieh PC made a branch login; the admin opened both branches on the owner website (recovery code once each, wrong password refused);
  the Jounieh login got 404 "No such branch" for Beirut. Screenshots were sent to the owner.
- **Found and fixed:** `/owner/v1/me` sent `shopLastSeenUtc`/`expiresAtUtc` without a Z, so a browser in UTC+2 said "The shop PC has been
  quiet for 2 h" right after a sync (older than phase 3, so the live site has it too). The admin's branch picker kept "needs its
  recovery code" until the next screen; it now redraws.
- **Sale numbers (owner's request):** receipt and order share one number, the branch's two digits and its own six-digit serial:
  `01-000001`, `02-000001` (`Infrastructure/Data/SaleNumbers.cs`). Orders, Z report, product history, the receipt screen and the CSV show
  it; the printed receipt drops its "Order #" line. Older sales keep their printed numbers. Invoices still `INV-`/`B2-INV-` (not asked).
  The old Razor Orders pages still say `ORD-`. POS tests 1349/1349, Cloud tests 442/442.

### 2026-12-15 — Branches in the Cloud (phase 3)

- **Every phone login is an admin or belongs to one branch**, and the Cloud checks it on every request (data, changes, logins, menu orders,
  even branch names). A branch PC sees and manages only its own branch's logins. Details, files and the not-done list:
  `docs/online/BRANCHES-PLAN.md`, "Phase 3 as built".
- **Admins** are made in the console (the login's "which branch do they see" picker). On the owner website they add each branch once with
  its recovery code, then one password opens every branch; they change the password there, which locks every branch key again.
- **Branch numbers:** a further branch's receipts and invoices start with its code (`B2-RCP-...`, `B2-INV-...`). The first branch keeps its numbers.
- Owner website and menu editor no longer say "till".
- Not done: phone app (no branch picker or admin unlock), credit notes without the code, SQL Server migration not run, no real two-branch test.
- Tests: Cloud 442/442. POS 1344/1345: the one failure is `OrdersReceiptsApiTests.The_list_is_newest_first...`, caused by
  `DemoDataSeeder` dating today's orders after now when the test runs before about 07:20 UTC (not phase 3).

### 2026-12-13 — Square meter, shorter unit list, packs sell from the single's stock

- **Units**: products are offered Piece, Kilogram, Liter and Square meter (product form, owner's site, phone app, Excel
  import). Pound, gallon, box and pack are retired: a product that has one keeps it and still sells.
- **Square meter** is stored as `m²` (`ProductUnit.SquareMeter`; "m2" and "sqm" are read as it). The register asks for length
  × width, in m or cm, or the area itself. Only the area is kept on the sale, to 3 decimals.
- **Packs** have no stock of their own. Every stock move on a pack goes to its single product × pack size, and the pack's
  `StockQuantity` is always whole packs left (`Infrastructure/Data/PackStock.cs`). Moves must go through
  `IProductRepository` (TryDeduct / ForceDeduct / Restore) or `ProductService`; anything that writes `StockQuantity` directly
  must call `SyncPackStockAsync`. Stock value totals leave packs out.
- **Migration `PackStockFromSingle`** (data only): packs on hand are added to the single once, with a history line, and expiry
  batches move too. A shop that had counted the same bottles in both places has to recount the single.
- **Not done**: the carpet's length and width are not printed; receiving packs updates the pack's cost, not the single's.

### 2026-11-30 — Employees: attendance, shifts and the rota

Follow-up to the Employees commit, which left attendance and shifts out.

- **Shifts** (`Shifts`): name, start, end as minutes after midnight; an end before the start runs past midnight. A shift no
  longer used is kept for the days it is already on.
- **Rota** (`ShiftAssignments`): one shift per employee per day; no row is a day off. The shift's times are copied onto the
  day, so editing a shift later does not rewrite past days. "Copy last week" fills only days with nothing set.
- **Attendance** (`AttendanceRecords`): one row per employee per day, present (clock in / out, UTC), absent, leave or sick.
  Clock in / out for today; a manual entry for any past day (a "left" time at or before "came in" is the next day). Clock-out
  also closes yesterday's open day, for night shifts. Lateness = clock-in after the start of that day's rota shift (no grace
  period); hours = clock-in to clock-out. Month summary per employee: on rota, present, absent, leave/sick, not recorded,
  late, hours worked vs scheduled.
- **Payroll** shows absent days per employee, and the deduction dialog repeats them. No money is taken off automatically.
- API under `api/v1/employees` (`AttendanceController`), same `Employees.View` / `Employees.Manage` permissions; client
  pages `/app/employees/attendance` and `/app/employees/shifts` with tabs. Migration `AddShiftsAndAttendance`.
- Tests: `Tests/Api/Employees/AttendanceApiTests.cs` (4) and client `employees.test.tsx` (+6). Full suite on Linux: 30
  failures, the same 30 as before this change (SkiaSharp native library missing, plus 3 others that also fail unchanged).
- **Employee ↔ user link** (same day, migration `LinkEmployeeToUser`): `Employees.UserId`, optional, unique (a login
  belongs to one employee at most), set to null if the user row is removed. Picked in the employee dialog ("App login");
  `GET api/v1/employees/user-options` lists users and who each is linked to. What the person can do still comes from the
  user's role; the link only says which employee a login is.
- **Attendance documents** (same day, migration `AddAttendanceAttachments`): pictures/PDF up to 5 MB, 10 per recorded day
  (a medical report for a sick day, a paper for an absence or leave), bytes in their own table so backups carry them,
  deleted with the day. Same type check and name cleaning as receipt files, now shared in
  `Application/Services/Files/KeptFiles.cs`. Files picked in the day dialog are sent right after the day is saved.
- **Not built:** employees clocking themselves in at the till (now possible through the link), a grace period before "late", paid
  overtime, a separate permission for attendance without seeing salaries.

### 2026-11-06 — O3: store-server design, upgrade safety net, portal redesign (branch `online/platform`)

Why: the owner wants stores with several PCs, nothing lost or broken for clients, and a portal that no longer looks like
"basic cshtml pages". Design agreed: each store has ONE main database on one PC in the store (store server), tills use it over
the shop network, only the store server talks to the cloud. No GUID migration (one database per store keeps integer ids).

- **Design only, not built:** `docs/online/STORE-SERVER.md` (rule, data ownership, failure table, open issues: printing from
  tills, how licences count tills, LAN security, discovery, SQLite scale; order of work).
- **Built: upgrade safety net** (`Infrastructure/Data/PreUpgradeGuard.cs`, wired in `Web/Program.cs`): verified copy before any
  upgrade, check after (integrity, new broken links, lost rows), restore on failure, and recovery of a half-done upgrade after a
  power cut at the next start; newest 5 copies kept. Applies to every client PC. Details: PLATFORM.md 5a. Trade-off: with a full
  disk the upgrade refuses to run.
- **Built: portal redesign** (`Cloud/`): left rail, "Needs you" panel, client list with search and filters, **24-hour contact
  strip** per till (new `SiteHeartbeat` table, migration `AddSiteHeartbeats`, `Site.LastSeenAt`), receipt-style connection link,
  toasts, confirm dialogs, phone layout, local time zone (`Cloud__TimeZone`, default Asia/Beirut). Health is now judged on
  contact, not on data (a closed shop sends no data overnight): "in contact" means heard from in the last 25 minutes.
- **Guide:** `docs/online/HOW-TO-CONNECT.html` rewritten to match, with new real screenshots, a "Reading the portal" part, the
  upgrade safety net, and the store-server plan marked as not built.
- **Found by looking at screenshots (tests missed them):** the strip overflowed its column and, on the till page, made the page
  23,887 px wide; the search icon sat on its placeholder. All fixed; the tests do not check layout,
  so UI changes need a look at screenshots.
- **Verified:** `Cloud.Tests` 149, `Tests` 1007 (994 + 13 guard tests), real app started on a genuinely old database made the
  copy first. Not tried on a client's PC.
- **Not done:** everything in STORE-SERVER.md sections 3 to 6 beyond the safety net; Docker image still never built.

### 2026-11-06 — O2: one-link installation of NexPOS Online (branch `online/platform`)

Why: installing Online took six manual steps (client, installation, token, hand-written JSON file, restart). It had to be
easy for a non-technical owner. Decisions O13-O16 in `docs/online/PLATFORM.md`.

- **Portal:** "New client" now also creates the installation and shows a one-time connection link with Copy and WhatsApp
  buttons. Public `/enroll/<code>` page (instructions only, never looks the code up). `POST /api/enroll` redeems the code
  for a device token. Codes: 60 bits, stored hashed, single-use, 7 days, a new link cancels the old one. Migration `AddEnrollmentCodes`.
- **Till:** Settings > Online tab (EN/AR): paste the link (a whole WhatsApp message works), Connect; then status, Send now,
  Disconnect. No restart: `OnlineSyncService` re-reads `OnlineSettingsStore` every cycle and can be woken (`OnlineSignal`);
  disconnecting removes the triggers, reconnecting re-uploads everything. API `api/v1/online` (`Settings.Manage`).
  `Web/Program.cs` no longer adds `online.json` to configuration; the store reads and writes it (same file format).
- **Fixed on the way:** the guess throttle counted expired/used links as guesses (an owner retrying an old link could lock out
  everyone behind the same address); now only unknown codes count.
- **Guide:** `docs/online/HOW-TO-CONNECT.html`, a self-contained visual walkthrough with real screenshots. Making it also found and fixed a blank "expires on" date on the link screen (TempData turns date-like strings into DateTime; now asserted by a test).
- **Verified:** `Cloud.Tests` 113, `Tests` 994 (986 + 8 new), client `online.test.tsx` 25, client lint, i18n check, build
  (entry 154.8 KB gzip, budget 250). Real run of the actual Cloud and Web apps driven by Playwright: pasted a WhatsApp
  message, demo shop (about 2,800 rows) uploaded in under a second, portal showed Connected; screens checked in EN and AR (RTL).
- **Note:** in a full `vitest run`, 7 list tests of unrelated modules time out under machine load and pass alone (not caused by this).
- **Not done:** Arabic texts have no native review; disconnecting on the till does not tell the cloud; owner-facing app,
  write-back, reconciliation, billing; Dockerfile/compose still never built.

### 2026-11-05 — O1: NexPOS Online platform (cloud mirror, admin portal), branch `online/platform`

Why: some clients will pay extra for an online copy of their shop (owner views from a phone), while the till stays
offline-first and keeps every feature. Design, decisions O1-O12, hosting and known limits: `docs/online/PLATFORM.md`.

- `Sync/`: trigger-based change capture (`__SyncLog`), acknowledged idempotent pusher, mirror applier, wire contracts.
  Off unless the till is enrolled (`%LocalAppData%\NexPOS\online.json`); a non-enrolled database is left untouched (tested).
- `Cloud/`: ASP.NET app with its own control database (clients, subscriptions, installations, hashed device tokens), the
  device API (`/api/sync/push`, `/ping`) and an admin portal (Razor Pages). One SQLite mirror file per installation.
- `Web/Program.cs`: 2 additions (read `online.json`, `AddOnlineSync`); `Web/appsettings.json`: `Online.Enabled=false`.
- `Cloud.Tests/`: 52 tests (triggers, end-to-end, background service, outage/lost-ack, isolation, expiry, API and portal security). Existing `Tests/` suite: 986/986 still green.
- Found by tests: `ToDbValue` promoted every integer to double (`cond ? long : double`); fixed before it shipped.
- **Not done / not verified at the time:** owner-facing web/mobile app, till-side settings page (done in O2), write-back,
  reconciliation, billing; Dockerfile/compose were not built (Docker not running here).

### 2026-10-17 — L1: offline license keys (per PC)

Why: NexPOS is sold software-only in Lebanon (one PC = one till, see F1), so each install needs a key
that cannot be copied to another shop, and installment sales need a key that expires. No online check
(Lebanese internet/power is unreliable) and **no feature gating**: every client gets every feature.

**How it works**
- ECDSA P-256 signatures. The private key stays on the issuer's PC (`%USERPROFILE%\.nexpos-license\private.pem`,
  git-ignored); the public key is the constant in `Common/Licensing/LicensePublicKey.cs`. A key is
  `NXL1-` + Base32(payload || signature); payload = kind, machine id, issued day, valid-until day, serial, customer name.
- **Machine ID** (`Common/Licensing/MachineId.cs`, read by `Infrastructure/Licensing/WindowsMachineIdProvider.cs`): four
  salted 24-bit hashes — Windows MachineGuid, SMBIOS UUID, motherboard serial, system-disk serial (placeholders like
  "Default string"/all-zero UUIDs are dropped). A license matches if >= 2 of the slots present at issue time match, so a
  Windows reinstall or a swapped disk does not need a new key. Shown as `XXXXX-XXXXX-XXXXX-XXXXX` on the License page.
- **Kinds**: `Full` = perpetual till; its date is the end of the *updates plan* and the app refuses builds compiled after it
  (`Web/obj/.../BuildInfo.g.cs` stamps the build date; no auto-updater exists, so nobody is surprised).
  `Provisional` (instalments) and `Trial` expire on their date.
- **Expiry rule (time-limited keys)**: warning banner for the 7 days up to and including the expiry day -> 7 more days of
  "renew now, selling stops after <date>" -> after that the POS and new sales stop. Reports, products, orders, backups,
  settings and the License page keep working; data is never touched. Everything is in `LicenseService.GetState()`.
- **Enforcement**: `Web/Middlewares/LicenseEnforcementMiddleware.cs` (POS page -> redirect to License page; `POST
  POS/Checkout|HoldCart|ResumeHeldCart` -> `{success:false, errorCode:"license_required"}`; `api/carts` writes -> 403) with a
  backstop in `POSCheckoutService.ProcessCheckoutAsync` and `OrderService.CreateOrderFromCartAsync` (`LicenseRequiredException`).
  Read-only `/POS/*` endpoints stay open on purpose (LoadingScreen and Products/Create use them).
- **UI**: `/{lang}/License` (anonymous; Machine ID + copy button, paste-a-key form, status), banner partial
  `_LicenseBanner` in the layouts (a small dismissible corner card on the POS and login pages), sidebar link for Admin.
  Strings are in `SharedResource.{en,ar}.resx` under `License_*`.
- **Activation rules**: a key must verify, match this PC, and not be older than the active one (a newer key replaces an
  older one; same day: Full beats time-limited). Stored canonically in `%LocalAppData%\NexPOS\license.nxl`
  (`NEXPOS_LICENSE_PATH` overrides, for testing).
- **Debug builds do not enforce** (`#if DEBUG`); set `NEXPOS_LICENSE_ENFORCE=1` to test enforcement in Debug.

**Issuing a license** (`tools/LicenseIssuer`, never shipped):
`dotnet run --project tools/LicenseIssuer -- issue --machine <ID> --customer "<name>" --kind full|provisional|trial [--days N | --until yyyy-MM-dd]`
Other commands: `keygen` (done once), `pubkey`, `inspect <key>`, `protect` (add a passphrase to the private key), `--allow-past`
on `issue` for testing the expiry screens. Every issued key is appended to `issued.csv` beside the private key (renewals list).
Defaults: full = updates for 365 days, provisional = 45 days, trial = 14 days.

**Tests**: `Tests/Licensing/*` (82 tests: key format/tamper/forgery, machine matching, every day of the warn/grace/stop
timeline, activation rules). Also smoke-tested end to end against the running app (activate, redirect, 403, banner, Arabic).

**Known limits / not done**
- Casual-sharing protection only: .NET code can be decompiled and the check patched; offline keys cannot be revoked.
- **Clock rollback is not detected.** A "last seen date" would wrongly lock a till after one bad clock jump (dead CMOS
  battery), which is worse than the bypass it prevents.
- **Back up `private.pem` in two offline places.** Lose it and no new license can be issued; leak it and anyone can.
- Not built yet (found while checking sales readiness): bulk product import (CSV/Excel), and the ESC/POS cash-drawer kick
  pulse (the app's "cash drawer" is cash-session accounting only).

### 2026-10-13 — Barcode sticker printing (ported from BoussiCell)

Ported BoussiCell's label flow (`printSticker.ts` + `PrintLabelDialog.tsx` + the Electron
`sticker-printers:print` IPC) to NexPOS. Barcode *generation* already existed
(`ProductsController.GenerateBarcode`, EAN-13 with the in-store "2" prefix), so it was kept as is.
- `wwwroot/js/sticker-label.js` → `StickerLabel.prompt({ name, code, price })`: Bootstrap dialog
  with sticker width × height (mm, default from settings, editable per job), copies (stepper +
  1/5/10/20 presets, max 100). Barcode is CODE128 via JsBarcode (vendored at
  `wwwroot/lib/jsbarcode`, added to `libman.json`). Layout is BoussiCell's 40×25mm one, scaled to
  the chosen size. Included via `Shared/_StickerLabelScripts.cshtml`.
- Print entry points: barcode button on each Products list row, "Print Label" on Details, and
  "Print" next to "Generate" on Create/Edit (uses the unsaved form values).
- App Settings → POS: new `StickerWidthMm` / `StickerHeightMm` (seeded as defaults; served to the
  dialog by `Products/StickerSettings`).
- Sticker **printer** is per computer, as in BoussiCell: listed by Electron (`getPrintersAsync`) and
  remembered in localStorage (`nexpos-sticker-printer`), not the shared settings table, so each
  till sharing a DB (Q1) can use its own label printer. Pickable in App Settings and in the print
  dialog itself (Settings needs `Settings.Manage`; staff who print labels may not have it).
- Electron: new `electron-preload.js` exposes `window.nexpos.listPrinters` / `printSticker`;
  `electron-main.js` handles `sticker:printers` and `sticker:print` — silent print through a
  hidden window with `pageSize` from the chosen size and the copy count handed to the driver. Only
  `APP_URL` pages may call them. In a plain browser it falls back to the print dialog with one
  page per copy.
- Verified: Web build OK; dialog checked in an Electron harness at 40×25 and 60×40; the
  60×40 label renders to a single 60×40mm PDF page; the printer list (via the real preload) and the
  per-machine choice were checked the same way. **Not yet tested against a physical sticker
  printer.**

### 2026-09-19 — Tax/Index Select2 crash + A3's Tax route collision (resolved)

Started from a live `NullReferenceException` on `Views/Shared/Components/Select2/Default.cshtml:4`
while testing the Tax Management page. Root cause: `Tax/Index.cshtml`'s category-select call passed
an anonymous object (`new { id = ..., ajaxUrl = ... }`) to `Component.InvokeAsync("Select2", ...)`
instead of a `Select2Model` — `Select2ViewComponent.InvokeAsync(Select2Model model)` takes one
parameter named `model`, so MVC's property-name binding never matched, and `model` came through
null. Every other call site in the codebase (`Products/Edit.cshtml`, `Orders/Index.cshtml`, etc.)
already does this correctly by constructing a real `Select2Model`. Fixed by doing the same here
(`Id`/`Name`/`Placeholder`/`AllowClear`/`DataSource`/`ValueField`/`TextField`).

Fixing that surfaced the next error immediately: `AmbiguousMatchException` between
`TaxController.GetAllTaxes` (`api/taxes`) and `TaxesController.GetAll` (`api/[controller]` →
`api/Taxes`) — exactly the route collision A3 flagged and deliberately left as a "needs a human
decision" item back on 2026-09-05. Traced further and confirmed A3's other finding still held:
`TaxRate` (`Core/Entities/Products/Tax.cs`, backs the page being tested) had no `DbSet` and no
`OnModelCreating` config in `ErpDbContext` at all — `TaxRepository`'s `_Context.Set<TaxRate>()`
calls would have thrown `InvalidOperationException` the moment routing let a request through.

Asked the user directly which of A3's three options to take (wire up `TaxRate` / retire it for
`Sales.Tax` / just silence the crash). They picked **wire up `TaxRate`** — it's the model the live
UI's form actually matches (`TaxCode`/`EffectiveFrom`/`CategoryId` fields). Changes:
- `ErpDbContext`: added `DbSet<TaxRate> TaxRates` + `modelBuilder.Entity<TaxRate>().HasOne(t =>
  t.Category)...OnDelete(Restrict)`, same pattern as `ProductCategory`↔`Product`.
- `TaxesController`: `[Route("api/[controller]")]` → `[Route("api/sales-taxes")]` (confirmed via
  grep that nothing in `wwwroot/js` hardcodes `api/Taxes`, so no front-end caller needed updating).
- Migration `20260919131328_AddTaxRateTable` (`dotnet ef migrations add` from `Infrastructure/`,
  `--startup-project ../Web`) — reviewed before applying: clean `CreateTable` for `TaxRates` +
  one FK to `ProductCategories`, nothing else touched. Applied with `dotnet ef database update`.
- Full solution build after: 0 errors (86 warnings, all pre-existing).

**Blocked mid-session on a locked-DLL build failure** (`MSB3027`/`MSB3021` copying
`Application.dll`/`Infrastructure.dll` into `Web/bin`) — the user had `Web.exe` running under a
debugger (PID held by "Visual Studio Debug Adapter for .NET"). Asked the user to stop the debug
session rather than killing the process myself; build succeeded immediately once they did.

**Still open, not this session's scope:** neither `TaxController`'s nor `TaxesController`'s tax
calculation is actually wired into checkout — `POSCheckoutService` still hardcodes `TaxRate = 0`
(A6's note). Fixing A3's collision doesn't fix that; it was already tracked separately.

### 2026-09-06 — A17 (language switch one-click fix) + A18 (all items fixed)

Reported symptom: "switching language has a bug." Reproduced it two ways against the live
app (headless Chromium driving the real UI after an `admin` login, plus a raw-curl HTTP
repro): clicking العربية changed the URL to `/ar/…` and marked the switcher active, but the
page stayed English + LTR until a **second** click or an F5.

Root cause in the middleware pipeline (`Program.cs` + `LanguageMiddleware.cs`): our custom
`LanguageMiddleware` picks the language from the URL path and sets the culture, then
`app.UseRequestLocalization()` immediately overwrites it using only the stock providers, and
`CookieRequestCultureProvider` reads the *pre-switch* request cookie. The URL path isn't a
provider and the switcher sends no `?culture=`, so nothing tells `RequestLocalizationMiddleware`
about the new language until the response cookie lands and the *next* request reads it.

Fix: `CurrentLanguageItemRequestCultureProvider` reading `HttpContext.Items["CurrentLanguage"]`
(already populated by `LanguageMiddleware`), inserted at index 0 of `RequestCultureProviders`.
Two files changed: `Web/Middlewares/LanguageMiddleware.cs`, `Web/Program.cs`. Verified on a
throwaway build on :5001 (couldn't rebuild `Web/bin` — Rider debugger holds `Web.exe` on :5000):
single click now flips EN↔AR↔EN immediately — `<html lang/dir>`, `<title>`, `<h1>`, table
headers, `rtl.css`. **The user must restart their Rider debug session to pick up the change.**

Then fixed A18 (see the backlog row for the full shape): partial-swap now re-runs `/js/pages/`
controllers on a shell swap (Backup's script-scope `let`→`var`); chart.js swapped ESM→UMD build
(+ dropped the redundant per-page CDN includes); `SharedResource` moved to namespace `Web` so
`@SharedLocalizer` actually resolves — the sidebar/topbar were untranslated in *both* languages,
not just missing two keys; missing Dashboard quick-action `.resx` keys added; Font Awesome
`_Layout`/`Receipt` links repointed to the libman copy so `../webfonts/` resolves. Left alone:
7 list views still 404 on non-existent `~/lib/datatables/js/*` includes (DataTables works from
the `_Layout` copy — dead includes, pre-existing).

Files: `Web/SharedResource.cs` (moved from `Resources/`), `Web/Program.cs`,
`Web/Views/_ViewImports.cshtml`, `Web/Views/Shared/_Layout.cshtml`, `Web/Views/POS/Index.cshtml`,
`Web/Views/Orders/Receipt.cshtml`, `Web/Views/Account/Login.cshtml`,
`Web/Views/{Inventory/StockValueReport,Reports/Index,Reports/SalesReport}.cshtml`,
`Web/wwwroot/js/lang-switch.js`, `Web/wwwroot/js/Pages/Backup/Index.js`,
`Web/wwwroot/lib/chart.js/dist/chart.umd.min.js` (new, `chart.min.js` deleted),
`Web/wwwroot/css/font-awesome.css` (deleted), `Web/libman.json`,
`Web/Resources/Views/Dashboard/Index.{en,ar}.resx`.

### 2026-09-05 — A13 (rest of DashboardService de-mocked)

Same session, continued after A2. See the A13 backlog row for the full shape.

- De-mocked `GetTopProductsAsync`, `GetTopCustomersAsync`, `GetRecentOrdersAsync`,
  `GetRevenueTrendAsync`, `GetProfitAnalysisAsync`, and the profit half of `GetSalesAnalyticsAsync`
  — all now computed from `_orderService.GetByDateRangeAsync` (+ `IReceiptService`, newly injected,
  for the order→payment-method map). Added shared helpers (`EffectiveQuantity`, `LineCost`,
  `IsCompletedSale`, `ResolvePeriodWindow`, `BuildTrendBuckets`).
- `Random.Shared` and the static Jan–Aug arrays are gone from the file.
- **Verification is partial:** `Application.csproj` compiles clean (0 errors, no warnings in the
  file), `Tests` 8/8. Could **not** run a full-solution build or smoke-test the live dashboard —
  the user has a Rider debug session running (`Web.exe` on :5000) that locks `Web/bin/*.dll`.
  A13 only touches `Application` and leaves `IDashboardService` unchanged, so this is a
  copy-step lock, not a compile problem — but flag for a clean rebuild once the debugger stops.
- Did **not** kill the user's debug session to force the build.

### 2026-09-05 — A2 (Program.cs DI cleanup) + user-secrets fix

Same session as A15 below, continued. See the A2 backlog row for the full shape.

- Removed the duplicate `IBackupService` registration and both commented-out "namespace issues"
  blocks. The `AppSetting`/`CodeList` service stacks in those blocks were **not dead** —
  `AppSettingsController`/`CodeListsController` inject them and were throwing at request time with
  the registrations commented out. Registered them properly (namespaces all matched; deps resolve
  identically to the other ~40 registrations).
- **Real blocker found while smoke-testing startup:** `dotnet run` failed with "Jwt:SecretKey is
  not configured" even though `dotnet user-secrets list` showed it set. Cause: `Web.csproj`'s
  `<GenerateAssemblyInfo>false</GenerateAssemblyInfo>` also suppresses the `[assembly: UserSecretsId]`
  attribute, so `CreateBuilder` never loaded the secret store — S7's whole `dotnet user-secrets`
  setup was inert, only the `Jwt__SecretKey` env var worked. Fixed with a hand-written
  `Web/Properties/AssemblyInfo.cs`. Confirmed the app now boots on the user-secrets value alone.
- Set a fresh random `Jwt:SecretKey` in this checkout's user-secrets (48 bytes base64) — the
  earlier value in the store had been overwritten with a weak test string during debugging.
- **Left alone (noted in the backlog row):** the fully-dead `UrlRoute`/`UrlHelperService` stack
  (removal is a product call — possible half-built localization infra), and whether the
  `AppSettings`/`CodeLists` API controllers should exist at all (no views/callers today).
- Full solution rebuild: 0 errors. `Tests`: 8/8.

### 2026-09-05 — A15 (migration snapshot reconciliation)

Single session (no peers active — checked). User picked A15 off the backlog. Found a prior
session had already done most of it but never logged it: an untracked `20260905140238_InitialBaseline`
migration (replacing the stale `20251005145244_AddCartSessionEntities`), a regenerated snapshot,
and a new `ErpDbContextFactory.cs` — all sitting uncommitted in the tree.

- **Verified the prior work is correct:** throwaway `migrations add` → empty `Up()`/`Down()`, so
  model == snapshot == `InitialBaseline.Designer`, no drift left. Removed the throwaway.
- **Dev DB:** `POS` had no `__EFMigrationsHistory` (built by `EnsureCreated`/hand-SQL, never EF)
  and was missing `CartSessions`/`CartSessionItems`. Test-applied `InitialBaseline` to a scratch
  DB first (clean), then — per the user's explicit choice, Q3 says all test data — **dropped and
  recreated `POS`** via `dotnet ef database update`. Now 41 tables, history row present, admin
  seeded at `Id=1` with a working PIN hash. The old drifted `POS` had admin at `Id=2`; that
  mismatch (A15's secondary finding) is resolved by the recreate.
- Deleted `Infrastructure/Migrations/Script_BackupTables.sql` — obsolete unreferenced hand-patch,
  schema didn't match the model.
- Full solution build: 0 errors, 0 warnings. `Tests`: 8/8.
- **Still uncommitted (pre-existing, not mine):** the whole day's S/F/A working tree, plus
  undocumented in-flight feature work (`StoreSettings` — DB table + service, DI-registered;
  `ProductUnit` entity + `Add_Product_Unit_Column.sql` + `UnitConverter.js`, *not* in the EF
  model yet; `CurrencyHelper`; Electron packaging + two new `*.md` files that break the
  "only WORKLOG" rule; a batch of new Arabic `.resx`). Flagged to the user — none of it is A15.
- **A15's payoff for F1:** `dotnet ef migrations add` now yields clean diffs. Whoever does F1's
  provider swap starts from a truthful snapshot.

### 2026-09-05 — A9 (test project)

Picked up after F2, confirmed with erp-94 (finishing A3) that it was independent of everything
in flight — a brand-new project, additive only, touches no file any other session had open.

- **A9** — see backlog row above for the full shape. `dotnet test Tests/Tests.csproj`: 8/8 pass.
- Added `Tests/Tests.csproj` to `ERP.sln` via `dotnet sln add`.
- Full solution rebuild (`ERP.sln`) after: 0 errors, same pre-existing warning set.
- **Not done:** the rest of A9's obvious next candidates — `POSCheckoutService`'s total-bound
  check (S2) and the full checkout transaction (S4) would need a much heavier harness (the real
  method pulls in `ICartService`/`IOrderService`/`IReceiptService`/`ICashDrawerService`/
  `ICheckoutIdempotencyGuard`/a DB transaction all at once) — left as a natural next test to add,
  not attempted here to keep this pass scoped to the three priorities the backlog row named.

### 2026-09-05 — F2 (PIN auth)

Claimed via cross-session message with erp-75 (who took F4 in the same exchange) once Q2 was
answered. Scope decision, confirmed with the user directly mid-task via a question: ship PIN
login now, defer the permission-matrix admin UI — it only means anything if live authorization
also gets rewired off the static `PermissionHelper` dict onto the DB `Permission`/`RolePermission`
tables (dead code today, per S12), and that rewire can lock out every user if the DB tables
aren't seeded to exactly match the static dict first. User chose "defer it."

- **F2 (PIN login)** — see backlog row above for the full shape of the change.
- **Found and fixed in passing:** `UserService.UpdateAsync` dropped `LastLoginAt` on every save
  (missing from its explicit field-copy list) — hit both the password and new PIN login paths
  identically. Added it. Also fixed a stray broken jQuery selector in `Login.cshtml`'s inline
  script left over from some earlier edit (`button[type="submit").ToString()')` — dead code,
  unrelated to PIN, but in a file I was already rewriting.
- **Real hazard caught before it shipped:** generating the EF migration for `PinHash`/
  `MustChangePin` bundled in months of unrelated, already-real schema drift the snapshot never
  captured (new `Receipts`/`CashDrawerSession` tables, `StockQuantity` int→decimal, etc. — logged
  as **A15**, flagged as affecting everyone, especially F1). Removed that migration rather than
  apply it. Confirmed with the user before proceeding, then hand-applied just the 2 needed columns
  via raw SQL against the dev DB (`sqlcmd`) — checked both columns were actually absent first,
  verified the BCrypt hash I was about to seed actually validates "0000" before writing it, used
  `Username='admin'` instead of the seed's assumed `Id=1` after discovering the real row is `Id=2`.
- **A16** — logged, not fixed: discovered the existing Users admin table's action buttons
  (Edit/Reset Password/Disable) are entirely unwired decoration, and `ResetPassword` is a stub
  that always reports success. Matched that existing convention for the new "Reset PIN" button
  (real backend, `UsersController.ResetPin`) rather than fixing the pre-existing dead ones too.
- Full solution rebuild at the end: 0 errors, no new warnings.
- **Not done:** the permission-matrix admin UI half of F2 (deferred per the user, see above);
  A15's bigger snapshot-reconciliation problem (out of scope for F2 itself, needs its own pass).

### 2026-09-05 — F4

Claimed via cross-session message before starting (erp-d0 took F2 in the same exchange, since
Q2 had just been answered and F2 was otherwise unclaimed). Hit one real snag mid-flight: this
SkiaSharp version (4.151.2, much newer than expected) hard-errors on `SKPaint.FakeBoldText` —
deprecated in favor of `SKFont.Embolden`. Confirmed the replacement via a scratch reflection
probe rather than guessing, which briefly left the shared build red; erp-d0 flagged it (blocking
their own `dotnet ef migrations add` for F2's PinHash column) and I fixed + confirmed green
within a few minutes.

- **F4** — see backlog row above for the full shape of the change.
- Before calling it done, actually rendered a test receipt (mixed Arabic/English, matching what
  a real Lebanese/Arabic-market store would put in `StoreSettings`) to a PNG via a temporary
  debug hook + throwaway console harness, and looked at it — this is exactly the kind of thing
  "it compiles" doesn't tell you, and there's no live printer or display in this environment to
  verify any other way. Confirmed correct Arabic glyph joining, correct RTL right-alignment,
  working bold (via `Embolden`), clean separators, no clipping. Reverted the debug hook and
  deleted the harness afterward — nothing test-only shipped.
- Logged A14 (pre-existing, separate duplicate order-based receipt text builder, also
  Arabic-incapable) rather than fixing it — genuinely out of scope, would touch a dozen-plus
  `OrdersController` actions.
- Full solution rebuild: 0 errors, 0 warnings (two transient failures during this session were
  build collisions with concurrent sessions' own `dotnet build` runs on the same `obj` folders,
  not code problems - resolved on retry both times).

### 2026-09-05 — A3

Picked A3 after coordinating over cross-session messaging with erp-75/erp-d0/erp-4a (asked what
each was on before starting — erp-75 had just finished A12 live, mid-edit, right as I was reading
the same file; erp-d0 was mid-A1/A10 already done, then moved to A5→F2; erp-4a had finished
S2/S3/S4/S5/S6/S8/S12 earlier and was idle). Confirmed A3 free before starting, announced it to
all three, got no objections.

- **A3** — see backlog row above for full detail. Verified each "duplicate" by grep before
  touching anything (usage counts, fully-qualified references, `.csproj` project-reference graph)
  rather than trusting the backlog's one-line description — this paid off twice: `General.cs`
  turned out not to be a clean duplicate at all (the real extension methods both files' callers
  actually use live in a third, differently-named file, `Entensions.cs`), and `Infrastructure/Common/`
  turned out to be an entire orphaned second project, not just two stray files.
- Deleted `Core/Data/ErpDbContext.cs`, `Infrastructure/Common/Helpers/Mapper/EntityMapper.cs`,
  `Common/Helpers/General.cs`, and the orphaned `Infrastructure/Common/` project as a whole.
  Full rebuild after: 0 errors, same warning set as before.
- **Deliberately did not touch the Tax duplication** (`Tax` entity x2 / `TaxController` +
  `TaxesController`) after investigating far enough to find it's not a simple duplicate: two
  fully independent stacks that route-collide at `api/taxes` (case-insensitive routing), one of
  which (`TaxRate`, the one the actual live UI page depends on) isn't even registered in the EF
  model and would throw at runtime if its repository were ever hit. See the A3 backlog row for
  the full trace. This needs a human product decision (which shape/UI survives, whether the
  seeded `Sales.Tax` data matters) — flagging rather than guessing and breaking someone's page.
- **Note on process:** at the start of this session, `WORKLOG.md` still said A12 was `TODO` while
  the fix was already sitting in the working tree (erp-75 hadn't logged it yet) — a reminder that
  this file can lag the actual code by a few minutes when sessions are running in parallel; worth
  a quick `git diff`/cross-session ping before trusting a `TODO` at face value, not just before
  starting big items.

### 2026-09-05 — A5 (+ A13 found)

Fourth pick for this session (after A1/A10 earlier). Coordinated with erp-75/erp-4a/erp-94 over
cross-session messaging first — all three confirmed `DashboardService.cs` was untouched and free.

- **A5** — see backlog row above. Rewired `GetDashboardStatsAsync` to real data via the
  already-existing `ISalesReportService`/`IOrderService`, instead of adding new data-access code.
  Deliberately left `TotalCustomersChange`/`TotalProductsChange` at `0` rather than inventing a
  number — `Customer`/`Product` have no `CreatedAt` to compute a real period-over-period count
  from (checked: neither inherits `BaseEntity`), and adding one is a schema change out of scope
  for a "wire up existing mock data" fix.
- **A13** — logged, not fixed: found while reading the rest of the file that every other method
  in `DashboardService.cs` is still mocked in the same way A5 was. Left as a separate backlog item
  since fixing it is roughly the same size of work as A5 itself, not something to fold in silently.
- Rebuilt `Application.csproj`: 0 errors, same warning set.
- Peers agreed on a division of remaining work: erp-75 takes F4 (receipt pipeline), I'm taking F2
  (PIN auth) next now that Q2 is answered; erp-94 is on A3; erp-4a is on A6. A2/A4/A7-A9/A11
  still open.

### 2026-09-05 — A12

Claimed via cross-session message to the two peers active at the time (erp-d0, erp-4a) before
starting; both confirmed no collision (erp-4a also confirmed the A12/S2 root cause independently —
it built `AddItemToCartWithTrustedPriceAsync` for exactly this purpose but forgot to rewire
`AddItemToCartWithCurrencyAsync` to call it). A fourth session (erp-94) joined mid-edit and asked
about this file; replied with current status once A12 was logged.

- **A12** — see backlog row above. Extracted `UpdateCartItemQuantityInternalAsync` so
  `UpdateCartItemQuantityWithCurrencyAsync` can actually apply its computed converted price
  instead of discarding it, mirroring the `AddItemToCartWithTrustedPriceAsync` pattern already
  established for S2. Public `UpdateCartItemQuantityAsync`'s behavior is unchanged (still passes
  `trustedUnitPrice: null`).
- Full solution rebuild: 0 errors.
- **Now four sessions total have touched this repo today** (this one, erp-d0, erp-4a, erp-94).
  Worth the user knowing the scale of concurrent activity, not just reading it in a log line.

### 2026-09-05 — Final consolidated review of S1-S12, F3, A1, A10

At the user's request, independently re-verified every DONE item from all three parallel
sessions by reading the actual current code (not just trusting each session's own log entry) -
S1-S12, F3, A1, A10. Also did a full merged-tree build.

- **Confirmed correct as described:** S1, S3, S4, S5, S7, S8, S9, S10, S11, S12, F3, A1, A10.
  For S4/S5 specifically, traced through that `ExecuteUpdateAsync` (S5's atomic stock deduction)
  and the ambient transaction (S4) actually compose correctly - both go through the same scoped
  `ErpDbContext` instance, so the atomic UPDATE genuinely participates in and rolls back with the
  surrounding transaction. For S3, confirmed the one call site is inside a try/catch that already
  returns clean JSON, so the middleware chain (S10) is never even involved for that path.
- **Found one real regression in S2** (not caught by the S2 session's own review) and fixed it —
  see the S2 backlog row above. `AddItemToCartWithCurrencyAsync` silently lost its currency
  conversion because it routed through the now-repricing-from-DB public `AddItemToCartAsync`
  instead of the new trusted-price path. Verified via `git diff` that this was a genuine
  regression (the method was untouched by S2's diff) and that it's a live, reachable call site,
  not dead code - `CartsController`'s currency-aware add-to-cart endpoint.
- **Found and logged one pre-existing, unrelated bug** as a byproduct of chasing the above:
  `UpdateCartItemQuantityWithCurrencyAsync` computes a converted price and then never applies it.
  Confirmed via `git diff` this predates all three sessions - logged as A12 rather than fixed
  inline, since it wasn't introduced by anything under review here and the correct fix involves
  a small design choice.
- **Reconfirmed a gap the sessions had already disclosed themselves, not something newly found:**
  S6's checkout idempotency guard is in-process (`ConcurrentDictionary`, one instance per running
  app process). Now that Q1 is answered "maybe/treat as yes" for multi-till, this guard will not
  catch a duplicate checkout submitted to a *different* till/process sharing the same database -
  each process has its own empty dictionary. Both the S6 backlog row and F1's row already say
  this; repeating it here because a consolidated review is exactly the moment this kind of
  "correct for the scope it was built for, insufficient for where the project is now headed" gap
  needs to be said out loud rather than left implicit in a footnote.
- One minor, harmless discrepancy: S8's backlog description says "granted the new/reused view
  perms to Manager too," but the actual grant gives Manager both `_View` and `_Manage` for
  Discounts/PaymentMethods, not just `_View`. Not a security issue (Manager already holds broad
  `_Manage` elsewhere), just the log undersold what the code actually does.
- Full solution rebuild after the S2 fix: 0 errors.

### 2026-09-05 — Open Questions answered (Q1, Q2, Q3)

User answered all three open questions:

- **Q1** — "maybe": some clients could run multiple PCs against a shared DB. Treated as "yes" for
  design purposes (safer default). This rules out plain SQLite for F1 (no real concurrent-writer
  story over a network share) — retargeted F1 at **PostgreSQL**. Also flags S6's in-process
  `ConcurrentDictionary`-based checkout idempotency guard as insufficient for a real multi-till
  deployment; it would need to move to the database.
- **Q2** — PIN auth for **all** roles, including SuperAdmin/settings/reports. F2 simplifies to a
  single PIN-based login path, no separate password flow to design/maintain.
- **Q3** — all existing data is test data, nothing live to migrate. No migration strategy needed
  for any schema or provider change, including F1's provider swap.
- Updated the Open Questions table and the F1/F2 backlog rows accordingly. F1 moves from
  BLOCKED (Q1) to TODO, but now needs replanning around PostgreSQL instead of SQLite before
  work starts.

### 2026-09-05 — S7

Coordinated with the third session (A1/A10) over cross-session messaging before starting, so it
knew to avoid `Web/Program.cs`/`Web/appsettings.json`; it picked A1/A10 instead and both logged
above once done.

- **S7** — see backlog row above for the full explanation. Short version: removed the committed
  secret and both hardcoded fallbacks, made both `Program.cs` and `JwtService` fail fast instead
  of silently signing with a known key, and set a fresh secret via `dotnet user-secrets` so this
  checkout keeps running locally without the old value anywhere.
- Two `dotnet build` runs collided transiently with the third session's own concurrent rebuild
  (`CS2012` file-in-use on `Infrastructure.dll`) — not a code problem, resolved on retry.
- Full solution rebuild after: 0 errors, same pre-existing warning set.
- **Not done:** F2, F4, F1 (blocked on Q1), and the remaining P2 items (A2-A9, A11) — all still
  open, none claimed by any session as of this entry.

### 2026-09-05 — Third parallel session: A1, A10

Joined as a third session alongside the S1/S9/S10/S11/F3 session and the S2/S3/S4/S5/S6/S8/S12
session (both already wrapped up by the time this session started — coordinated directly with
both over cross-session messaging rather than guessing from `git status`, since this repo isn't
using worktrees and all three sessions share one working copy). Picked P2 architecture items
confirmed by both peers to be untouched: `BaseRepository.cs`, `BackupSchedulingService.cs`.

- **A1** — see backlog row above. Deliberately scoped narrow: only deleted the try/catch/rethrow
  boilerplate, didn't touch the 280 call sites that catch it, and didn't add new exception types
  or retry logic — that's real design work (e.g. what should a unique-constraint violation surface
  as to the UI) better done as its own follow-up once something actually needs to catch a specific
  EF exception type.
- **A10** — see backlog row above. The method was already defensively coded (top-level try/catch/
  finally around almost everything); the gap was narrow — one `await` before the try — and the fix
  is equally narrow.
- Full solution rebuild after both changes: 0 errors, same pre-existing warning set as before.
- **Not done:** everything else in P2/P3 — A8 (`.gitignore`/11,918 tracked build files) is a
  reasonable next pick but is a big, visible diff (untracking thousands of files) worth flagging
  to the user before doing, rather than a quiet background change like A1/A10.

### 2026-09-05 — S2, S4, S6 (continuation of the S3/S5/S8/S12 session)

Continuation of the parallel session below, after the S1/S9/S10/S11/F3 session finished and
confirmed via timestamps (`Web/Program.cs` last written ~15 min prior, untouched since) that
it was safe to proceed into the checkout-flow items I'd deferred for explicit scoping.

- **S2** — traced the vulnerability to its actual root: `CartService.AddItemToCartAsync`
  persisted whatever price the caller passed, and three different call sites
  (`POSCheckoutService`'s direct-sale path, `POSController.HoldCart`, `CartsController.AddItem`)
  all forwarded client-supplied prices into it. Fixed at that single choke point instead of at
  each call site — it now always reprices from `Product.SellingPrice`, with a private
  `AddItemToCartWithTrustedPriceAsync` preserving `AddItemToCartWithCurrencyAsync`'s legitimate
  server-computed currency conversion. Bounded `POSCheckoutService`'s total-amount override to
  the greater of $1 or 2% of the recalculated total, rejecting anything past that.
- **S4** — wrapped `POSCheckoutService.ProcessCheckoutAsync` in a single
  `_dbContext.Database.BeginTransactionAsync()`. Verified first that every service touched in
  that method resolves the same scoped `ErpDbContext` (only `CacheService` uses a separate
  `IDbContextFactory` instance anywhere in the codebase, and it's not in this call path), so one
  ambient transaction actually covers all of it. Commits after the order/receipt/stock work,
  before the unrelated printer I/O. Receipt-creation failure still doesn't roll back the sale -
  kept that pre-existing behavior on purpose.
- **S6** — added a singleton `ICheckoutIdempotencyGuard` (`ConcurrentDictionary`-based atomic
  claim, 30s window) keyed on `CartId` when present, otherwise a signature of the checkout
  content. Rejects a duplicate submission outright; releases the claim on failure so a real
  retry isn't penalized. Flagged as in-process/single-instance by design — fine for the stated
  single-store deployment, but would need to move to the DB if Q1 ever comes back "yes, multiple
  tills share one database."
- Rebuilt the merged tree (both sessions' full set of changes together): 0 errors.
- **Still open:** S7 (JWT secret) — the other session flagged this as a deployment-process
  decision (user-secrets vs. env var vs. vault) rather than a pure code change, so left for the
  user to weigh in on directly.

### 2026-09-05 — S1, S9, S10, S11, F3

Ran in parallel with the S3/S5/S8/S12 session below — stayed on `Web/Program.cs`,
`Web/Middlewares/`, `Application/Services/Users/UserService.cs`, and the thermal-printer/F3
files, none of which that session's own note said it touched.

- **S1** — `ValidatePasswordAsync` now does a real `BCrypt.Verify`. Confirmed no plaintext rows
  could exist (the only creation path already hashed).
- **S9** — registered `AddInMemoryRateLimiting()` + `app.UseIpRateLimiting()`, so the
  already-configured `IpRateLimiting` appsettings section actually does something.
- **S10** — deleted the dead `GlobalExceptionMiddleware` (wrong response shape, never
  registered anyway); hardened and registered `ExceptionHandlingMiddleware` as the first
  middleware in the pipeline. AJAX/JSON gets `{success:false, message}`, message text only in
  Development; normal page requests rethrow to the existing dev/prod exception handling.
- **S11** — `builder.Host.UseSerilog(...)`: console + rolling daily file in `Web/logs/`.
- **F3** — see backlog row above for the shape of the change.
- Tried to seed a `Settings.Manage` DB `Permission`/`RolePermission` row (mirroring the pattern
  I'd assumed the app used) so the pre-existing `[RequirePermission("Settings.Manage")]` on
  `SettingsController` — which gates the new printer picker — would actually resolve for
  SuperAdmin. Got blocked generating the EF migration by a file lock from Rider's debugger;
  while waiting, the parallel session's S12 fix landed and revealed the DB `Permission`/
  `RolePermission` tables are dead — never read at runtime. Reverted the `ErpDbContext.cs`
  seed addition (no migration had been generated, nothing to clean up). `Permissions.All`
  (from the S12 fix) already covers `Settings.Manage` for SuperAdmin, so no further action
  was needed on my end.
- Rebuilt against the merged tree (both sessions' changes together): 0 errors.
- **Not done:** S2, S4, S6, S7 — left for explicit discussion (S2/S4/S6 are money/inventory
  correctness with real design choices; S7 needs a decision on secret storage e.g.
  user-secrets vs. environment variable vs. a vault, which is more a deployment-process
  question than a code change).

### 2026-09-05 — Parallel session: S3, S5, S8, S12

Ran in parallel with a session doing S1/S9/S10/S11/F3 — picked items touching none of
`Web/Program.cs`, `Web/Middlewares/`, `Application/Services/Users/UserService.cs`, or the
thermal-printer/F3 files, confirmed via `git diff --stat` before and after that those files
were untouched by this session.

- **S3** — `POSController.GetCurrentUserId()` now throws instead of defaulting to user 1.
- **S5** — atomic `TryDeductStockAsync` (EF Core `ExecuteUpdateAsync`) closes the stock race;
  `OrderService` aborts the order on insufficient stock instead of logging and continuing.
  Left a note under S4 that a multi-item cart can still partially deduct before a later item
  fails, since checkout still has no wrapping transaction (S4, untouched).
- **S8** — added `[RequirePermission]` to the 7 open controllers (`AppSettings`, `Carts`,
  `CodeLists`, `Discounts`, `ExchangeRates`, `PaymentMethods`, `Taxes`).
- **S12** — the real bug was worse than the backlog description: live authorization never
  reads the DB `Permission`/`RolePermission` tables (`AuthService.HasPermissionAsync` /
  `GetUserPermissionsAsync` are dead code — grepped, zero callers). Claims are built at login
  from the static `PermissionHelper.RolePermissions` dict, which had no `"SuperAdmin"` entry,
  so the seeded SuperAdmin user got **zero** permission claims and was locked out of every
  `[RequirePermission]` screen — a more severe version of the symptom S12 described. Fixed by
  adding `Roles.SuperAdmin` mapped to `Permissions.All` (reflection over every permission
  const, so it can't drift out of sync again). Left the dead DB permission tables alone —
  fixing inert seed data wouldn't have changed runtime behavior; that's F2 scope if the
  DB-driven `AuthService` path is ever wired up for real.
- Solution builds clean (0 errors, only pre-existing warnings).
- **Not done, deliberately deferred:** S2/S4/S6 (client-set pricing, checkout transactions,
  checkout idempotency) — all three are entangled in `POSCheckoutService.cs`/`OrderService.cs`,
  touch money/inventory correctness, and involve real design choices (e.g. how far a
  transaction should span across `OrderService`/`ReceiptService`/`CashDrawerService`, whether
  idempotency keys off cart state or a client-supplied key). Recommend planning those
  explicitly with the user rather than implementing silently.

### 2026-09-05 — Initial review

- Full read-through of the solution (~250 backend files, 45 controllers, 20k lines of Razor).
- Produced the P0/P2 findings above. **No code changed yet.**
- Scoped the four requested features (F1-F4); F1 blocked on Q1.
- Agreed direction on React: POS screen only, incremental (FE1).
- Created this file.
- **Correction to note:** an earlier claim that 11 controllers lacked `[Authorize]` was too broad —
  most carry `[RequirePermission]`, which does its own auth check. The real unprotected count is 7 (S8).

## 2026-09-26 — Demo data + client demo video

- `Infrastructure/Data/DemoDataSeeder.cs` (run with `--seed-demo` or `NEXPOS_SEED_DEMO=1`): "Cedar Market" sample store — 49 products (weight/pack/low/out-of-stock cases), 5 suppliers, 10 customers with debt ledgers, 3 staff, ~45 days of sales history (orders, receipts, cash-drawer shifts, drops), alerts and notifications. Idempotent, deterministic.
- `NEXPOS_DB_PATH` overrides the SQLite file; `NEXPOS_DEMO=1` swaps in `DemoPrinterTransport` (no-op) so demos can never print on real hardware.
- `tools/demo-video/` records the walkthrough with Playwright → mp4 (see its README).
- Fixed while recording: Customers list never loaded orders (0 orders / $0 spent for everyone) → `GetAllWithOrdersAsync`; Reports hub showed $0.00 (JSON casing `data.Today` vs `today`); Sales Report crashed because canvas ids collide with `window.<chart>` globals.
- Noticed, not fixed: default rate limit (100 req/min/IP) is easy to hit since each page load pulls dozens of static files; Sales Report payment-method breakdown is a stub (single "Cash" slice) and "Items Sold" is always 0; Cash-drawer "expected cash" counts on-account (debt) sales as cash; Suppliers page stat cards show 0.

## 2026-10-23 — One rule for printing: receipt printer or PDF, never a browser dialog

- **Rule:** fast actions (POS checkout, receipt reprints) go straight to the receipt printer chosen in Settings; every other print spot offers "Print on receipt paper" or "Download PDF". No `window.print()` anywhere.
- One content model, `Core/Printing/PrintDocument` (lines), rendered by `EscPosBuilder` as an ESC/POS job *or* a real PDF (SkiaSharp, same Arabic shaping), so paper and PDF can't differ. Reports are built in `Application/Services/Printing/ReportDocuments.cs`. Long raster jobs are sent in 1024-row bands.
- Endpoints (all in the existing controllers): `Orders/PrintReceipt` + `Orders/ReceiptPdf`, `Receipts/PrintReceipt` + `Receipts/DownloadPdf` (now a real PDF, was HTML), `CashDrawer/PrintZReport` + `ZReportPdf`, `Inventory/Print{LowStock,StockValue}Report` + `…ReportPdf`, `Products/StickerPdf`. Client side is `wwwroot/js/nexprint.js` (`data-nexprint-url` buttons) and `Views/Shared/_PrintMenu`.
- POS checkout: if the printer rejects the slip the toast now offers "Try again" / "Download PDF" instead of opening the HTML receipt in a new window.
- `PrintDirectReceiptAsync` no longer falls back to "any POS-looking printer, then the Windows default" - that default is often "Microsoft Print to PDF", which turned a failed print into a surprise PDF. It prints to the configured printer or reports failure.
- Stickers: desktop app unchanged (silent print to the chosen label printer); a plain browser downloads the labels as a PDF instead of opening the print dialog.
- Removed: Orders-list "print page" button, the "coming soon" PDF/Excel export stubs on the two inventory reports, unused `OrdersController.PrintReceiptFallback` (it created receipt rows - with a hard-coded cashier/payment method - as a side effect of printing).
- Also fixed: `locales/en.json` had `"addNotes"xx:` (whole English file failed to parse); `StockValueReport` view crashed on a `List<dynamic>` cast; dashboard "print receipt" button had no handler.
- Not changed: `POST /POS/PrintReceiptToUsb` (unused by any UI), the `Orders/Test*`/diagnostic print endpoints, `ReceiptService.GenerateReceiptPdfAsync` (still returns HTML; no caller left except its own interface).

## 2026-10-24 — AUD1: audit trail — every action recorded, for support and maintenance

**What it records** (Admin sidebar → *Audit Log*, `/{lang}/AuditLogs`; permission `AuditLogs.Read`, Admin + SuperAdmin): who (user, role), when (UTC, shown in local time), from where (IP, computer name, app build, browser) and what — in six kinds:
- **Data change** — every create / update / delete / soft-delete of *any* record, with **field-by-field old → new values**, the record's name (`Product 'Milk 1L' (#12)`) and a one-line description. Captured by EF interceptors, so a feature added next year is audited without anyone remembering to log it.
- **Request** — every page view / API call: endpoint, route, query + form fields + JSON body (redacted), status, duration, redirect target, referer. Every row of one click shares a **request id** (the one the error page already shows as "Request ID"; also sent as the `X-Request-Id` response header).
- **Security** — sign-in (with method), **failed sign-in with the precise reason** (unknown user / disabled / wrong PIN — the user still only sees the generic message), sign-out, PIN reset/change (actor ≠ target is visible: "admin reset cashier1's PIN"), refused PIN change, **access denied** (which permission was missing).
- **Business** — sale completed (order, receipt, total, items, payment, drawer session), sale failed / rolled back, sale blocked by the license, receipt not created, print / print failed, PDF generated, audit export.
- **System** — app started (build, OS, license), "stopping" (clean shutdown only — a *Started with no Stopping before it* = the previous run was killed/crashed), migrations applied, backup created / failed / restored / deleted / cleanup, seeding, audit purge / recovery. Background work is filed under a named actor (`System:BackupScheduler`).
- **Diagnostic** — every warning/error the app logs (Serilog sink), stamped with the user + request that caused it. This is what catches the many controllers that swallow an exception and answer HTTP 200 `{success:false}`, which the request log alone reads as a success.

**Design decisions worth knowing**
- **Own database file**, `%LocalAppData%\NexPOS\nexpos-audit.db` (WAL mode), *not* the business DB: SQLite has one writer, and a read-then-write transaction (the checkout) fails immediately with "database is locked" if another connection writes mid-way — audit writes next to every request would have made sales fail at random. Side benefits: **a backup restore cannot erase the history** (verified: restore → data rolled back, audit rows kept, the restore itself logged), the business DB/backups stay small, and support can be sent one file. Not included in backups. `NEXPOS_DB_PATH`/`NEXPOS_AUDIT_DB_PATH` redirect it (a redirected test DB gets its own `*-audit.db`, so tests can't pollute the real trail).
- **Append-only**: nothing in the app updates/deletes an entry; no soft-delete flag; the old API (`/api/AuditLogs`, which let any caller forge entries and returned raw `User` rows) is gone. Only the opt-in retention purge removes rows, and it is itself logged.
- **Never blocks or breaks a sale**: entries go through an in-memory queue to one background writer (batched). A failed write is retried, then spilled to `…\audit-fallback\*.jsonl` and replayed on the next start. Rows produced inside a transaction (the POS checkout) are held until the commit and **dropped on rollback**, so a failed sale leaves no phantom "created order" rows.
- **Hard-kill safe**: Electron kills the server without a graceful shutdown, so for every non-GET (or failed) request the middleware waits — max 2 s — until its entries are on disk (≈ no measurable cost; the browser already has its response). Verified by killing the process right after an action: the row survived. Reads keep the batched path (a page view in the last ~75 ms before a kill can be lost).
- **`ExecuteUpdate`/`ExecuteDelete`/raw SQL bypass EF's change tracker** — the stock deduction at checkout is one — so a command interceptor records any INSERT/UPDATE/DELETE issued outside SaveChanges (`BulkUpdate Product #1 [StockQuantity, UpdatedAt]: 1 row(s)`, with the SQL and parameters). New call sites are covered automatically.
- **Secrets are never written**: names matching password/pin/hash/token/secret/salt/api-key… (and `[AuditSensitive]` properties, and settings rows whose key looks secret or `IsEncrypted`) become `[REDACTED]` in entity diffs, query strings, form fields and JSON bodies; "that it changed" is kept (`PinHash [REDACTED] → [REDACTED]`), "to what" is not. Flags like `MustChangePin` stay visible. Verified by scanning a full export for every PIN typed during the test run. `[AuditIgnore]` drops a property entirely.
- **Not logged by default** (`Audit:ExcludedPaths`): static files, `Notifications/GetUnreadCount` polling, POS search-as-you-type (`SearchProduct`, `AutocompleteProducts`, `SearchProductsForSelect2`), and the viewer's own AJAX calls. Data changes/errors raised while serving them are still recorded. Config lives in `appsettings.json` → `Audit` (`CaptureRequestBody`, `MaxBodyBytes`, `RetentionDays` — **0 = keep forever, the default**; excluded paths listed there are *added* to the built-ins).

**Using it**: filter by time / user / type / result / severity / record type / record # / action / free text; click a row for the diff + request details; from there *Everything in this request*, *History of this record*, *Everything by this user*; *Export CSV* (UTF-8 BOM, up to 100 000 rows, spreadsheet-formula-safe). Deep links: `?correlationId=…&entityType=Product&entityId=12&userId=3&search=…`. For support: the client sends the CSV, or `nexpos-audit.db` **plus its `-wal`/`-shm` files**.

**Code map**: `Core/Auditing/` (contracts, `AuditRedactor`, `AuditRequestRules`), `Core/Entities/Logging/AuditLog.cs`; `Infrastructure/Auditing/` (`AuditEntityDescriber` = diff/labels/redaction, the three interceptors, `AuditTrail` = queue + writer, `AuditDbContext`, `AddAuditTrail()` DI wiring); `Application/Services/Logging/` (query service, CSV, hosted writer + retention); `Web/Middlewares/AuditRequestMiddleware.cs`, `Web/Services/{HttpAuditContext,AuditSerilogSink}.cs`, `Web/Controllers/AuditLogsController.cs` + `Views/AuditLogs`, `wwwroot/js/Pages/AuditLogs`, `css/pages/auditlogs.css`. Explicit events are in `AuthService`, `UserService`, `POSCheckoutService`, `BackupService`, `LicenseEnforcementMiddleware`, `BaseController` (print/PDF), the `[Require*]` attributes (denials) and `AccountController` (logout).

**Operational notes**
- **`dotnet ef` now needs `--context ErpDbContext`** (there are two DbContexts; `BUILD_NEW_INSTALLER.md` updated). The audit schema is self-managed (`PRAGMA user_version`), never a migration.
- Migration `RemoveLegacyAuditLogs` drops the old, never-written `AuditLogs` table from the business DB.
- The `IAuditTrail` contract for new code: `trail.LogSecurity / LogBusiness / LogSystem(...)`. Don't log secrets in `details`; keys are redacted by name but values under innocent names are not.

**Verified**: 106 new tests (interceptors incl. rollback / abandoned transaction / detached update / secrets / bulk writes, redaction, writer durability + fallback replay + urgent flush, DI wiring — it caught a real double-registration bug — queries, CSV); full suite 217/217. End to end against a real instance on throwaway DBs (:5099): sign-in/PIN change, category CRUD, user creation, cashier denied, sale + failed sale (rollback), backup → change → restore, hard kill + restart; secret scan of the export; browser check of the page in EN and AR/RTL (found + fixed: Apply button disabled by `site.js`'s global submit handler; RTL scrambled timestamps). Overhead ≈ 0.06 ms per SaveChanges.

**Noticed, not fixed**: (1) restore doesn't clear in-memory caches, so e.g. the category list keeps showing rows the restore removed until restart; (2) `GET /POS/GetProducts` returns ~15 MB (images embedded in the JSON); (3) 4-digit PIN login has no lockout — failed attempts are now visible in the log, but nothing throttles them beyond the IP rate limit; (4) `BackupSchedulingService` throws `TaskCanceledException` from its start-up delay on shutdown (host logs a fatal "BackgroundService failed"); (5) `BackupEntity.CreatedBy` is still the hard-coded `"System"` (TODO in code) — the audit row has the real user; (6) the in-flight `AddSupplierDebtTracking` migration logs "`PRAGMA foreign_keys = 0` cannot be executed in a transaction" on a fresh database.

**Follow-up — first look at the real log (same day)**: the first failure the audit log showed was `POST /en/Suppliers/GetSuppliers → 405`. `updateSupplierStats()` (`Suppliers/Index.js`, wired to the table's `drawCallback`, so it runs on *every* draw) POSTed a JSON body to an `[HttpGet]` action: a false "Failed" entry per draw, and all four stat cards stuck at 0 (the old "Suppliers stat cards show 0" note, 2026-09-26). Fixed there (GET + query string); verified in a browser: cards 0 → 3 / 3 / 0 / 3, no failed request. The entry itself had everything needed to diagnose it (`referer` = the page, `body` = the call, status = the verb mismatch). Then smoke-loaded all 21 main pages in headless Chromium and compared with the audit log — the two agreed exactly. The only other recurring failure: **`GET /Notifications/GetRecentActivity → 404`** on every Notifications page load — `Views/Notifications/Index.cshtml` calls an endpoint that doesn't exist in `NotificationsController` (pre-existing). Not fixed: removing the call vs. implementing the panel is a product call (the audit trail could now feed a "recent activity" list). Also polished the details dialog: request / sign-in / error entries no longer show an empty "What changed" section or a "Record: Http" card. Recurring false failures like these inflate the "Failures & denials (24h)" card, so it's worth clearing them.

**Follow-up — receipts lost after midnight (found from a request id the user pasted, `0HNPH9D6DLMST:00000092`)**: a checkout at 00:27 sold fine but got **no receipt and printed nothing** — `SQLite Error 19: UNIQUE constraint failed: Receipts.ReceiptNumber`. The audit rows for that one request told the whole story (sale `SaleCompleted … receipt none`, `ReceiptFailed`, `PrintFailed`, the stack trace). Cause (pre-existing, not from the audit work): `ReceiptRepository.GenerateNextReceiptNumberAsync` looked for "today's receipts" with a window on `ReceiptDate` built from **local** `DateTime.Today`, but `ReceiptDate` is stored in **UTC** — so between local midnight and the UTC offset (00:00–03:00 in UTC+3; the evening in UTC-) it never saw the day's earlier receipts and offered `RCP-yyyyMMdd-001` again. Every sale after the first of the day lost its receipt. Fixed: the next number is one more than the highest sequence already used with that `RCP-yyyyMMdd-` prefix (numeric; deleted/void rows count because the unique index covers them; malformed numbers ignored; no time zones involved). This also fixes `…-1000` repeating after `…-999` (string ordering) and a deleted latest receipt colliding. `Tests/Repositories/ReceiptNumberTests.cs` (9 tests; 6 failed on the old logic). Reproduced end to end on the old build at 00:42 (3 checkouts → receipts 1, none, none) and fixed on the new (001, 002, 003). **Not done:** a retry when two checkouts generate the same number at the same instant (several tills on one DB) — it needs the failed Added entities detached before retrying; the audit trail would show it as `ReceiptFailed`. **Same family, not touched:** `DashboardService` builds its today/month windows from local `DateTime.Today` against UTC-stored dates (headline figures are off by the UTC offset), and the order number's date part is UTC (`ORD-000005-20261023` at 00:27 on the 24th) while the receipt's is local. An order that already lost its receipt has none stored; reprinting it from Orders still works (the printer builds one from the order).

## 2026-10-25 — Voiding a receipt now reverses the whole sale

**Problem (found from the user's screenshots):** Orders page said 7 orders / $45.07, Receipts page said 5 valid / $35.48. Voiding a receipt only set `IsVoid` on the receipt — the order stayed `Delivered` (still counted as revenue), stock stayed deducted, a debt sale stayed on the customer's account. The $9.59 gap = one voided receipt ($5.20) + `ORD-000005` ($4.39), which lost its receipt to the after-midnight numbering bug above.

**Rule now:** voiding a receipt and cancelling an order are the same event, done by `Application/Services/Sales/SaleReversalService` (`ISaleReversalService.VoidReceiptAsync` / `CancelOrderAsync`) in **one transaction** (same pattern as checkout; a failed step rolls everything back — tested):
- all non-void receipts of the order are voided; order → `Cancelled` (chosen over `Returned`: a void is a mistaken sale; `Returned` stays a manual status)
- stock goes back — the quantity the sale deducted (`WeightOrVolume` if set, else `Quantity`) via the new atomic `IProductRepository.RestoreStockAsync`; POS cache cleared
- a debt sale comes off the customer's account: `ICustomerDebtService.ReverseSaleAsync` adds a negative `CustomerDebtTransactionType.SaleReversal` entry (new enum value, stored as int, no migration; shown as "Sale reversed" on the customer page). Idempotent.
- the open drawer stops expecting the money: `CashDrawerService` (expected cash, close totals, session summary) ignores `Cancelled`/`Returned` orders. A *closed* session's stored totals / Z-report are a snapshot and are not rewritten.
- audit: `ReceiptVoided` / `OrderCancelled` business events (plus the usual row-level diffs).
- an order that was already `Cancelled`/`Returned` is not reversed twice: cancelling it again is refused; voiding its receipt only voids the receipt. (Orders someone cancelled by hand before this never had their stock returned — nothing guesses at that now.)

**Entry points:** `Receipts/VoidReceipt` (and `ReceiptService.VoidReceiptAsync`, which now delegates, so there is no flag-only path left) and `Orders/EditStatus` with status *Cancelled*. `OrderService.UpdateOrderStatusAsync` now refuses to set `Cancelled` itself and refuses to reopen a cancelled order. The void dialogs' warning/success texts (EN + AR) say the order is cancelled and stock returned. `EditStatus.cshtml` gained a model-level validation summary — errors on that form were never visible before.

**Reports:** cancelled/returned orders are now excluded from `ReportService` (all 14 queries, via one `SoldOrders` property), `SalesReportService` (7 queries) and the customer list's orders count / total spent — otherwise a cancelled sale would have kept showing up there. Dashboard and the Orders cards already excluded them.

**Verified:** 14 new tests (reversal, weighed goods, no-receipt order, debt once only, double void/cancel refused, rollback, audit, status guard, drawer); full suite 241/241. End to end on a throwaway instance (:5099): cash sale → void (stock 296→300, orders card 1 delivered/$2.00 → 1 cancelled/$0.00, second void refused); debt sale → cancel from Orders (stock 118→120, balance $3.80→$0.00, receipt void); reopen refused with the message shown; normal status change still works; audit rows present.

**Not done / noticed:** drawer "expected cash" still counts debt/card sales as cash (existing TODO); `QueryOptimizationService`'s order stats and the Z-report order list don't filter cancelled orders; a void after the drawer was closed doesn't adjust that closed session; if a sale was rung up past available stock (cashier override clamps stock at 0), restoring adds back the full quantity.

## 2026-11-12 — Owner phone app reads the encrypted shop copy (phase 2)

**Why:** every connected till now sends its data end-to-end encrypted, so the cloud could not answer any read (`/lookups` returned 409
`encrypted_copy`). The phone app could add things but showed nothing. Done per `docs/online/PLATFORM.md` 5b, phase 2.

- **Cloud:** `GET /owner/v1/rows` (one page of a table's ciphertext after a cursor) and `GET /owner/v1/row-ids` (for deletions), same
  sign-in / own-shop / plan rules as every owner read (`OwnerReadEndpoints`, `MirrorStore.ReadEncryptedRows`). 9 new tests
  (`OwnerEncryptedReadTests`): ciphertext only, paging and resume, changed row returned again, deletions, isolation between shops, bad table
  or cursor, lapsed plan.
- **Phone (`mobile/`):** unlock with the recovery code (`lib/crypto/shop_key.dart`, checksum + AES-256-GCM, same format as `Sync/DataKey.cs`),
  `ShopData` pulls and decrypts into memory (only the columns the screens use), screens **Today / Sales / Stock / Debts** (layout from the
  design preview), add-forms take their lists from the decrypted rows. Key and rows are dropped on sign-out. 53 Flutter tests, including
  a row and a recovery code produced by the C# code. Android: debug builds allow http for LAN tests, backup off.
- **Till:** Settings > Online > "Recovery code" card (show on demand, copy, print, hide), EN and AR, 3 tests.
- **Cloud portal:** the phone-login hand-over (and its WhatsApp text, EN + AR) now tells the owner where to find the recovery code; the till
  page labels an encrypted copy and says nobody can recover it. 2 tests. Cloud suite 205/205.

**Not done:** changes sent from the phone are still readable JSON in transit through the cloud (5b item 2); no on-device cache (re-read at each
start); release APK still uses the debug signing key; never run against a real cloud with a real phone (that is the next test); iOS not built.

## 2026-11-12 (later) — Phone: sealed changes, stock edits, reports, pages, app lock, alerts (phase 3)

**Why:** the owner asked for the next set: tap a sale to see its items, fingerprint lock, reports, customer and product pages, encrypt what
the phone sends, edit products and adjust stock from the phone, and push notifications.

- **Phone to till is now end-to-end encrypted** (closes `PLATFORM.md` 5b item 2). The phone sends `{ "enc": "e1..." }` = AES-GCM of
  `{ k: idempotency key, body }` bound to the kind of change; the cloud stores and forwards it blind (`OwnerEndpoints` is unchanged: it
  never looked inside). The till (`OnlineCommandService`, `CommandSeal` in `Sync/Commands.cs`) opens it, **refuses anything unsealed once a
  key exists** (so the cloud cannot forge a change either), refuses a replay of the same `k` under a new command id (`CommandLedger`
  keeps outcomes by `k`), and seals its answer to the command id so product names, quantities and refusal reasons are unreadable in
  the cloud. `RowCipher.Seal/Open` are the generic primitives. Phone: `ShopKey.seal/open`, `ChangeSeal`. 6 cloud tests
  (`CommandChannelTests`: sealed apply with nothing readable stored, unsealed refused, wrong key / swapped kind refused, replay run once,
  sealed refusal), plus a vector made by Flutter that C# opens and one made by C# that Flutter opens.
- **New change kinds on the till:** `product.update` (name, prices, minimum, on-sale; only what is sent changes, price tiers and pack
  settings are kept) and `stock.adjust` (`add`, `remove`, and `set` = a count, worked out against the stock at that moment, written to
  product history with the phone user's name). Cloud routes `/owner/v1/product-edits` and `/stock-changes`. 9 handler tests.
- **Phone screens:** tap a sale (items, customer, what is still owed), customer page (balance, ledger, purchases), product page (stock,
  margin, 30-day sales, edit, adjust stock), **Reports** in the Sales tab (7/30 days, best sellers, payment split, busiest hours, estimated
  profit from current cost prices), all worked out on the phone. Shop data now also keeps ReceiptItems, CustomerDebtTransactions and a few
  more columns.
- **App lock** (fingerprint / face / phone PIN; `local_auth`): asks at start and after 30 s away, hides the app from recent apps
  (`FLAG_SECURE`), switching it off also asks.
- **Alerts** (new sales, products running low, answers to changes): the phone checks about every 15 minutes in the background
  (`workmanager`), decrypts what changed and posts a local notification. Counts only by default; names and amounts are opt-in.
  **This is not FCM/APNs push**: no server pushes to the phone, so no third party learns anything, but Android decides when it runs and it
  is never instant. A true push needs a Firebase project owned by the provider (see below).
- **Tests:** Flutter 121 (was 61), cloud suite 211, handler tests 17.

**Not done / know:** old phone app builds cannot send changes to an updated till (the till refuses unsealed changes, by design). Alerts need
the app to have been opened once (key in secure storage) and run only while signed in with the shop unlocked. iOS background checks are
less frequent and the iOS side is untested/unbuilt. A real push (instant) needs: a Firebase project, `google-services.json`, a sender in the
cloud, and the till pinging the cloud on new data; the message would be content-free ("something changed") and the phone would then fetch.
Release APK still debug-signed.

## 2026-11-12 (evening) — Phone: staff logins with limits, cash drawer, Arabic amounts, "Sold by" list

- **Staff logins with limits.** Each phone login now has a role: **Owner** (everything), **Manager** (sales, stock, customers and debts; can add
  and edit; no profit, cost prices or cash drawer), **Staff** (sales and stock, read only). Picked in the portal when adding a login and
  changeable later (`Pages/Clients/Details`: "What can they do?", "Set role"; changing a role signs that phone out so it applies at once).
  `OwnerUser.Permissions` (flags `OwnerPermissions`; migration `AddOwnerPermissions` for SQLite and SQL Server, existing logins default to
  everything). **The cloud enforces it**: a table a login may not read is never sent (`/rows`, `/row-ids` answer 403 `forbidden`), a change it may
  not make is never queued (`/customers` etc. 403), and a limited login sees only the changes it made itself. The phone asks only for the tables it
  may read, skips one the cloud refuses, hides tabs/rows/buttons it cannot use, and shows the role in Manage. 7 + 2 cloud tests, 13 phone tests.
  **Limit to know:** a row is one encrypted blob, so limits work per table. Cost prices live in the Products table, so a login that can read stock
  can in principle read costs; Manager/Staff have them hidden in the app only. The cash drawer, orders and users tables are withheld from them
  for real.
- **Cash drawer** (phone, read only; needs the financial permission). Today shows a row; the page shows what the drawer should hold now
  (opening cash + sales rung up in the session - cash taken out), the sales split by payment method, cash drops, and every past shift with
  counted vs expected and how far off it was. Worked out as `CashDrawerService` does. **The till counts every sale as cash** when it works out
  "expected" (existing TODO in `CashDrawerService.CalculateExpectedCashAsync`), so card sales are inside that figure; the page says so.
  The phone now also keeps the tables `CashDrawerSession`, `CashDrop`, `Orders` (a few columns) and `Users` (names). Table names are singular
  for the first two; the cloud rejects unknown table names, which is how a wrong guess showed up.
- **Arabic amounts**: digits after an Arabic letter are read as Arabic numbers and the `$` in front was left behind ("15.07$"). Amounts are now
  wrapped in an invisible left-to-right isolate when the app is in Arabic (`isolateAmounts`, also in alerts).
- **Sold by** on the add-product form is a list of the till's seven units (Piece, Kilogram, Pound, Liter, Gallon, Box, Pack), stored as the same
  keys the till uses; Arabic names and short forms after quantities.
- Bug found by the new tests and fixed: the drawer page crashed on a shift with no cash drops (sorted an immutable empty list).

**Not done:** staff cannot be added from the phone (the provider adds them in the portal, on the owner's request); the cash drawer cannot be
opened, counted or closed from the phone (read only); the till's "expected cash" still counts card sales as cash.

## 2026-11-26 — Cloud admin portal: "glass console" redesign with an opening animation

**Why:** the owner asked for the admin panel to look futuristic, with a lot of motion: start on the cloud logo with its eyes winking, zoom
smoothly into it while the site appears, and animate every number and graph; glass look.

- **Look** (`Cloud/wwwroot/cloud.css`, rewritten): dark navy room, frosted-glass cards, the rail floats as a glass panel; light comes from
  the logo (periwinkle #6D8DF0 frame, teal #3DDBCB eyes). Every class name of the old light theme is kept, so pages and tests did not change
  shape. Card titles are small mono capitals; big numbers use a white-to-teal gradient. The connection slip stays paper on purpose.
- **Opening** (`Cloud/wwwroot/fx.js` + markup in `_Layout.cshtml`): the cloud draws itself, eyes pop open, blink, the right one winks while
  the cloud tilts, then the cloud becomes a window onto the page (an SVG mask hole) and the camera flies in through it (~4.5 s). Plays once
  per browser session and again after each sign-in (the login page clears `sessionStorage["coduo.intro"]`); add `?intro` to any admin
  address to replay it. A click, key or scroll skips ahead. Reduced-motion users get no intro and no animation at all.
- **Motion on every page:** blocks glide in as they scroll into view; numbers count up (dates are left alone); bars grow, meters fill, the
  24-hour strips light up cell by cell; a line with a glowing "now" dot is drawn over the contact chart; a star field reaches for the
  pointer; glass edges light up near the pointer; the rail highlight slides between links (and from the last page's link); the logo's eyes
  follow the pointer and close while a password is typed; a ticking console clock; toasts slide in and out.
- **Dashboard markup:** a ring gauge (% of clients online) beside the big number, and a donut for Online plans (replaces the stacked bar).
- **Safety:** `<head>` sets `html.fx/fx-wait/fx-intro` before the first paint; if fx.js has not run after 2.5 s the page shows as it is.
  Print shows every block. Trap found while testing: the page class must not be called `intro` (the overlay's `.intro {display:none}`
  matched `<html>` and hid the whole page); it is `fx-intro`.
- Checked in a browser on a throwaway Cloud (port 5199, scratch DataRoot, demo data): sign-in, the opening frame by frame, Clients,
  Finance, Licences, client and branch pages, New client, phone width, reduced motion; no console errors. `Cloud.Tests`: 395/395 pass.

## 2026-11-26 (later) — Light mode, livelier logo face, and the React provider console (/console)

**Why:** the owner wanted a light mode, a cloud face that follows the cursor more, and then said the Razor portal felt buggy moving
between pages (full reloads; cards sometimes appeared at once instead of one after the other) and asked for React.

- **Light mode** (both portals): `cloud.css` colours go through channel variables (`--hi`, `--fg-rgb`, `--line-rgb`, `--deep-rgb`,
  `--well-rgb`) plus a `[data-theme="light"]` block. Switch in the rail (floating on sign-in), remembered per device
  (`localStorage["coduo.theme"]`), dark by default; the new theme spreads in a circle from the button (View Transitions).
- **Logo face:** eyes move up to 8/6 units toward the pointer and the whole cloud leans/turns (`[data-face]`), eased per frame.
- **React console** — new folder `cloud-console/` (Vite + React 19 + TypeScript + react-router + TanStack Query + motion), built into
  `Cloud/wwwroot/console/` (`npm run build` in cloud-console; the built files are committed so a publish always ships them).
  Served at `/console` by `MapFallbackToFile("/console/{**path:nonfile}")` in Program.cs (no-cache, public files: all data comes
  from the admin API). Signs in through `/api/admin/v1/auth/login` like the phone app (token in `localStorage["coduo.console.token"]`),
  so the API security did not change. Every page of the old portal: Clients dashboard, client (subscription, branches, licences,
  payments, menu, phone logins, details, history), branch (link slip, disconnect, resync, disable, rename, tokens, uploads, remove),
  New client, Licences (issue/renew, link, record, import), Finance (period, KPIs, chart, budget, breakdowns, renewals, forms, list, CSV).
  The rail, background and stars never reload; pages fade; cards enter in order from one motion timeline (`Stagger`/`Item` in fx.tsx),
  which fixes the "some cards show at once" bug. Numbers count up, charts/rings/donuts draw, the opening is a React port.
- `/admin` (Razor) stays as it was, with a "New console (React)" rail link, until the owner approves switching `/admin` to the console.
  `robots.txt` hides `/console`. The menu editor accepts the console token (`?from=console`).
- Found and fixed: duplicate `id="phone"` on the client page (logins heading vs phone field; the Razor page still has it).
- Checked in a browser on a throwaway Cloud: sign-in, opening, every page, page changes, add months, payment, phone login, new client
  with link slip, light mode, back button, phone width, menu editor from the console; no errors. `Cloud.Tests` pass.

## 2026-11-28 — Console: every online menu in one place, and dishes imported from Excel (provider only)

**Why:** when a client asks the provider to fill their menu, the provider needs to open any menu quickly and bring in a whole list of
dishes from Excel. Only the provider (admin console) gets this; owners do not.

- **Online menus page** (`/console/menus`, rail entry): every client with Online or a menu, with status (live, offline, not published,
  no menu yet), dishes and sections, last change, and per row Open editor (the existing editor, as that client), Import, and a preview
  link that works before publishing. Search and filters (published, not published, no menu yet, offline, no dishes).
- **Import from Excel** (`cloud-console/src/MenuImport.tsx`, also on the client page's Online menu card): download a template made for
  that menu (its sections in a dropdown, a price column per order type, a Guide sheet), choose the filled file, then a **review popup**:
  totals (dishes, sections and new ones, to add, problems), every dish by section with its status, each one editable or removable
  (every change is checked again by the cloud), a Problems filter, then a confirmation; only then is anything saved.
- **Server:** `Cloud/Services/MenuSpreadsheet.cs` (ClosedXML 0.105.1, the version the POS product import uses) and
  `Cloud/Api/AdminEndpoints.Menus.cs`: `GET /menus`, `GET /clients/{id}/menu/template`, `POST /clients/{id}/menu/import` (check the
  file), `POST /clients/{id}/menu/import/rows` (check or, with `apply=true`, save the reviewed rows). Same section + name updates a dish;
  POS dishes keep their name, price and section; new sections are saved before their dishes in one transaction run through the
  execution strategy (SQL Server retries). Menu creation moved to `MenuRules.CreateAsync`, shared with the editor. Documented in
  `docs/online/admin-api.md`.
- Tests: `Cloud.Tests/MenuImportTests.cs` (check then apply, review edits, updates and POS dishes, template, listing, refusals, no
  access without the admin token). Checked in a browser on a throwaway Cloud with a real workbook: list, review, edit, remove,
  confirm, result in the editor; desktop, phone, light mode.
- Not done: the old Razor `/admin` portal has none of this (the console is the one going forward); no export of an existing menu to
  Excel yet (re-importing the same file is safe: it changes nothing).

## 2026-11-30 — Users page: people hand out only the permissions they hold

**Why:** a manager adding a user could give them any role, including one with more access than the manager has (and anyone with
`Users.Manage` could build such a role). Permissions stay per role (no per-user grants); the rule is now "only what you hold yourself".

- **Roles:** a role can be created or edited only with permissions the signed-in user holds, and a role that already grants more than
  they hold can be neither edited nor deleted by them (403 `role_beyond_own_access`). SuperAdmin holds everything, so is unaffected.
- **Users:** a new or edited user can only be given a role within your access (400 on `roleId`), and a user whose role grants more than
  you hold cannot be edited, enabled/disabled, given a new PIN or deleted by you (403 `user_beyond_own_access`) - no taking over a
  bigger account by resetting its PIN.
- Shared checks in `RoleAccessService` (`HeldByAsync`, `CanHandOutRoleAsync`, `CanManageUserAsync`, optional `actorId` on role
  create/update/delete; null = startup/tests, unrestricted). Used by the JSON API and by the old Razor `UsersController`, so that page is
  no way around it. `RoleDto` and `UserDto` carry `withinYourAccess`.
- **React:** the user form lists only roles within your access (with a note when some are hidden); out-of-reach users have no action
  buttons (note under the table); the role editor greys out permissions you don't hold (the group box ticks only yours) and opens a role
  beyond your access read-only, with no delete.
- **Found and fixed:** the built-in Admin role never had `Settings.View`, which Manager has, so under this rule an Admin could not give
  out the Manager role. Added to Admin's defaults, plus a one-time grant on existing installs (`RoleDefaultsGranted.AdminSettingsView`).
- Tests: 4 API tests in `Tests/Api/Users/UsersApiTests.cs`, 4 client tests in `users.test.tsx`. Whole .NET suite: the only failures are
  the 30 PDF/printing/cloud tests that fail identically without this change on a Linux container (no Windows drawing, no network).

## 2026-12-15 — Extra PCs and branches, phase 1: prices and limits

Plan and decisions: `docs/online/BRANCHES-PLAN.md`.

- **No user limit on any plan.** `UserLimitGuard`, `PlanLimitException`, `plan_user_limit` and `maxActiveUsers` are gone, on the API and the old Razor page.
- **A Basic key can cover several PCs** (`PlanRules.BasicSeats`/`EffectiveSeats` removed): `LicenseCodec`, Coduo Studio, `LicenseIssuer`, the console, the admin phone app.
  Older builds read such a key as 1 PC, so update the shop first.
- **Yearly prices** in `Common/Licensing/PlanPrices.cs`, shown in Coduo Studio and in the console's issue form (`GET /licenses/prices`).
- Not done on purpose: the landing page. A second PC still cannot sell (the server listens on `localhost` only); that is phase 2.

## 2026-12-15 — Extra PCs and branches, phase 2: the second PC works (not yet tried on two real PCs)

Design and what was tried: `docs/online/STORE-SERVER.md`, section 8. Replaces the till cookie, `/app/pair-till` and `TillGate`.

- **Main PC** (`Web/ShopNetwork`): encrypted port 5643 that the owner turns on, the gate in front of everything, print jobs per PC.
- **Extra PC** (`Web/ExtraPc`): the same `Web.exe` as a connector without a database; `electron-main.js` restarts it on exit code 75 when its role changes.
- **Migration `PcOfSale`:** `PcName` on receipts and drawer sessions.
- For trying two copies on one PC: `NEXPOS_SHOP_PORT`, `NEXPOS_SKIP_FIREWALL=1`, separate data folders.
- Landing page unchanged until two real PCs have sold.
