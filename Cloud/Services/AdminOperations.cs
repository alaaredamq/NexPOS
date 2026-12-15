using System.Security.Cryptography;
using Cloud.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Sync;

namespace Cloud.Services;

/// <summary>
/// A request the rules refuse ("Enter the shop's name", "That email already has a phone login"). <see cref="Code"/> is stable for
/// an app to branch on; <see cref="Message"/> is the sentence to show a person.
/// </summary>
public sealed class AdminRuleException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>A new client; for a POS-only client there is no branch or link yet (Site and Link are null).</summary>
public sealed record NewClientResult(Client Client, Site? Site, string? Link, DateTime? LinkExpiresAt);
public sealed record IssuedLink(string Url, string Code, DateTime ExpiresAt);
public sealed record OwnerHandOver(OwnerUser Owner, string Password)
{
    /// <summary>
    /// The message that hands a new or reset login to the owner (WhatsApp, or copied), in English and Arabic. A shop with the POS also
    /// needs its recovery code on the phone; an online-menu-only shop signs in on the owner website, where the menu editor opens.
    /// </summary>
    public static string Message(string signIn, string password, bool menuOnly, string baseUrl) => menuOnly
        ? $"Your online menu login\nOpen: {baseUrl}/owner\nSign in with: {signIn}\nPassword: {password}\n\n" +
          "There you add your items, pictures and prices, publish the menu and print its QR code.\n" +
          "هناك تضيف أصنافك وصورها وأسعارها، ثم تنشر القائمة وتطبع رمز QR الخاص بها."
        : $"Coduo POS app login\nSign in with: {signIn}\nPassword: {password}\n\n" +
          "After signing in the app asks for the recovery code. Find it on the shop PC: Coduo POS > Settings > Online > Show recovery code.\n" +
          "بعد تسجيل الدخول سيطلب التطبيق رمز الاسترداد. تجده على جهاز المحل: Coduo POS > الإعدادات > Online > إظهار رمز الاسترداد.";

    public static string WhatsAppUrl(string text) => "https://wa.me/?text=" + Uri.EscapeDataString(text);
}

