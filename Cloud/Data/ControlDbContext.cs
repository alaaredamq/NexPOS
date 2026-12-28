using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Cloud.Data;

/// <summary>
/// The control plane's own database: who the clients are, what they have paid for, which tills may connect.
/// It holds NO shop data; that lives in one mirror file per site (see MirrorStore).
/// </summary>
public class ControlDbContext : DbContext
{
    public ControlDbContext(DbContextOptions<ControlDbContext> options) : base(options) { }

    /// <summary>For provider-specific subclasses (SqlServerControlDbContext), which carry their own migration set.</summary>
    protected ControlDbContext(DbContextOptions options) : base(options) { }

    public DbSet<AdminUser> AdminUsers => Set<AdminUser>();
    public DbSet<AdminSession> AdminSessions => Set<AdminSession>();
    public DbSet<Client> Clients => Set<Client>();
    public DbSet<Subscription> Subscriptions => Set<Subscription>();
    public DbSet<Site> Sites => Set<Site>();
    public DbSet<DeviceToken> DeviceTokens => Set<DeviceToken>();
    public DbSet<SyncBatchLog> SyncBatchLogs => Set<SyncBatchLog>();
    public DbSet<ClientEvent> ClientEvents => Set<ClientEvent>();
    public DbSet<EnrollmentCode> EnrollmentCodes => Set<EnrollmentCode>();
    public DbSet<SiteHeartbeat> SiteHeartbeats => Set<SiteHeartbeat>();
    public DbSet<OwnerUser> OwnerUsers => Set<OwnerUser>();
    public DbSet<OwnerSession> OwnerSessions => Set<OwnerSession>();
    public DbSet<OwnerBranchKey> OwnerBranchKeys => Set<OwnerBranchKey>();
    public DbSet<SiteCommand> SiteCommands => Set<SiteCommand>();
    public DbSet<Menu> Menus => Set<Menu>();
    public DbSet<MenuSection> MenuSections => Set<MenuSection>();
    public DbSet<MenuItem> MenuItems => Set<MenuItem>();
    public DbSet<MenuBranch> MenuBranches => Set<MenuBranch>();
    public DbSet<MenuItemBranch> MenuItemBranches => Set<MenuItemBranch>();
    public DbSet<MenuOrderType> MenuOrderTypes => Set<MenuOrderType>();
    public DbSet<MenuItemTypePrice> MenuItemTypePrices => Set<MenuItemTypePrice>();
    public DbSet<MenuOrder> MenuOrders => Set<MenuOrder>();
    public DbSet<MenuOrderLine> MenuOrderLines => Set<MenuOrderLine>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<Expense> Expenses => Set<Expense>();
    public DbSet<FinanceBudget> FinanceBudgets => Set<FinanceBudget>();
    public DbSet<License> Licenses => Set<License>();
    public DbSet<DemoRequest> DemoRequests => Set<DemoRequest>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<AdminUser>(e =>
        {
            e.HasIndex(x => x.Username).IsUnique();
            e.Property(x => x.Username).HasMaxLength(100);
        });

        b.Entity<AdminSession>(e =>
        {
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.Property(x => x.TokenHash).HasMaxLength(64);
            e.Property(x => x.DeviceName).HasMaxLength(100);
            e.HasOne(x => x.AdminUser).WithMany().HasForeignKey(x => x.AdminUserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Client>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.HasIndex(x => x.Name);
            // Sentinel true: EF leaves "true" to the column default and always writes "false"; existing clients use Online.
            e.Property(x => x.HasOnline).HasDefaultValue(true).HasSentinel(true);
            // Same: existing clients have the POS; only an "online menu only" client writes false.
            e.Property(x => x.HasPos).HasDefaultValue(true).HasSentinel(true);
            e.HasOne(x => x.Subscription).WithOne(x => x.Client).HasForeignKey<Subscription>(x => x.ClientId);
            e.HasMany(x => x.Sites).WithOne(x => x.Client).HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Events).WithOne().HasForeignKey(x => x.ClientId);
        });

