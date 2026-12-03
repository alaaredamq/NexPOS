using System.Globalization;
using System.Net;
using System.Net.Mail;
using System.Text;
using System.Threading.Channels;
using Cloud.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Cloud.Services;

/// <summary>A plain-text email to one or more people.</summary>
public sealed record OutgoingMail(IReadOnlyList<string> To, string Subject, string Text);

/// <summary>Sends email. The real one speaks SMTP (<see cref="SmtpMailSender"/>); the tests put a mailbox in its place.</summary>
public interface IMailSender
{
    Task SendAsync(OutgoingMail mail, CancellationToken cancel = default);
}

/// <summary>Sends through the SMTP account in Cloud:Mail.</summary>
public sealed class SmtpMailSender(IOptions<CloudOptions> options) : IMailSender
{
    public async Task SendAsync(OutgoingMail mail, CancellationToken cancel = default)
    {
        var s = options.Value.Mail;
        if (!s.IsSet) throw new InvalidOperationException("Email is not set up: Cloud:Mail needs a Host and a From address.");
        using var message = new MailMessage
        {
            From = new MailAddress(s.Sender, s.FromName),
            Subject = mail.Subject,
            Body = mail.Text,
            IsBodyHtml = false,
            BodyEncoding = Encoding.UTF8,
            SubjectEncoding = Encoding.UTF8,
        };
        foreach (var to in mail.To) message.To.Add(to);
        using var smtp = new SmtpClient(s.Host, s.Port)
        {
            EnableSsl = s.UseSsl,
            DeliveryMethod = SmtpDeliveryMethod.Network,
            Timeout = 20_000,
        };
        if (!string.IsNullOrWhiteSpace(s.UserName)) smtp.Credentials = new NetworkCredential(s.UserName, s.Password);
        await smtp.SendMailAsync(message, cancel);
    }
}

/// <summary>
/// Emails the provider when a shop sends the demo slip, so they hear about it with no console open. The visitor never waits for
/// the mail server: the request is queued here and sent in the background; a failure is logged and the request stays in the
/// console either way. Off until Cloud:Mail and Cloud:DemoAlertEmails are set.
/// </summary>
public sealed class DemoAlerts(IServiceScopeFactory scopes, IMailSender mail, IOptions<CloudOptions> options, PortalFormat format,
    ILogger<DemoAlerts> log) : BackgroundService
{
    private readonly Channel<int> _queue = Channel.CreateBounded<int>(new BoundedChannelOptions(500) { FullMode = BoundedChannelFullMode.DropOldest });

    /// <summary>The addresses in Cloud:DemoAlertEmails, cleaned up. Badly formed ones are left out.</summary>
    public IReadOnlyList<string> Recipients => (options.Value.DemoAlertEmails ?? "")
        .Split([',', ';', ' ', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Where(a => MailAddress.TryCreate(a, out _)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public bool IsOn => options.Value.Mail.IsSet && Recipients.Count > 0;

    /// <summary>Queues the email for a request just saved. Does nothing while email is off.</summary>
    public void Enqueue(int demoRequestId)
    {
        if (IsOn) _queue.Writer.TryWrite(demoRequestId);
    }

    /// <summary>Sends a sample now, so the provider can see the settings work. Throws what the mail server said.</summary>
    public async Task<IReadOnlyList<string>> SendTestAsync(CancellationToken cancel)
    {
        var to = Recipients;
        var sample = new DemoRequest { Id = 0, Name = "Sara", Phone = "+961 70 123 456", Business = "A minimarket with two counters, in Hamra", Plan = "Pro", CreatedAt = format.Now };
        var built = Build(sample, to);
        await mail.SendAsync(built with { Subject = "Test: " + built.Subject }, cancel);
        return to;
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        await foreach (var id in _queue.Reader.ReadAllAsync(stop))
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<ControlDbContext>();
                var request = await db.DemoRequests.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, stop);
                if (request is null) continue; // deleted before the mail went
                await mail.SendAsync(Build(request, Recipients), stop);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception e)
            {
                log.LogWarning(e, "Demo request {Id}: the email alert could not be sent. It is still on the console's Demo requests page.", id);
            }
        }
    }

    /// <summary>The email: who, what they sell, the number with call and WhatsApp links, and a link to the console page.</summary>
    public OutgoingMail Build(DemoRequest r, IReadOnlyList<string> to)
    {
        var what = r.Business.Length > 60 ? r.Business[..57] + "..." : r.Business;
        var text = new StringBuilder();
        text.AppendLine("A shop asked for a demo on the Coduo POS website.");
        text.AppendLine();
        void Line(string label, string? value) => text.AppendLine((label + ":").PadRight(16) + value);
        Line("Name", r.Name ?? "(not given)");
        Line("What they sell", r.Business);
        Line("Phone", r.Phone);
        if (r.Plan is not null) Line("Plan", r.Plan);
        Line("Sent", format.Local(r.CreatedAt).ToString("ddd d MMM yyyy, HH:mm", CultureInfo.InvariantCulture));
        text.AppendLine();
        var wa = MenuContact.WhatsAppLink(r.Phone, $"Hello{(r.Name is null ? "" : " " + r.Name)}, this is Coduo POS. You asked for a demo.");
        if (wa is not null) Line("WhatsApp them", wa);
        Line("Call them", MenuContact.PhoneLink(r.Phone));
        var site = options.Value.PublicUrl.TrimEnd('/');
        if (site.Length > 0)
        {
            text.AppendLine();
            text.AppendLine("Mark it done in the console: " + site + "/console/demos");
        }
        return new OutgoingMail(to, $"Demo request: {(r.Name is null ? "" : r.Name + ", ")}{what}", text.ToString());
    }
}
