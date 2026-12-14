using System.Security.Cryptography;
using System.Text;
using Common.Licensing;
using Coduo.Tools;
using CoduoStudio.Ui;
using static CoduoStudio.Ui.Theme;

namespace CoduoStudio;

/// <summary>
/// The Licence keys page: Machine ID + the day it ends in, signed key out.
/// Run it on YOUR machine only; it is never shipped to clients. It signs with the same private key
/// and the same codec as tools/LicenseIssuer, so keys from either tool are interchangeable.
/// </summary>
internal sealed class KeysPage : StudioPage
{
    private static readonly string SettingsPath = Path.Combine(MainForm.SettingsFolder, "settings.txt");

    private readonly TextBox _machine = new() { CharacterCasing = CharacterCasing.Upper, Font = MonoLarge, PlaceholderText = "XXXXX-XXXXX-XXXXX-XXXXX" };
    private readonly Label _machineHint = Kit.Hint();
    private readonly Label _seatsHint = Kit.Hint();
    private readonly Label _price = Kit.Hint();
    private readonly Label _untilCaption = Kit.Caption("Expires on");
    private readonly Label _untilHint = Kit.Hint();
    // Any day on the calendar: the type only suggests its usual length until a day is picked by hand.
    private readonly DateField _until = new(DateTime.Today, DateTime.Today.AddYears(10), DateTime.Today.AddDays(45));
    private bool _untilPicked;
    private bool _settingUntil;
    private readonly NumericUpDown _seats = new() { Minimum = 1, Maximum = LicenseCodec.MaxSeats, Value = 1 };

    // Order matters: Provisional, Trial, Full (see Generate).
    private readonly Segmented _kind = new(("Provisional", "Instalment sale"), ("Trial", "Evaluation"), ("Full", "Paid, never expires")) { SelectedIndex = 0 };

    // No default on purpose: a key must never come out as Pro because nobody looked at this choice.
    private readonly Segmented _plan = new(("Basic", "Selling, no suppliers"), ("Pro", "Every feature"));
    private readonly TextBox _customer = new() { PlaceholderText = "Optional: shown on the customer's License page" };
    private readonly TextBox _keyPath = new() { ReadOnly = true, Font = MonoSmall };
    private readonly TextBox _passphrase = new() { UseSystemPasswordChar = true, Enabled = false };
    private readonly Label _summary = Kit.Hint();
    private readonly TextBox _output = new()
    {
        Multiline = true, ReadOnly = true, Font = Mono,
        PlaceholderText = "The signed key appears here.",
    };
    private readonly PillButton _generate = new("Generate key", ButtonLook.Primary, GlyphKey);
    private readonly PillButton _copy = new("Copy key", ButtonLook.Secondary, GlyphCopy) { Enabled = false };
    private readonly PillButton _save = new("Save to file", ButtonLook.Secondary, GlyphSave) { Enabled = false };
    private readonly Label _cloudState = Kit.Hint();
    private readonly PillButton _cloudConnect = new("", ButtonLook.Secondary, GlyphCloud);
    private readonly PillButton _cloudImport = new("Send issued.csv", ButtonLook.Ghost);
    private readonly Label _cloudResult = Kit.Hint();

    public override string Glyph => GlyphKey;
    public override string Title => "Licence keys";
    public override string Note => "Sign a key for a shop's PC";
    public override string Subtitle => "Paste the Machine ID from the customer's License page, choose the plan, and sign.";
    public override IButtonControl DefaultButton => _generate;

    public KeysPage()
    {
        _keyPath.Text = LoadKeyPath();

        BuildLayout();
        Wire();
        RefreshMachineHint();
        RefreshSeatsHint();
        RefreshKind();
        RefreshPassphraseState();
    }

    /// <summary>The end date; the snapshots open its calendar.</summary>
    internal DateField Until => _until;

    /// <summary>For the snapshots: a plan and several PCs picked, so the price line can be looked at.</summary>
    internal void ShowExample()
    {
        _plan.SelectedIndex = 0;
        _seats.Value = 3;
    }