        b.Entity<Site>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.ShopPlan).HasMaxLength(8);
            e.Property(x => x.ShopLicenseKind).HasMaxLength(12);
            e.HasMany(x => x.Tokens).WithOne(x => x.Site).HasForeignKey(x => x.SiteId);
        });

        b.Entity<DeviceToken>(e => e.HasIndex(x => x.TokenHash).IsUnique());

        b.Entity<EnrollmentCode>(e =>
        {
            e.HasIndex(x => x.CodeHash).IsUnique();
            e.HasOne(x => x.Site).WithMany(x => x.EnrollmentCodes).HasForeignKey(x => x.SiteId);
        });

        b.Entity<SyncBatchLog>(e => e.HasIndex(x => new { x.SiteId, x.Id }));

        b.Entity<SiteHeartbeat>(e =>
        {
            e.HasIndex(x => new { x.SiteId, x.Hour }).IsUnique();
            e.HasOne(x => x.Site).WithMany(x => x.Heartbeats).HasForeignKey(x => x.SiteId);
        });

        b.Entity<OwnerUser>(e =>
        {
            e.HasIndex(x => x.Email).IsUnique();
            e.Property(x => x.Email).HasMaxLength(255);
            e.Property(x => x.DisplayName).HasMaxLength(100);
            // Logins made before roles existed (this default fills their new column) keep full access.
            e.Property(x => x.Permissions).HasDefaultValue((int)OwnerPermissions.All);
            e.Ignore(x => x.Can);
            e.Ignore(x => x.UnlocksWithPassword);
            e.Property(x => x.KeySalt).HasMaxLength(64);
            e.Property(x => x.WrappedKey).HasMaxLength(200);
            e.HasOne(x => x.Client).WithMany().HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.Restrict);
            // Restrict: removing a branch removes its logins first (SiteRemoval); a login must never slide to "no branch" and then be
            // handed another one.
            e.HasOne(x => x.Site).WithMany().HasForeignKey(x => x.SiteId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<OwnerBranchKey>(e =>
        {
            e.HasIndex(x => new { x.OwnerUserId, x.SiteId }).IsUnique();
            e.Property(x => x.WrappedKey).HasMaxLength(200);
            e.HasOne(x => x.OwnerUser).WithMany().HasForeignKey(x => x.OwnerUserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Site).WithMany().HasForeignKey(x => x.SiteId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<OwnerSession>(e =>
        {
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasOne(x => x.OwnerUser).WithMany().HasForeignKey(x => x.OwnerUserId);
        });

        b.Entity<SiteCommand>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Type).HasMaxLength(60);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.RequestedBy).HasMaxLength(100);
            e.HasIndex(x => new { x.SiteId, x.IdempotencyKey }).IsUnique();
            e.HasIndex(x => new { x.SiteId, x.Status, x.CreatedAt });
            e.HasOne(x => x.Site).WithMany().HasForeignKey(x => x.SiteId);
        });

        b.Entity<Menu>(e =>
        {
            e.HasIndex(x => x.ClientId).IsUnique();
            e.HasIndex(x => x.Slug).IsUnique();
            e.Property(x => x.Slug).HasMaxLength(60);
            e.Property(x => x.Title).HasMaxLength(120);
            e.Property(x => x.Tagline).HasMaxLength(200);
            e.Property(x => x.Note).HasMaxLength(1000);
            e.Property(x => x.Language).HasMaxLength(2);
            e.Property(x => x.Currency).HasMaxLength(10);
            e.Property(x => x.LogoFile).HasMaxLength(60);
            e.Property(x => x.CoverFile).HasMaxLength(60);
            e.Property(x => x.Theme).HasMaxLength(12).HasDefaultValue(MenuThemes.Default);
            e.Property(x => x.Address).HasMaxLength(300);
            e.Property(x => x.MapUrl).HasMaxLength(500);
            e.Property(x => x.Phone).HasMaxLength(30);
            e.Property(x => x.WhatsApp).HasMaxLength(30);
            e.Property(x => x.Instagram).HasMaxLength(200);
            e.Property(x => x.Facebook).HasMaxLength(200);
            e.Property(x => x.TikTok).HasMaxLength(200);
            e.Property(x => x.Website).HasMaxLength(200);
            e.Property(x => x.Hours).HasMaxLength(400);
            e.Property(x => x.Clock).HasMaxLength(4).HasDefaultValue(MenuClocks.Default);
            e.Property(x => x.OrderMode).HasMaxLength(10).HasDefaultValue(MenuOrderModes.Default);
            // Sentinel true: EF leaves "true" to the column default and always writes "false" (a default of true otherwise eats false).
            e.Property(x => x.ShowWhatsApp).HasDefaultValue(true).HasSentinel(true);
            e.Property(x => x.PreviewKey).HasMaxLength(32);
            // Menus made before the choice existed get the default.
            e.Property(x => x.ListingStyle).HasMaxLength(12).HasDefaultValue(MenuListingStyles.Default);
            e.HasOne(x => x.Client).WithMany().HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Sections).WithOne(x => x.Menu).HasForeignKey(x => x.MenuId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Items).WithOne(x => x.Menu).HasForeignKey(x => x.MenuId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Branches).WithOne(x => x.Menu).HasForeignKey(x => x.MenuId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.OrderTypes).WithOne(x => x.Menu).HasForeignKey(x => x.MenuId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<MenuBranch>(e =>
        {
            // A branch fills one menu (a client has one), and each branch's address word is its own within the menu.
            e.HasIndex(x => x.SiteId).IsUnique();
            e.HasIndex(x => new { x.MenuId, x.Slug }).IsUnique();
            e.Property(x => x.Slug).HasMaxLength(40);
            e.Property(x => x.CatalogHash).HasMaxLength(64);
            e.Property(x => x.Address).HasMaxLength(300);
            e.Property(x => x.MapUrl).HasMaxLength(500);
            e.Property(x => x.Phone).HasMaxLength(30);
            e.Property(x => x.Hours).HasMaxLength(400);
            // Restrict: a branch is removed through SiteRemoval, which takes it off the menu first.
            e.HasOne(x => x.Site).WithMany().HasForeignKey(x => x.SiteId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<MenuItemBranch>(e =>
        {
            e.HasIndex(x => new { x.MenuItemId, x.SiteId }).IsUnique();
            e.HasIndex(x => new { x.SiteId, x.PosProductId });
            e.Property(x => x.Price).HasPrecision(18, 4);
            e.Property(x => x.Currency).HasMaxLength(10);
            e.HasOne(x => x.MenuItem).WithMany(x => x.Branches).HasForeignKey(x => x.MenuItemId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<MenuOrderType>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(60);
            e.Property(x => x.Adjust).HasMaxLength(10).HasDefaultValue(MenuPriceAdjust.None);
            e.Property(x => x.AdjustValue).HasPrecision(18, 4);
            e.HasIndex(x => new { x.MenuId, x.SortOrder });
        });

        b.Entity<DemoRequest>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.CreatedAt);
            e.HasIndex(x => x.SeenAt);
            e.Property(x => x.Name).HasMaxLength(80);
            e.Property(x => x.Phone).HasMaxLength(30);
            e.Property(x => x.Business).HasMaxLength(300);
            e.Property(x => x.Plan).HasMaxLength(20);
        });

        b.Entity<MenuOrder>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.MenuId, x.Number }).IsUnique();
            e.HasIndex(x => x.Token).IsUnique();
            e.HasIndex(x => new { x.MenuId, x.Status, x.CreatedAt });
            e.HasIndex(x => new { x.SiteId, x.Status });
            e.Property(x => x.Token).HasMaxLength(32);
            e.Property(x => x.Route).HasMaxLength(10);
            e.Property(x => x.BranchName).HasMaxLength(200);
            e.Property(x => x.OrderType).HasMaxLength(60);
            e.Property(x => x.GuestName).HasMaxLength(80);
            e.Property(x => x.Phone).HasMaxLength(30);
            e.Property(x => x.Place).HasMaxLength(300);
            e.Property(x => x.Note).HasMaxLength(500);
            e.Property(x => x.Status).HasMaxLength(10);
            e.HasOne(x => x.Menu).WithMany().HasForeignKey(x => x.MenuId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<MenuOrderLine>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Currency).HasMaxLength(10);
            e.Property(x => x.UnitPrice).HasPrecision(18, 2);
            e.Property(x => x.Note).HasMaxLength(200);
            e.HasOne(x => x.Order).WithMany(x => x.Lines).HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<MenuItemTypePrice>(e =>
        {
            e.HasIndex(x => new { x.MenuItemId, x.OrderTypeId }).IsUnique();
            e.Property(x => x.Price).HasPrecision(18, 4);
            e.HasOne(x => x.MenuItem).WithMany(x => x.TypePrices).HasForeignKey(x => x.MenuItemId).OnDelete(DeleteBehavior.Cascade);
            // No cascade: a menu already reaches these through its items, and SQL Server refuses two cascade paths. Deleting a type
            // removes its prices first (MenuEndpoints.DeleteOrderType).
            e.HasOne(x => x.OrderType).WithMany().HasForeignKey(x => x.OrderTypeId).OnDelete(DeleteBehavior.NoAction);
        });

        b.Entity<MenuSection>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(120);
            e.Property(x => x.PosKey).HasMaxLength(20);
            e.Property(x => x.Description).HasMaxLength(200);
            e.Property(x => x.ImageFile).HasMaxLength(60);
            e.Property(x => x.PictureAs).HasMaxLength(8).HasDefaultValue(MenuSectionPicture.Banner);
            e.Property(x => x.ShowItemPictures).HasDefaultValue(true).HasSentinel(true);
            e.HasIndex(x => new { x.MenuId, x.SortOrder });
        });

        b.Entity<Payment>(e =>
        {
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.Payer).HasMaxLength(200);
            e.Property(x => x.Method).HasMaxLength(40);
            e.Property(x => x.Purpose).HasMaxLength(Cloud.Services.FinanceRules.MaxPurposeLength); // several purposes joined: "POS licence + Online subscription"
            e.Property(x => x.Reference).HasMaxLength(100);
            e.Property(x => x.Note).HasMaxLength(500);
            e.Property(x => x.CreatedBy).HasMaxLength(100);
            e.HasIndex(x => x.ReceivedOn);
            e.HasIndex(x => new { x.ClientId, x.ReceivedOn });
            // Money received stays received: removing a client detaches its payments (SiteRemoval.RemoveClientAsync), never deletes them.
            e.HasOne(x => x.Client).WithMany(x => x.Payments).HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<Expense>(e =>
        {
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.Category).HasMaxLength(60);
            e.Property(x => x.Payee).HasMaxLength(120);
            e.Property(x => x.Note).HasMaxLength(500);
            e.Property(x => x.CreatedBy).HasMaxLength(100);
            e.HasIndex(x => x.SpentOn);
            e.HasIndex(x => new { x.ClientId, x.SpentOn });
            // Money spent stays spent: removing a client detaches its expenses (SiteRemoval.RemoveClientAsync), never deletes them.
            e.HasOne(x => x.Client).WithMany().HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<FinanceBudget>(e =>
        {
            e.HasIndex(x => x.Month).IsUnique();
            e.Property(x => x.IncomeTarget).HasPrecision(18, 2);
            e.Property(x => x.SpendingLimit).HasPrecision(18, 2);
        });

        b.Entity<License>(e =>
        {
            e.Property(x => x.MachineId).HasMaxLength(40);
            e.Property(x => x.Kind).HasMaxLength(12);
            e.Property(x => x.Plan).HasMaxLength(8);
            e.Property(x => x.Serial).HasMaxLength(8);
            e.Property(x => x.Customer).HasMaxLength(120);
            e.Property(x => x.KeyText).HasMaxLength(600);
            e.Property(x => x.Source).HasMaxLength(12);
            e.Property(x => x.Note).HasMaxLength(500);
            e.Property(x => x.CreatedBy).HasMaxLength(100);
            // The same key reported twice (the keygen, then the shop PC) is one record.
            e.HasIndex(x => new { x.Serial, x.MachineId }).IsUnique();
            e.HasIndex(x => x.MachineId);
            e.HasIndex(x => x.ValidUntil);
            e.HasOne(x => x.Client).WithMany(x => x.Licenses).HasForeignKey(x => x.ClientId).OnDelete(DeleteBehavior.SetNull);
            // No cascade from branches or payments: SQL Server refuses a second path from Clients. SiteRemoval and FinanceBook clear these first.
            e.HasOne(x => x.Site).WithMany().HasForeignKey(x => x.SiteId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(x => x.Payment).WithMany().HasForeignKey(x => x.PaymentId).OnDelete(DeleteBehavior.NoAction);
        });

        b.Entity<MenuItem>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.PosDescription).HasMaxLength(500);
            e.Property(x => x.Currency).HasMaxLength(10);
            e.Property(x => x.ImageFile).HasMaxLength(60);
            e.Property(x => x.Price).HasPrecision(18, 4);
            e.HasIndex(x => new { x.MenuId, x.SortOrder });
        });
    }
}