/// <summary>
/// Everything the provider can do to clients, their branches and their phone logins, in one place. The admin API (/api/admin/v1), which
/// the console and the phone app call, goes through it, so a rule is written once. Each method saves its
/// own changes and notes them in the client's history. A missing client, branch or login gives null (the caller says "not found");
/// a refused request throws <see cref="AdminRuleException"/>.
/// </summary>
public sealed class AdminOperations(
    ControlDbContext db, EnrollmentService enrollment, SiteRemoval removal, TimeProvider time, IOptions<CloudOptions> options, PortalFormat fmt)
{
    public const int MaxMonths = 60;
    public const int MinOwnerPasswordLength = 8;
    // No 0/O/1/l/I: the owner may have to read it off a screen and type it.
    private const string PasswordAlphabet = "abcdefghijkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    private void Log(int clientId, string text) => db.ClientEvents.Add(new ClientEvent { ClientId = clientId, At = Now, Text = text });

    /// <summary>The address links are built on: Cloud:PublicUrl, else the one the request came in on.</summary>
    public string BaseUrl(HttpRequest request) => string.IsNullOrWhiteSpace(options.Value.PublicUrl)
        ? $"{request.Scheme}://{request.Host}"
        : options.Value.PublicUrl.TrimEnd('/');

    private static string? Trim(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var t = value.Trim();
        return t.Length <= max ? t : t[..max];
    }

    // ---- clients ----

    /// <summary>
    /// The client, and for a POS + Online client its first branch ("Main branch") and that branch's connection link: what a new shop needs
    /// in one step. <paramref name="kind"/> is one of <see cref="ClientKinds"/>. A POS-only client gets no branch and no Online; its
    /// licences are what the portal follows. An online-menu-only client gets its Online months (at least one: the menu is offline without
    /// paid time) and no branch, since it has no POS to connect. The Online time is the day it ends (<paramref name="until"/>, what the
    /// console and the phone app send) or, from older apps, a number of months from now; the day wins when both come.
    /// </summary>
    public async Task<NewClientResult> CreateClientAsync(string? name, string? phone, string? email, string? notes, int months, string baseUrl,
        string kind = ClientKinds.Online, DateOnly? until = null)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new AdminRuleException("name_required", "Enter the shop's name.");
        if (kind is not (ClientKinds.Pos or ClientKinds.Online or ClientKinds.Menu))
            throw new AdminRuleException("bad_type", "The type must be pos, online or menu.");
        var online = kind != ClientKinds.Pos;
        var pos = kind != ClientKinds.Menu;
        if (!online) { months = 0; until = null; }
        if (until is { } day) CheckEndDay(day);
        else if (months is < 0 or > MaxMonths) throw new AdminRuleException("bad_months", $"Months must be between 0 and {MaxMonths}.");
        if (kind == ClientKinds.Menu && until is null && months < 1)
            throw new AdminRuleException("months_required", "Pick the day their Online ends. Without paid time their online menu is offline.");

        var now = Now;
        var client = new Client
        {
            Name = Trim(name, 200)!, Phone = Trim(phone, 100), Email = Trim(email, 255), Notes = Trim(notes, 4000), CreatedAt = now,
            HasOnline = online, HasPos = pos,
        };
        if (until is { } end)
            client.Subscription = new Subscription { StartsAt = now, ExpiresAt = SubscriptionRules.EndOfDay(end, fmt.Zone) };
        else if (months > 0)
            client.Subscription = new Subscription { StartsAt = now, ExpiresAt = now.AddMonths(months) };
        var time = client.Subscription is { } s ? $"Online until {fmt.Day(s.ExpiresAt)}" : null;
        client.Events.Add(new ClientEvent
        {
            At = now,
            Text = kind switch
            {
                ClientKinds.Pos => "Client created (POS only, no Online).",
                ClientKinds.Menu => $"Client created (online menu only) with {time}.",
                _ => time is not null ? $"Client created with {time}." : "Client created.",
            },
        });
        if (!online || !pos)
        {
            db.Clients.Add(client);
            await db.SaveChangesAsync();
            return new NewClientResult(client, null, null, null);
        }

        // The usual case is one branch, so set it up now: the next screen already holds the link to send.
        var site = await NewSiteAsync(client, "Main branch");
        db.Clients.Add(client);
        await db.SaveChangesAsync();

        var issued = await enrollment.IssueAsync(site.Id);
        return new NewClientResult(client, site, $"{baseUrl}/enroll/{issued.Display}", issued.ExpiresAt);
    }

    private Task<Client?> TrackedClientAsync(int id) => db.Clients.Include(c => c.Subscription).FirstOrDefaultAsync(c => c.Id == id);

    public async Task<Client?> UpdateClientAsync(int id, string? name, string? phone, string? email, string? notes)
    {
        var client = await TrackedClientAsync(id);
        if (client is null) return null;
        if (string.IsNullOrWhiteSpace(name)) throw new AdminRuleException("name_required", "Enter the shop's name.");
        client.Name = Trim(name, 200)!;
        client.Phone = Trim(phone, 100);
        client.Email = Trim(email, 255);
        client.Notes = Trim(notes, 4000);
        await db.SaveChangesAsync();
        return client;
    }

    /// <summary>
    /// Turns Online on for a POS-only client (or off). Turning it on gives a client with no branch its "Main branch" and a connection
    /// link, returned for sending; turning it off keeps branches and data, it only stops the portal asking about them.
    /// </summary>
    public async Task<(Client Client, IssuedLink? Link)?> SetOnlineAsync(int id, bool online, string baseUrl)
    {
        var client = await db.Clients.Include(c => c.Sites).FirstOrDefaultAsync(c => c.Id == id);
        if (client is null) return null;
        // Without Online an online-menu-only client would have bought nothing; it is removed instead, or given the POS first.
        if (!online && !client.HasPos)
            throw new AdminRuleException("menu_only", "This client has only the online menu, which is part of Online. Remove the client instead.");
        IssuedLink? link = null;
        if (client.HasOnline != online)
        {
            client.HasOnline = online;
            Log(id, online ? "Online turned on." : "Online turned off: POS only.");
            await db.SaveChangesAsync();
        }
        if (online && client.Sites.Count == 0)
        {
            var site = await NewSiteAsync(client, "Main branch");
            await db.SaveChangesAsync();
            link = await NewLinkAsync(site.Id, baseUrl);
        }
        return (client, link);
    }

    /// <summary>
    /// An online-menu-only client bought the POS too: it becomes POS + Online, keeping its Online months and its menu. It gets its "Main
    /// branch" and a connection link, returned for sending (its licence key is issued as for any POS client).
    /// </summary>
    public async Task<(Client Client, IssuedLink? Link)?> AddPosAsync(int id, string baseUrl)
    {
        var client = await db.Clients.Include(c => c.Sites).FirstOrDefaultAsync(c => c.Id == id);
        if (client is null) return null;
        IssuedLink? link = null;
        if (!client.HasPos)
        {
            client.HasPos = true;
            client.HasOnline = true;
            Log(id, "POS added: now POS + Online.");
            await db.SaveChangesAsync();
        }
        if (client.Sites.Count == 0)
        {
            var site = await NewSiteAsync(client, "Main branch");
            await db.SaveChangesAsync();
            link = await NewLinkAsync(site.Id, baseUrl);
        }
        return (client, link);
    }

    /// <summary>
    /// The reverse of <see cref="AddPosAsync"/>: a POS + Online client that only uses the online menu (made before menu-only clients
    /// existed, or one that stopped using the POS) becomes online menu only, keeping its Online months and its menu. Branches that never
    /// connected a till hold no data and go; a branch that did connect is refused, since that is a real POS the admin removes first.
    /// </summary>
    public async Task<Client?> MakeMenuOnlyAsync(int id)
    {
        var client = await db.Clients.Include(c => c.Sites).ThenInclude(s => s.Tokens).FirstOrDefaultAsync(c => c.Id == id);
        if (client is null) return null;
        if (!client.HasPos) return client;
        if (!client.HasOnline)
            throw new AdminRuleException("pos_only", "This client has no Online, so no online menu. Turn Online on first.");
        if (await db.Licenses.AnyAsync(l => l.ClientId == id))
            throw new AdminRuleException("pos_licensed", "This client has a POS licence key on record, so it does run the POS.");
        var used = client.Sites.FirstOrDefault(s => s.Tokens.Count > 0 || s.LastSeenAt != null || s.LastSyncAt != null);
        if (used is not null)
            throw new AdminRuleException("pos_connected",
                $"Branch '{used.Name}' has connected a POS. If they really stopped using it, remove that branch first.");

        var unused = client.Sites.Select(s => s.Id).ToList();
        await removal.RemoveAsync(unused);
        client.HasPos = false;
        Log(id, unused.Count == 0
            ? "POS removed: now online menu only."
            : $"POS removed: now online menu only ({unused.Count} unconnected branch{(unused.Count == 1 ? "" : "es")} removed).");
        await db.SaveChangesAsync();
        return client;
    }

    /// <summary>Switches the client on or off. Off blocks all its branches from the cloud; its shops keep selling.</summary>
    public async Task<Client?> SetClientActiveAsync(int id, bool active)
    {
        var client = await TrackedClientAsync(id);
        if (client is null) return null;
        if (client.IsActive != active)
        {
            client.IsActive = active;
            Log(id, active ? "Client reactivated." : "Client deactivated.");
            await db.SaveChangesAsync();
        }
        return client;
    }

    /// <summary>Removes the client, its branches (and their cloud data), subscription and history. Its payments stay in the books.</summary>
    public async Task<string?> RemoveClientAsync(int id)
    {
        var name = await db.Clients.Where(c => c.Id == id).Select(c => c.Name).FirstOrDefaultAsync();
        if (name is null) return null;
        await removal.RemoveClientAsync(id);
        return name;
    }

    // ---- the Online subscription ----

    /// <summary>Adds months of Online: renewing early keeps the time left, renewing late starts now. Lifts a suspension.</summary>
    public async Task<Subscription?> ExtendAsync(int id, int months)
    {
        var client = await TrackedClientAsync(id);
        if (client is null) return null;
        if (months is < 1 or > MaxMonths) throw new AdminRuleException("bad_months", $"Months must be between 1 and {MaxMonths}.");

        var now = Now;
        if (client.Subscription is null)
        {
            client.Subscription = new Subscription { StartsAt = now, ExpiresAt = now.AddMonths(months) };
        }
        else
        {
            client.Subscription.ExpiresAt = SubscriptionRules.ExtendedExpiry(client.Subscription, months, now);
            client.Subscription.IsSuspended = false;
        }
        Log(id, $"Online extended by {months} month(s), now until {client.Subscription.ExpiresAt:yyyy-MM-dd}.");
        await db.SaveChangesAsync();
        return client.Subscription;
    }

    /// <summary>
    /// Sets the last day of Online to exactly the day picked: longer to renew, shorter to correct a mistake. Online runs to the end of
    /// that day (the provider's time zone), then the grace week. A suspension stays as it is: resuming is its own decision.
    /// </summary>
    public async Task<Subscription?> SetEndDateAsync(int id, DateOnly lastDay)
    {
        var client = await TrackedClientAsync(id);
        if (client is null) return null;
        CheckEndDay(lastDay);

        var ends = SubscriptionRules.EndOfDay(lastDay, fmt.Zone);
        var day = lastDay.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        if (client.Subscription is null)
        {
            client.Subscription = new Subscription { StartsAt = Now, ExpiresAt = ends };
            Log(id, $"Online set to end on {day}.");
        }
        else if (client.Subscription.ExpiresAt != ends)
        {
            var was = fmt.Day(client.Subscription.ExpiresAt);
            client.Subscription.ExpiresAt = ends;
            Log(id, $"Online end date changed from {was} to {day}.");
        }
        await db.SaveChangesAsync();
        return client.Subscription;
    }

    /// <summary>
    /// An end day must be today or later (to stop Online now, suspend it: that is undone with one tap and keeps the date) and at most
    /// <see cref="MaxMonths"/> months ahead, which catches a mistyped year.
    /// </summary>
    private void CheckEndDay(DateOnly day)
    {
        var today = fmt.Today;
        if (day < today) throw new AdminRuleException("date_past", "Pick today or a later day. To stop Online now, suspend it instead.");
        if (day > today.AddMonths(MaxMonths)) throw new AdminRuleException("date_too_far", $"Pick a day within {MaxMonths / 12} years from today.");
    }

    /// <summary>Suspends or resumes Online. Null when the client or its subscription does not exist.</summary>
    public async Task<Subscription?> SetSuspendedAsync(int id, bool suspended)
    {
        var client = await TrackedClientAsync(id);
        if (client?.Subscription is null) return null;
        if (client.Subscription.IsSuspended != suspended)
        {
            client.Subscription.IsSuspended = suspended;
            Log(id, suspended ? "Online suspended." : "Online resumed.");
            await db.SaveChangesAsync();
        }
        return client.Subscription;
    }

    // ---- branches ----

    public async Task<Site?> AddSiteAsync(int clientId, string? name, string? machineId)
    {
        var client = await db.Clients.FirstOrDefaultAsync(c => c.Id == clientId);
        if (client is null) return null;
        if (string.IsNullOrWhiteSpace(name)) throw new AdminRuleException("name_required", "Enter the branch's name.");
        var site = await NewSiteAsync(client, Trim(name, 200)!, Trim(machineId, 100));
        Log(clientId, site.BranchNumber > 1 ? $"Branch '{site.Name}' added (branch {site.BranchNumber}, code {OwnerBranches.Code(site.BranchNumber)})." : $"Branch '{site.Name}' added.");
        await db.SaveChangesAsync();
        return site;
    }

    /// <summary>
    /// Every new branch is made here. It takes the client's next branch number (never one a removed branch had), and when it is the client's
    /// only branch, the logins that had no branch yet (an online-menu-only client's) join it. With a branch already there they do not:
    /// nobody reaches a second branch by accident.
    /// </summary>
    private async Task<Site> NewSiteAsync(Client client, string name, string? machineId = null)
    {
        client.LastBranchNumber++;
        var site = new Site { Id = Guid.NewGuid(), ClientId = client.Id, Name = name, MachineId = machineId, CreatedAt = Now, BranchNumber = client.LastBranchNumber };
        client.Sites.Add(site);
        if (client.Id != 0 && !await db.Sites.AnyAsync(s => s.ClientId == client.Id))
            foreach (var loose in await db.OwnerUsers.Where(o => o.ClientId == client.Id && !o.IsAdmin && o.SiteId == null).ToListAsync())
                loose.Site = site;
        return site;
    }

    private Task<Site?> TrackedSiteAsync(Guid id) => db.Sites.Include(s => s.Tokens).FirstOrDefaultAsync(s => s.Id == id);

    private void Log(Site site, string text) => Log(site.ClientId, $"[{site.Name}] {text}");

    public async Task<Site?> RenameSiteAsync(Guid id, string? name, string? machineId)
    {
        var site = await TrackedSiteAsync(id);
        if (site is null) return null;
        if (string.IsNullOrWhiteSpace(name)) throw new AdminRuleException("name_required", "Enter the branch's name.");
        site.Name = Trim(name, 200)!;
        site.MachineId = Trim(machineId, 100);
        await db.SaveChangesAsync();
        return site;
    }

    /// <summary>A fresh connection link for the branch (older unused ones stop working).</summary>
    public async Task<IssuedLink?> NewLinkAsync(Guid id, string baseUrl)
    {
        var site = await TrackedSiteAsync(id);
        if (site is null) return null;
        var issued = await enrollment.IssueAsync(id);
        Log(site, "Connection link created.");
        await db.SaveChangesAsync();
        return new IssuedLink($"{baseUrl}/enroll/{issued.Display}", issued.Display, issued.ExpiresAt);
    }

    /// <summary>Revokes the branch's credential and any open link: the shop PC is refused at its next contact.</summary>
    public async Task<Site?> DisconnectAsync(Guid id)
    {
        var site = await TrackedSiteAsync(id);
        if (site is null) return null;
        var now = Now;
        foreach (var t in site.Tokens.Where(t => t.RevokedAt == null)) t.RevokedAt = now;
        await enrollment.CancelOpenCodesAsync(id);
        Log(site, "Disconnected.");
        await db.SaveChangesAsync();
        return site;
    }

    /// <summary>Replaces the branch's device token by hand (support only; links are the normal way). The token is returned once.</summary>
    public async Task<string?> IssueTokenAsync(Guid id)
    {
        var site = await TrackedSiteAsync(id);
        if (site is null) return null;
        var now = Now;
        foreach (var old in site.Tokens.Where(t => t.RevokedAt == null)) old.RevokedAt = now;
        var (token, hash, prefix) = DeviceTokens.Generate();
        site.Tokens.Add(new DeviceToken { TokenHash = hash, Prefix = prefix, CreatedAt = now });
        Log(site, "Device token issued manually.");
        await db.SaveChangesAsync();
        return token;
    }

    public async Task<Site?> RequestResyncAsync(Guid id)
    {
        var site = await TrackedSiteAsync(id);
        if (site is null) return null;
        site.ResyncRequested = true;
        Log(site, "Full resync requested.");
        await db.SaveChangesAsync();
        return site;
    }

    public async Task<Site?> SetSiteDisabledAsync(Guid id, bool disabled)
    {
        var site = await TrackedSiteAsync(id);
        if (site is null) return null;
        if (site.IsDisabled != disabled)
        {
            site.IsDisabled = disabled;
            Log(site, disabled ? "Branch disabled." : "Branch enabled.");
            await db.SaveChangesAsync();
        }
        return site;
    }

    /// <summary>Removes the branch and its cloud data. Returns its client's id, or null when it was not found.</summary>
    public async Task<int?> RemoveSiteAsync(Guid id)
    {
        var site = await db.Sites.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id);
        if (site is null) return null;
        await removal.RemoveAsync([id]);
        Log(site.ClientId, $"Branch '{site.Name}' removed.");
        await db.SaveChangesAsync();
        return site.ClientId;
    }

    // ---- phone logins (the owner's sign-in to the phone app and owner website) ----

    public static string GeneratePassword(int length = 12)
    {
        var chars = new char[length];
        for (var i = 0; i < length; i++)
            chars[i] = PasswordAlphabet[RandomNumberGenerator.GetInt32(PasswordAlphabet.Length)];
        return new string(chars);
    }

    /// <summary>
    /// Adds a sign-in for the client's owner or staff. With no password one is made up. The password is returned once.
    /// It belongs to one branch (<paramref name="siteId"/>; may be left out when the client has one branch or none), or is an
    /// <paramref name="admin"/>, who sees every branch.
    /// </summary>
    public async Task<OwnerHandOver?> AddOwnerAsync(int clientId, string? signInName, string? displayName, string? password, string? role,
        Guid? siteId = null, bool admin = false)
    {
        if (!await db.Clients.AnyAsync(c => c.Id == clientId)) return null;
        var branch = admin ? null : await BranchForLoginAsync(clientId, siteId);

        // Email, phone number or username: whichever the owner would rather type (see OwnerSignIn).
        if (OwnerSignIn.Normalize(signInName) is not { } signIn) throw new AdminRuleException("bad_sign_in", OwnerSignIn.Rules);
        var email = signIn.Value;
        if (!string.IsNullOrEmpty(password) && (password.Length < MinOwnerPasswordLength || password.Length > 100))
            throw new AdminRuleException("weak_password", $"The password needs at least {MinOwnerPasswordLength} characters.");
        // The sign-in name is unique across ALL clients: the phone app asks only for it and the password.
        if (await OwnerSignIn.TakenAsync(db.OwnerUsers, email, signIn.Kind))
            throw new AdminRuleException("sign_in_taken", signIn.Kind switch
            {
                OwnerSignIn.Kind.Email => "That email already has a phone login.",
                OwnerSignIn.Kind.Phone => "That phone number already has a phone login.",
                _ => "That username already has a phone login.",
            });

        var finalPassword = string.IsNullOrEmpty(password) ? GeneratePassword() : password;
        var name = !string.IsNullOrWhiteSpace(displayName) ? displayName.Trim()
            : signIn.Kind == OwnerSignIn.Kind.Email ? email[..email.IndexOf('@')] : email;
        var owner = new OwnerUser
        {
            ClientId = clientId, Email = email, DisplayName = name.Length > 100 ? name[..100] : name,
            PasswordHash = PasswordHasher.Hash(finalPassword), CreatedAt = Now, Permissions = (int)OwnerRoles.For(role),
            SiteId = branch?.Id, IsAdmin = admin,
        };
        db.OwnerUsers.Add(owner);
        Log(clientId, $"Phone login added for {email} ({OwnerRoles.NameOf(OwnerRoles.For(role))}, {(admin ? "admin: every branch" : branch is null ? "no branch yet" : "branch " + branch.Name)}).");  // never the password
        await db.SaveChangesAsync();
        return new OwnerHandOver(owner, finalPassword);
    }

    /// <summary>
    /// The branch a new login made in the console belongs to: the one named, which must be the client's; with none named, the client's only
    /// branch (or none, for a client without one). With several branches it must be named, so a login never lands on the wrong one.
    /// </summary>
    private async Task<Site?> BranchForLoginAsync(int clientId, Guid? siteId)
    {
        var sites = await db.Sites.Where(s => s.ClientId == clientId).ToListAsync();
        if (siteId is { } id)
            return sites.FirstOrDefault(s => s.Id == id) ?? throw new AdminRuleException("bad_branch", "That branch is not this client's.");
        return sites.Count switch
        {
            0 => null,
            1 => sites[0],
            _ => throw new AdminRuleException("branch_required", "Pick the branch this login belongs to, or make it an admin."),
        };
    }

    /// <summary>
    /// Makes a login an admin (sees every branch) or a login of one branch. Its phones are signed out. A login whose password opens data
    /// keeps its key: a branch login's becomes the admin's key for that branch, and back. An admin that never opened the chosen branch
    /// has no key for it, so its password is reset first (refused here, with the reason).
    /// </summary>
    public async Task<OwnerUser?> SetOwnerBranchAsync(int clientId, int ownerId, bool admin, Guid? siteId)
    {
        var owner = await OwnerAsync(clientId, ownerId);
        if (owner is null) return null;
        if (admin)
        {
            if (owner.IsAdmin) return owner;
            if (owner.SiteId is { } from && owner.WrappedKey is { } key)
                db.OwnerBranchKeys.Add(new OwnerBranchKey { OwnerUserId = owner.Id, SiteId = from, WrappedKey = key, CreatedAt = Now });
            owner.IsAdmin = true;
            owner.SiteId = null;
            owner.WrappedKey = null;
            Log(clientId, $"Phone login {owner.Email} made an admin: it sees every branch once it adds each one with its recovery code.");
        }
        else
        {
            var branch = siteId is null ? null : await db.Sites.FirstOrDefaultAsync(s => s.Id == siteId && s.ClientId == clientId);
            if (branch is null) throw new AdminRuleException("bad_branch", "Pick one of this client's branches.");
            if (!owner.IsAdmin && owner.SiteId == branch.Id) return owner;
            if (owner.IsAdmin)
            {
                var keys = await db.OwnerBranchKeys.Where(k => k.OwnerUserId == owner.Id).ToListAsync();
                var kept = keys.FirstOrDefault(k => k.SiteId == branch.Id)?.WrappedKey;
                if (owner.KeySalt is not null && kept is null)
                    throw new AdminRuleException("no_branch_key", $"This admin has not opened {branch.Name} yet, so its password cannot open it. Reset the password first, then move it.");
                db.OwnerBranchKeys.RemoveRange(keys);
                owner.WrappedKey = kept;
                owner.IsAdmin = false;
            }
            else if (owner.SiteId != branch.Id && owner.KeySalt is not null)
            {
                // Its key is the old branch's and cannot open this one: back to the recovery code (the console's reset password).
                throw new AdminRuleException("no_branch_key", "This login's password opens its own branch only. Reset the password first, then move it.");
            }
            owner.SiteId = branch.Id;
            Log(clientId, $"Phone login {owner.Email} now belongs to branch {branch.Name} only.");
        }
        await RevokeSessionsAsync(owner.Id);
        await db.SaveChangesAsync();
        return owner;
    }

    /// <summary>
    /// Adds a sign-in made on a branch's shop PC, whose password also opens that branch's data (see <see cref="LoginKey"/>). The cloud gets
    /// only the device's proof and the locked key, never the password, so there is nothing to hand back. It belongs to that branch only.
    /// </summary>
    public async Task<OwnerUser?> AddOwnerLockedAsync(int clientId, Guid siteId, string? signInName, string? displayName, string? role, LoginKey.Locked locked)
    {
        if (!await db.Clients.AnyAsync(c => c.Id == clientId)) return null;
        if (OwnerSignIn.Normalize(signInName) is not { } signIn) throw new AdminRuleException("bad_sign_in", OwnerSignIn.Rules);
        CheckLocked(locked);
        var email = signIn.Value;
        if (await OwnerSignIn.TakenAsync(db.OwnerUsers, email, signIn.Kind))
            throw new AdminRuleException("sign_in_taken", signIn.Kind switch
            {
                OwnerSignIn.Kind.Email => "That email already has a phone login.",
                OwnerSignIn.Kind.Phone => "That phone number already has a phone login.",
                _ => "That username already has a phone login.",
            });

        var name = !string.IsNullOrWhiteSpace(displayName) ? displayName.Trim()
            : signIn.Kind == OwnerSignIn.Kind.Email ? email[..email.IndexOf('@')] : email;
        var owner = new OwnerUser
        {
            ClientId = clientId, Email = email, DisplayName = name.Length > 100 ? name[..100] : name,
            CreatedAt = Now, Permissions = (int)OwnerRoles.For(role), SiteId = siteId,
        };
        ApplyLocked(owner, locked);
        db.OwnerUsers.Add(owner);
        Log(clientId, $"Phone login added on the shop PC for {email} ({OwnerRoles.NameOf(OwnerRoles.For(role))}).");
        await db.SaveChangesAsync();
        return owner;
    }

    /// <summary>
    /// A new password set on the shop PC. Also turns a console-made login into one that needs no recovery code. Its phones are signed out.
    /// </summary>
    public async Task<OwnerUser?> SetOwnerLockedPasswordAsync(int clientId, int ownerId, LoginKey.Locked locked, Guid? onlySite = null)
    {
        CheckLocked(locked);
        var owner = await OwnerAsync(clientId, ownerId, onlySite);
        if (owner is null) return null;
        ApplyLocked(owner, locked);
        await RevokeSessionsAsync(owner.Id);
        Log(clientId, $"Phone login password set on the shop PC for {owner.Email}.");
        await db.SaveChangesAsync();
        return owner;
    }

    /// <summary>
    /// A console-made login whose phone just opened the shop's data with the recovery code locks the key with the same password, so
    /// it needs only the password from then on. Its sessions stay: the password did not change, only how the cloud checks it.
    /// </summary>
    /// <para>An admin passes the branch it opened (<paramref name="branchId"/>): that branch's key is kept with its others.</para>
    public async Task<OwnerUser?> SwitchOwnerToPasswordUnlockAsync(int clientId, int ownerId, LoginKey.Locked locked, Guid? branchId = null)
    {
        CheckLocked(locked);
        var owner = await OwnerAsync(clientId, ownerId);
        if (owner is null) return null;
        ApplyLocked(owner, locked);
        if (owner.IsAdmin && branchId is { } branch)
        {
            owner.WrappedKey = null;
            await db.OwnerBranchKeys.Where(k => k.OwnerUserId == owner.Id).ExecuteDeleteAsync(); // locked with an older password, if any
            db.OwnerBranchKeys.Add(new OwnerBranchKey { OwnerUserId = owner.Id, SiteId = branch, WrappedKey = locked.WrappedKey, CreatedAt = Now });
        }
        Log(clientId, $"Phone login {owner.Email} now opens the shop data with its password (set from the phone after the recovery code).");
        await db.SaveChangesAsync();
        return owner;
    }

    private static void CheckLocked(LoginKey.Locked l)
    {
        if (!LoginKey.IsWellFormed(l.Salt, l.Iterations, l.Proof, l.WrappedKey))
            throw new AdminRuleException("bad_key", "The locked key is not in the expected form. Update Coduo POS on the shop PC.");
    }

    /// <summary>The cloud stores a hash of the proof (as if it were the password), the salt, the count and the locked key.</summary>
    private static void ApplyLocked(OwnerUser owner, LoginKey.Locked l)
    {
        owner.PasswordHash = PasswordHasher.Hash(l.Proof);
        owner.KeySalt = l.Salt;
        owner.KeyIterations = l.Iterations;
        owner.WrappedKey = l.WrappedKey;
    }

    /// <summary>A login of the client. With <paramref name="onlySite"/> (a branch PC asking), only a login of that branch: never an admin, never another branch's.</summary>
    private Task<OwnerUser?> OwnerAsync(int clientId, int ownerId, Guid? onlySite = null)
        => db.OwnerUsers.FirstOrDefaultAsync(u => u.Id == ownerId && u.ClientId == clientId
            && (onlySite == null || (u.SiteId == onlySite && !u.IsAdmin)));

    /// <summary>Signs every phone of this owner out, so a change takes effect now and not when the session would have ended.</summary>
    private async Task RevokeSessionsAsync(int ownerUserId)
    {
        var now = Now;
        foreach (var session in await db.OwnerSessions.Where(s => s.OwnerUserId == ownerUserId && s.RevokedAt == null).ToListAsync())
            session.RevokedAt = now;
    }

    public async Task<OwnerUser?> SetOwnerRoleAsync(int clientId, int ownerId, string? role, Guid? onlySite = null)
    {
        var owner = await OwnerAsync(clientId, ownerId, onlySite);
        if (owner is null) return null;
        var permissions = OwnerRoles.For(role);
        if ((int)permissions != owner.Permissions)
        {
            owner.Permissions = (int)permissions;
            // The phone keeps what it was told at sign-in; signing it out makes the new limits apply now.
            await RevokeSessionsAsync(owner.Id);
            Log(clientId, $"Phone login role for {owner.Email} set to {OwnerRoles.NameOf(permissions)}.");
            await db.SaveChangesAsync();
        }
        return owner;
    }

    /// <summary>A new made-up password, returned once; the owner's phones are signed out.</summary>
    public async Task<OwnerHandOver?> ResetOwnerPasswordAsync(int clientId, int ownerId)
    {
        var owner = await OwnerAsync(clientId, ownerId);
        if (owner is null) return null;
        var password = GeneratePassword();
        owner.PasswordHash = PasswordHasher.Hash(password);
        // The cloud cannot lock the shop key with a password it made up (it never holds the key), so the login goes back to needing the
        // recovery code. Setting the password again on the shop PC makes it password-unlocked.
        owner.KeySalt = null;
        owner.KeyIterations = null;
        owner.WrappedKey = null;
        // An admin types each branch's recovery code again.
        await db.OwnerBranchKeys.Where(k => k.OwnerUserId == owner.Id).ExecuteDeleteAsync();
        await RevokeSessionsAsync(owner.Id);
        Log(clientId, $"Phone login password reset for {owner.Email}.");
        await db.SaveChangesAsync();
        return new OwnerHandOver(owner, password);
    }

    public async Task<OwnerUser?> SetOwnerActiveAsync(int clientId, int ownerId, bool active)
    {
        var owner = await OwnerAsync(clientId, ownerId);
        if (owner is null) return null;
        if (owner.IsActive != active)
        {
            owner.IsActive = active;
            if (!active) await RevokeSessionsAsync(owner.Id);
            Log(clientId, active ? $"Phone login enabled for {owner.Email}." : $"Phone login disabled for {owner.Email}.");
            await db.SaveChangesAsync();
        }
        return owner;
    }

    public async Task<bool> RemoveOwnerAsync(int clientId, int ownerId, Guid? onlySite = null)
    {
        var owner = await OwnerAsync(clientId, ownerId, onlySite);
        if (owner is null) return false;
        await db.OwnerSessions.Where(s => s.OwnerUserId == ownerId).ExecuteDeleteAsync();
        db.OwnerUsers.Remove(owner);
        Log(clientId, $"Phone sign-in removed for {owner.Email}.");
        await db.SaveChangesAsync();
        return true;
    }
}