    private void BuildLayout()
    {
        var browse = new PillButton("Browse", ButtonLook.Secondary, GlyphFolder) { Margin = S(8, 4, 0, 4) };
        browse.Click += (_, _) => BrowseForKey();

        // Left: who and what.
        var licence = new Card("The licence", "Who it is for and what it allows");
        var untilStack = Kit.Stack(_untilCaption, _until, _untilHint);
        var seatsStack = Kit.Stack(Kit.Caption("PCs in the package"), new Field(_seats), _seatsHint);
        var form = Kit.Stack(
            Kit.Caption("Server Machine ID"), new Field(_machine) { Height = S(46) }, _machineHint,
            Kit.Caption("Customer"), new Field(_customer),
            Kit.Caption("Plan"), _plan,
            Kit.Caption("Type"), _kind,
            Kit.Columns(16, (untilStack, 50), (seatsStack, 50)));
        _machineHint.Margin = S(2, 2, 0, 0);
        // Beside the button, so the price never pushes it out of the window.
        _price.Margin = S(16, 6, 0, 0);
        var actions = Kit.Line(_generate, _price);
        actions.Margin = S(0, 18, 0, 0);
        Kit.Add(form, actions);
        licence.Controls.Add(form);

        // Right, top: what it is signed with, and where it is recorded.
        var signing = new Card("Signing", "Your private key never leaves this PC");
        var keyRow = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, BackColor = Color.Transparent, Margin = Padding.Empty };
        keyRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        keyRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var keyField = new Field(_keyPath) { Dock = DockStyle.Fill };
        keyRow.Controls.Add(keyField, 0, 0);
        keyRow.Controls.Add(browse, 1, 0);
        _cloudConnect.Margin = S(0, 4, 8, 4);
        _cloudImport.Margin = S(0, 4, 0, 4);
        var signingStack = Kit.Stack(
            Kit.Caption("Private key"), keyRow,
            Kit.Caption("Passphrase"), new Field(_passphrase),
            Kit.Caption("Cloud record"), _cloudState, Kit.Line(_cloudConnect, _cloudImport));
        signingStack.Controls[0].Margin = S(0, 0, 0, 2);
        signing.Controls.Add(signingStack);

        // Right, bottom: the key.
        var result = new Card("Signed key", "Send it to the customer: they paste it on their License page");
        var outputField = new Field(_output) { Dock = DockStyle.Fill, Margin = S(0, 0, 0, 0), BackColor = Faint };
        _output.BackColor = Faint;
        var resultFooter = Kit.Stack(_summary, _cloudResult, Kit.Line(_copy, _save));
        resultFooter.Dock = DockStyle.Bottom;
        result.Controls.Add(outputField);
        result.Controls.Add(resultFooter);