/// <summary>
/// The same model on SQL Server. A separate type only so it has its own migrations (Data/MigrationsSqlServer): EF picks
/// migrations by the context's runtime type, and SQLite and SQL Server need different SQL. Nothing else refers to it;
/// the app asks for <see cref="ControlDbContext"/> and gets whichever one is configured.
/// </summary>
public sealed class SqlServerControlDbContext(DbContextOptions<SqlServerControlDbContext> options) : ControlDbContext(options);

/// <summary>Lets `dotnet ef migrations add` run without starting the web host.</summary>
public sealed class SqlServerControlDbContextFactory : IDesignTimeDbContextFactory<SqlServerControlDbContext>
{
    public SqlServerControlDbContext CreateDbContext(string[] args)
        => new(new DbContextOptionsBuilder<SqlServerControlDbContext>()
            .UseSqlServer("Server=(localdb)\\MSSQLLocalDB;Database=NexPosCloudDesignTime;Trusted_Connection=True").Options);
}

/// <summary>Lets `dotnet ef migrations add` run without starting the web host.</summary>
public sealed class ControlDbContextFactory : IDesignTimeDbContextFactory<ControlDbContext>
{
    public ControlDbContext CreateDbContext(string[] args)
        => new(new DbContextOptionsBuilder<ControlDbContext>().UseSqlite("Data Source=design-time.db").Options);
}