        var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, BackColor = Color.Transparent, Margin = S(8, 0, 0, 0) };
        right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        signing.Dock = DockStyle.Fill;
        signing.AutoSize = true;
        result.Dock = DockStyle.Fill;
        result.Margin = Padding.Empty;
        right.Controls.Add(signing, 0, 0);
        right.Controls.Add(result, 0, 1);

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Theme.Page };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        licence.Dock = DockStyle.Fill;
        licence.Margin = S(0, 0, 8, 0);
        grid.Controls.Add(licence, 0, 0);
        grid.Controls.Add(right, 1, 0);
        Controls.Add(grid);
    }

    private void Wire()
    {
        _machine.TextChanged += (_, _) => RefreshMachineHint();
        _seats.ValueChanged += (_, _) => RefreshSeatsHint();
        _kind.SelectedIndexChanged += (_, _) => { RefreshKind(); RefreshSeatsHint(); };
        _until.ValueChanged += (_, _) =>
        {
            if (!_settingUntil) _untilPicked = true;
            RefreshUntilHint();
        };
        _plan.SelectedIndexChanged += (_, _) =>
        {
            RefreshSeatsHint();
        };
        _generate.Click += (_, _) => Generate();
        _copy.Click += (_, _) =>
        {
            Clipboard.SetText(_output.Text);
            _summary.Say(Good, "Copied. Paste it in your message to the customer.");
        };
        _save.Click += (_, _) => SaveToFile();
        _cloudConnect.Click += (_, _) => ConnectOrDisconnect();
        _cloudImport.Click += async (_, _) => await SendIssuedCsvAsync();
        RefreshCloudState();
    }

    /// <summary>The usual length of each type (Provisional, Trial, Full), only to suggest a day.</summary>
    private static readonly int[] UsualDays = [45, 14, 365];

    private void RefreshKind()
    {
        var full = _kind.SelectedIndex == 2;
        _untilCaption.Text = full ? "Updates until" : "Expires on";
        if (!_untilPicked)
        {
            _settingUntil = true;
            _until.Value = DateTime.Today.AddDays(UsualDays[Math.Clamp(_kind.SelectedIndex, 0, 2)]);
            _settingUntil = false;
        }
        RefreshUntilHint();
    }

    private void RefreshUntilHint()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var until = DateOnly.FromDateTime(_until.Value);
        var length = until == today ? "Today" : Span(today, until) + " from today";
        _untilHint.Say(Muted, _kind.SelectedIndex == 2
            ? $"{length}. The POS never stops; versions released after this day will not run on this key."
            : $"{length}. Then a grace week, then the POS stops selling.");
    }

    /// <summary>"1 year 2 months", "3 months 4 days", "12 days": the time between two days, counted the way people pay.</summary>
    internal static string Span(DateOnly from, DateOnly to)
    {
        if (from > to) (from, to) = (to, from);
        var months = (to.Year - from.Year) * 12 + to.Month - from.Month;
        if (to.Day < from.Day) months--;
        if (from.AddMonths(months + 1) <= to) months++; // 31 Jan to 28 Feb is a whole month
        var days = to.DayNumber - from.AddMonths(months).DayNumber;
        static string N(int n, string one) => $"{n} {one}{(n == 1 ? "" : "s")}";
        var parts = new List<string>();
        if (months >= 12) parts.Add(N(months / 12, "year"));
        if (months % 12 > 0) parts.Add(N(months % 12, "month"));
        if (days > 0) parts.Add(N(days, "day"));
        return parts.Count == 0 ? "0 days" : string.Join(" ", parts);
    }

    // ---- cloud ----------------------------------------------------------------------------

    private void RefreshCloudState()
    {
        var link = CloudLicenseLog.Load();
        if (link is null) _cloudState.Say(Muted, "Not connected: keys are kept on this PC only (issued.csv next to the key).");
        else _cloudState.Say(Good, $"Connected to {link.Url} as {link.Username}. Each key is recorded there too.");
        _cloudConnect.Text = link is null ? "Connect" : "Disconnect";
        _cloudConnect.Look = link is null ? ButtonLook.Secondary : ButtonLook.Danger;
        _cloudImport.Visible = link is not null;
    }

    private void ConnectOrDisconnect()
    {
        if (CloudLicenseLog.Load() is not null)
        {
            if (MessageBox.Show(this, "Stop recording new keys in the cloud from this PC?", MainForm.AppName, MessageBoxButtons.YesNo) == DialogResult.Yes)
                CloudLicenseLog.Forget();
            RefreshCloudState();
            return;
        }
        using var dialog = new CloudConnectDialog();
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            RefreshCloudState();
            if (MessageBox.Show(this, "Connected. Send the keys you issued before (issued.csv) now?", MainForm.AppName, MessageBoxButtons.YesNo) == DialogResult.Yes)
                _ = SendIssuedCsvAsync();
        }
    }

    private async Task SendIssuedCsvAsync()
    {
        var link = CloudLicenseLog.Load();
        if (link is null) return;
        var log = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_keyPath.Text))!, "issued.csv");
        if (!File.Exists(log))
        {
            ShowCloudResult(false, "No issued.csv next to the private key yet.");
            return;
        }
        _cloudImport.Enabled = false;
        var (ok, message) = await CloudLicenseLog.ImportAsync(link, await File.ReadAllTextAsync(log));
        _cloudImport.Enabled = true;
        ShowCloudResult(ok, ok ? "issued.csv sent: " + message : "issued.csv not sent: " + message);
    }

    private async Task RecordInCloudAsync(string keyText)
    {
        var link = CloudLicenseLog.Load();
        if (link is null) { _cloudResult.Text = ""; return; }
        _cloudResult.Say(Muted, "Recording in the cloud...");
        var (ok, message) = await CloudLicenseLog.RecordAsync(link, keyText);
        ShowCloudResult(ok, message);
    }

    private void ShowCloudResult(bool ok, string message) => _cloudResult.Say(ok ? Good : Warn, message);

    private void RefreshSeatsHint()
    {
        var seats = (int)_seats.Value;
        LicensePlan? plan = _plan.SelectedIndex switch { 0 => LicensePlan.Basic, 1 => LicensePlan.Pro, _ => null };
        // What a year costs; a trial is free, so it shows nothing. (Choice order of the type: Provisional, Trial, Full.)
        _price.Say(Muted, plan is { } p && _kind.SelectedIndex != 1
            ? $"{Usd(PlanPrices.Licence(p, seats, furtherBranch: false))} a year\n{Usd(PlanPrices.Licence(p, seats, furtherBranch: true))} as a further branch"
            : "");
        if (seats == 1) _seatsHint.Say(Muted, "One PC.");
        // A shop on an older build refuses a Pro key for several PCs, and reads a Basic one as one PC.
        else _seatsHint.Say(Warn, $"The main PC + {seats - 1} more. Update the shop's Coduo POS first.");

        static string Usd(decimal amount) => "$" + amount.ToString("0", System.Globalization.CultureInfo.InvariantCulture);
    }

    private void RefreshMachineHint()
    {
        if (string.IsNullOrWhiteSpace(_machine.Text))
            _machineHint.Say(Muted, "From the customer's License page: four groups of five letters and digits.");
        else if (MachineId.TryParse(_machine.Text, out var id) && !id.IsEmpty)
            _machineHint.Say(Good, "Valid: " + id.Format());
        else
            _machineHint.Say(Bad, "Not a valid Machine ID (20 letters/digits expected).");
    }

    // ---- key file -------------------------------------------------------------------------

    private static string DefaultKeyPath()
    {
        var fromEnv = Environment.GetEnvironmentVariable("NEXPOS_LICENSE_KEY");
        return !string.IsNullOrWhiteSpace(fromEnv)
            ? Path.GetFullPath(fromEnv)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nexpos-license", "private.pem");
    }

    private static string LoadKeyPath()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var saved = File.ReadAllText(SettingsPath).Trim();
                if (saved.Length > 0) return saved;
            }
        }
        catch (IOException) { }
        return DefaultKeyPath();
    }

    private void BrowseForKey()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Select the Coduo POS private signing key",
            Filter = "PEM key (*.pem)|*.pem|All files (*.*)|*.*",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        _keyPath.Text = dialog.FileName;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, dialog.FileName);
        }
        catch (IOException) { /* remembering the path is a convenience only */ }
        RefreshPassphraseState();
    }

    private void RefreshPassphraseState()
    {
        var path = _keyPath.Text;
        var exists = File.Exists(path);
        var encrypted = exists && File.ReadAllText(path).Contains("ENCRYPTED PRIVATE KEY", StringComparison.Ordinal);
        _passphrase.Enabled = encrypted;
        _passphrase.PlaceholderText = !exists ? "Key file not found: use Browse"
            : encrypted ? "Required for this key"
            : "Not needed: this key is not encrypted";
        if (!encrypted) _passphrase.Clear();
    }

    private ECDsa LoadPrivateKey()
    {
        var path = _keyPath.Text;
        if (!File.Exists(path))
            throw new UserException($"No private key at:\n{path}\n\nUse Browse to select it.");

        var pem = File.ReadAllText(path);
        var key = ECDsa.Create();
        try
        {
            if (pem.Contains("ENCRYPTED PRIVATE KEY", StringComparison.Ordinal))
            {
                if (_passphrase.Text.Length == 0) throw new UserException("Enter the key passphrase.");
                key.ImportFromEncryptedPem(pem, _passphrase.Text);
            }
            else
            {
                key.ImportFromPem(pem);
            }
        }
        catch (CryptographicException)
        {
            key.Dispose();
            throw new UserException("Could not read the private key (wrong passphrase, or the file is damaged).");
        }
        catch
        {
            key.Dispose();
            throw;
        }
        return key;
    }

    // ---- issuing --------------------------------------------------------------------------

    private void Generate()
    {
        try
        {
            if (!MachineId.TryParse(_machine.Text, out var machine) || machine.IsEmpty)
                throw new UserException("Enter a valid Machine ID (XXXXX-XXXXX-XXXXX-XXXXX).");

            // Choice order is Provisional, Trial, Full; the enum order is Full, Provisional, Trial.
            var kind = _kind.SelectedIndex switch { 0 => LicenseKind.Provisional, 1 => LicenseKind.Trial, _ => LicenseKind.Full };

            var today = DateOnly.FromDateTime(DateTime.Now);
            var until = DateOnly.FromDateTime(_until.Value);
            if (until < today) throw new UserException("Pick today or a later day for the end date.");
            var serial = BitConverter.ToUInt32(RandomNumberGenerator.GetBytes(4));
            var plan = _plan.SelectedIndex switch
            {
                0 => LicensePlan.Basic,
                1 => LicensePlan.Pro,
                _ => throw new UserException("Choose a plan: Basic or Pro.")
            };
            var seats = (int)_seats.Value;
            var payload = new LicensePayload(kind, machine, today, until, serial, _customer.Text.Trim(), seats, plan);

            using var key = LoadPrivateKey();
            var keyText = LicenseCodec.Encode(payload, key);

            // Catch the classic mistake early: signing with a key the shipped app does not trust.
            if (!LicenseCodec.Decode(keyText, Convert.FromBase64String(LicensePublicKey.SpkiBase64)).Success)
                throw new UserException("This private key does NOT match the public key embedded in the app, so clients would reject the key.\n\nSelect the correct private key.");

            AppendToLog(payload);
            // Best effort, in the background: the key is valid whatever the cloud says.
            _ = RecordInCloudAsync(keyText);

            _output.Text = keyText;
            _copy.Enabled = _save.Enabled = true;
            var pcs = seats == 1 ? "1 PC" : $"{seats} PCs";
            _summary.Say(Ink, kind == LicenseKind.Full
                ? $"{machine.Format()}  ·  Full {plan}  ·  {pcs}  ·  updates until {until:yyyy-MM-dd}  ·  serial {payload.SerialText}"
                : $"{machine.Format()}  ·  {kind} {plan}  ·  {pcs}  ·  expires {until:yyyy-MM-dd} ({Span(today, until)})  ·  serial {payload.SerialText}");
        }
        catch (UserException ex)
        {
            _summary.Text = "";
            MessageBox.Show(this, ex.Message, MainForm.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void SaveToFile()
    {
        using var dialog = new SaveFileDialog { Filter = "Text file (*.txt)|*.txt", FileName = "nexpos-license.txt" };
        if (dialog.ShowDialog(this) == DialogResult.OK)
            File.WriteAllText(dialog.FileName, _output.Text + Environment.NewLine);
    }

    /// <summary>Keeps a CSV of everything issued, next to the private key (same file and format as the CLI issuer).</summary>
    private void AppendToLog(LicensePayload p)
    {
        var logPath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(_keyPath.Text))!, "issued.csv");
        var sb = new StringBuilder();
        if (!File.Exists(logPath)) sb.AppendLine("issued_on,customer,kind,valid_until,machine_id,serial,seats,plan");
        sb.AppendLine(string.Join(',',
            p.IssuedOn.ToString("yyyy-MM-dd"),
            "\"" + p.Customer.Replace("\"", "\"\"") + "\"",
            p.Kind,
            p.ValidUntil.ToString("yyyy-MM-dd"),
            p.Machine.Format(),
            p.SerialText,
            p.Seats,
            p.Plan));
        File.AppendAllText(logPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    private sealed class UserException(string message) : Exception(message);
}
