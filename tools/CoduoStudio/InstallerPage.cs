using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using CoduoStudio.Ui;
using static CoduoStudio.Ui.Theme;

namespace CoduoStudio;

/// <summary>
/// The Installer page: choose live or test, set the version, and build a new Coduo POS installer.
/// Live and test are numbered separately ("version" and "testVersion" in package.json), so test builds never use up live numbers.
/// It writes the chosen one into package.json and runs build-electron.ps1 in the repository, showing its output as it goes.
/// </summary>
internal sealed class InstallerPage : StudioPage
{
    private const string LiveServer = "coduos.com";
    private const string TestServer = "nexpos.tryasp.net";
    private static readonly string RepoSettingPath = Path.Combine(MainForm.SettingsFolder, "repository.txt");
    private static readonly Regex VersionInPackage = new(@"(""version""\s*:\s*"")([^""]*)("")", RegexOptions.Compiled);
    private static readonly Regex TestVersionInPackage = new(@"(""testVersion""\s*:\s*"")([^""]*)("")", RegexOptions.Compiled);
    private static readonly Regex ThreeNumbers = new(@"^\d+\.\d+\.\d+$", RegexOptions.Compiled);
    private static readonly Regex AnsiCodes = new(@"\x1B\[[0-9;?]*[A-Za-z]", RegexOptions.Compiled);

    private readonly TextBox _repo = new() { ReadOnly = true, Font = MonoSmall };
    private readonly Label _repoHint = Kit.Hint();
    private readonly TextBox _version = new() { Font = MonoLarge, TextAlign = HorizontalAlignment.Center };
    private readonly PillButton _nextPatch = new("", ButtonLook.Ghost) { Compact = true, Margin = S(10, 9, 0, 0) };
    private readonly PillButton _nextMinor = new("", ButtonLook.Ghost) { Compact = true, Margin = S(4, 9, 0, 0) };
    private readonly PillButton _nextMajor = new("", ButtonLook.Ghost) { Compact = true, Margin = S(4, 9, 0, 0) };
    private readonly Label _versionHint = Kit.Hint();
    private readonly Segmented _server = new(("Live", LiveServer), ("Test", TestServer)) { SelectedIndex = 0 };
    private readonly Label _serverHint = Kit.Hint();
    private readonly Segmented _package = new(("Setup", "For customers"), ("Portable", "No install"), ("Both", "Two files")) { SelectedIndex = 0 };
    private readonly PillButton _build = new("Build installer", ButtonLook.Primary, GlyphPlay);
    private readonly PillButton _stop = new("Stop", ButtonLook.Danger, GlyphStop) { Visible = false };
    private readonly PillButton _openFolder = new("Open dist folder", ButtonLook.Ghost, GlyphFolder);
    private readonly Label _status = Kit.Hint();
    private readonly TextBox _log = new()
    {
        Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, WordWrap = true, Dock = DockStyle.Fill,
        Font = MonoSmall, BackColor = Theme.Console, ForeColor = ConsoleText, BorderStyle = BorderStyle.None,
    };

    private readonly ToolTip _tips = new();
    private Process? _process;
    private bool _stopped;
    private string? _lastBuilt;

    public override string Glyph => GlyphPackage;
    public override string Title => "Installer";
    public override string Note => "Build a new POS setup";
    public override string Subtitle => "Pick live or test, set its version, and build. The build runs build-electron.ps1 in the repository.";

    public InstallerPage()
    {
        BuildLayout();
        Wire();
        UseRepository(FindRepository());
        RefreshServerHint();
    }

    private bool IsTest => _server.SelectedIndex == 1;
    /// <summary>Live or test; the snapshots switch it.</summary>
    internal Segmented Server => _server;
    private string Channel => IsTest ? "test" : "live";

    public override IButtonControl DefaultButton => _build;

    public override bool CanClose(IWin32Window owner)
    {
        if (!IsBuilding) return true;
        var answer = MessageBox.Show(owner, "An installer is still being built. Stop the build and close?", MainForm.AppName,
            MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes) return false;
        Stop();
        return true;
    }

    public bool IsBuilding => _process is not null;

    public void Stop()
    {
        if (_process is null) return;
        _stopped = true;
        try { _process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { /* already finished */ }
    }

    // ---- layout ---------------------------------------------------------------------------

    private void BuildLayout()
    {
        var browse = new PillButton("Browse", ButtonLook.Secondary, GlyphFolder) { Margin = S(8, 4, 0, 4) };
        browse.Click += (_, _) => BrowseForRepository();

        var repoRow = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, BackColor = Color.Transparent, Margin = Padding.Empty };
        repoRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        repoRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        repoRow.Controls.Add(new Field(_repo) { Dock = DockStyle.Fill }, 0, 0);
        repoRow.Controls.Add(browse, 1, 0);

        var versionField = new Field(_version, 120);
        var versionLine = Kit.Line(versionField, _nextPatch, _nextMinor, _nextMajor);
        versionLine.Margin = Padding.Empty;

        var actions = Kit.Line(_build, _stop, _openFolder);
        actions.Margin = S(0, 20, 0, 0);
        _status.Margin = S(2, 10, 0, 0);

        var form = Kit.Stack(
            Kit.Caption("Repository"), repoRow, _repoHint,
            Kit.Caption("Server"), _server, _serverHint,
            Kit.Caption("Version"), versionLine, _versionHint,
            Kit.Caption("Package"), _package,
            actions, _status);
        form.Controls[0].Margin = S(0, 0, 0, 2);
        var setup = new Card("New version", "Everything the build needs") { Dock = DockStyle.Fill, Margin = S(0, 0, 8, 0) };
        setup.Controls.Add(form);

        var logCard = new Card("Build log", "What build-electron.ps1 prints, as it goes") { Dark = true, Dock = DockStyle.Fill, Margin = S(8, 0, 0, 0) };
        logCard.Controls.Add(_log);
        DarkScrollbars(_log);

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Theme.Page };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 47));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 53));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        grid.Controls.Add(setup, 0, 0);
        grid.Controls.Add(logCard, 1, 0);
        Controls.Add(grid);
    }

    private void Wire()
    {
        foreach (var bump in new[] { _nextPatch, _nextMinor, _nextMajor })
            bump.Click += (s, _) => _version.Text = ((Button)s!).Tag as string ?? _version.Text;
        _version.TextChanged += (_, _) => RefreshVersionHint();
        _server.SelectedIndexChanged += (_, _) =>
        {
            RefreshServerHint();
            UseRepository(_repo.Text); // live and test each have their own number
        };
        _build.Click += async (_, _) => await BuildAsync();
        _stop.Click += (_, _) => Stop();
        _openFolder.Click += (_, _) => OpenDist();
    }

    // ---- repository -----------------------------------------------------------------------

    private static bool IsRepository(string? path) =>
        !string.IsNullOrWhiteSpace(path) && File.Exists(Path.Combine(path, "build-electron.ps1")) && File.Exists(Path.Combine(path, "package.json"));

    /// <summary>The folder chosen last time, else the repository this keygen was built from, else nothing.</summary>
    private static string? FindRepository()
    {
        try
        {
            if (File.Exists(RepoSettingPath))
            {
                var saved = File.ReadAllText(RepoSettingPath).Trim();
                if (IsRepository(saved)) return saved;
            }
        }
        catch (IOException) { }

        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (IsRepository(dir.FullName)) return dir.FullName;
        return null;
    }

    private void BrowseForRepository()
    {
        using var dialog = new FolderBrowserDialog { Description = "Select the Coduo POS repository (the folder with build-electron.ps1)", UseDescriptionForTitle = true };
        if (IsRepository(_repo.Text)) dialog.InitialDirectory = _repo.Text;
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        if (!IsRepository(dialog.SelectedPath))
        {
            MessageBox.Show(this, "That folder has no build-electron.ps1 and package.json. Select the repository's top folder.", MainForm.AppName,
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        try
        {
            Directory.CreateDirectory(MainForm.SettingsFolder);
            File.WriteAllText(RepoSettingPath, dialog.SelectedPath);
        }
        catch (IOException) { /* remembering the folder is a convenience only */ }
        UseRepository(dialog.SelectedPath);
    }

    private void UseRepository(string? path)
    {
        _repo.Text = path ?? "";
        if (!IsRepository(path))
        {
            _repoHint.ForeColor = Bad;
            _repoHint.Text = "Repository not found. Use Browse to select the folder with build-electron.ps1.";
            _build.Enabled = false;
            return;
        }

        _build.Enabled = !IsBuilding;
        var current = ReadVersion(path!, IsTest);
        var branch = ReadBranch(path!);
        var last = LatestInstaller(path!, IsTest);
        _repoHint.ForeColor = Muted;
        _repoHint.Text = (branch is null ? "" : $"Branch {branch}.  ")
                         + (last is null ? $"No {Channel} installer built yet." : $"Last {Channel} installer: {last.Name} ({last.LastWriteTime:yyyy-MM-dd HH:mm}).");

        SuggestVersions(current);
        _version.Text = _nextPatch.Tag as string ?? current ?? "";
    }

    /// <summary>The last live or test number. A package.json from before they were separate has only one, so test starts from that.</summary>
    private static string? ReadVersion(string repo, bool test)
    {
        var text = File.ReadAllText(Path.Combine(repo, "package.json"));
        var match = test ? TestVersionInPackage.Match(text) : VersionInPackage.Match(text);
        if (test && !match.Success) match = VersionInPackage.Match(text);
        return match.Success ? match.Groups[2].Value : null;
    }

    private static string? ReadBranch(string repo)
    {
        try
        {
            var head = File.ReadAllText(Path.Combine(repo, ".git", "HEAD")).Trim();
            return head.StartsWith("ref: refs/heads/", StringComparison.Ordinal) ? head["ref: refs/heads/".Length..] : "detached " + head[..Math.Min(7, head.Length)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private static FileInfo? LatestInstaller(string repo, bool test)
    {
        var dist = new DirectoryInfo(Path.Combine(repo, "dist"));
        return dist.Exists ? dist.GetFiles("*.exe")
            .Where(f => Path.GetFileNameWithoutExtension(f.Name).EndsWith(" TEST", StringComparison.OrdinalIgnoreCase) == test)
            .OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault() : null;
    }

    // ---- version --------------------------------------------------------------------------

    private string? CurrentVersion => IsRepository(_repo.Text) ? ReadVersion(_repo.Text, IsTest) : null;

    private void SuggestVersions(string? current)
    {
        var buttons = new[] { _nextPatch, _nextMinor, _nextMajor };
        if (current is null || !ThreeNumbers.IsMatch(current) || !Version.TryParse(current, out var v))
        {
            foreach (var b in buttons) b.Visible = false;
            return;
        }
        string[] next = [$"{v.Major}.{v.Minor}.{v.Build + 1}", $"{v.Major}.{v.Minor + 1}.0", $"{v.Major + 1}.0.0"];
        string[] what = ["small fix", "new features", "big change"];
        for (var i = 0; i < 3; i++)
        {
            buttons[i].Visible = true;
            buttons[i].Tag = next[i];
            buttons[i].Text = next[i];
            _tips.SetToolTip(buttons[i], $"{next[i]}: {what[i]}");
        }
    }

    private void RefreshVersionHint()
    {
        var text = _version.Text.Trim();
        var current = CurrentVersion;
        if (!ThreeNumbers.IsMatch(text))
        {
            _versionHint.ForeColor = Bad;
            _versionHint.Text = "Use three numbers, like 2.6.7.";
            return;
        }

        var notHigher = current is not null && Version.TryParse(current, out var now) && Version.Parse(text) <= now;
        _versionHint.ForeColor = notHigher ? Warn : Muted;
        _versionHint.Text = (current is null ? "" : notHigher ? $"Not higher than the last {Channel} version, {current}. " : $"Last {Channel} version: {current}. ")
                            + $"Build date will be {DateTime.Now:yyyy-MM-dd}: Full licences whose updates ended before that will not run it.";
    }

    private void RefreshServerHint()
    {
        if (_server.SelectedIndex == 0)
        {
            _serverHint.ForeColor = Muted;
            _serverHint.Text = $"Shops connect to {LiveServer}. This is the one you give customers.";
            _build.Text = "Build installer";
            _build.Look = ButtonLook.Primary;
        }
        else
        {
            _serverHint.ForeColor = Warn;
            _serverHint.Text = $"Connects to the test site {TestServer}. The file name ends in TEST: never give it to a customer.";
            _build.Text = "Build TEST installer";
            _build.Look = ButtonLook.Danger;
        }
    }

    /// <summary>Writes the new live or test version into package.json, changing nothing else in the file.</summary>
    private static void WriteVersion(string repo, string version, bool test)
    {
        var path = Path.Combine(repo, "package.json");
        var bytes = File.ReadAllBytes(path);
        var hasBom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        var text = new UTF8Encoding(false).GetString(bytes, hasBom ? 3 : 0, bytes.Length - (hasBom ? 3 : 0));
        var updated = test && !TestVersionInPackage.IsMatch(text)
            ? VersionInPackage.Replace(text, m => $"{m.Value},{(text.Contains("\r\n") ? "\r\n" : "\n")}  \"testVersion\": \"{version}\"", 1)
            : (test ? TestVersionInPackage : VersionInPackage).Replace(text, m => m.Groups[1].Value + version + m.Groups[3].Value, 1);
        File.WriteAllText(path, updated, new UTF8Encoding(hasBom));
    }

    // ---- building -------------------------------------------------------------------------

    private async Task BuildAsync()
    {
        if (IsBuilding) return;
        var repo = _repo.Text;
        if (!IsRepository(repo))
        {
            ShowWarning("Select the repository first (Browse).");
            return;
        }

        var version = _version.Text.Trim();
        if (!ThreeNumbers.IsMatch(version))
        {
            ShowWarning("Enter the version as three numbers, like 2.6.7.");
            return;
        }

        var test = IsTest;
        var current = ReadVersion(repo, test);
        if (current is not null && Version.TryParse(current, out var now) && Version.Parse(version) <= now)
        {
            var again = MessageBox.Show(this, $"{version} is not higher than the last {Channel} version, {current}.\n\nBuild it anyway?", MainForm.AppName,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (again != DialogResult.Yes) return;
        }

        var type = _package.SelectedIndex switch { 1 => "win-portable", 2 => "win", _ => "win-installer" };

        try
        {
            WriteVersion(repo, version, test);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowWarning("Could not write the version into package.json:\n" + ex.Message);
            return;
        }

        _log.Clear();
        AppendLog($"Coduo POS {version} - {(test ? "TEST build for " + TestServer : "live build for " + LiveServer)} - {_package.SelectedTitle}");
        AppendLog(current == version ? $"The {Channel} version in package.json already is {version}." : $"The {Channel} version in package.json: {current} -> {version}");
        AppendLog("");

        var command = "[Console]::OutputEncoding = [Text.Encoding]::UTF8; "
                      + $"& '.\\build-electron.ps1' {type}{(test ? " -Test" : "")}; exit $LASTEXITCODE";
        var start = new ProcessStartInfo("powershell.exe")
        {
            WorkingDirectory = repo,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", command })
            start.ArgumentList.Add(arg);
        start.Environment["NO_COLOR"] = "1";
        start.Environment["FORCE_COLOR"] = "0";

        var clock = Stopwatch.StartNew();
        var startedAt = DateTime.Now;
        _stopped = false;
        _lastBuilt = null;
        SetBuilding(true);
        SetStatus(Ink, $"Building {version}... this takes a few minutes.");

        try
        {
            using var process = new Process { StartInfo = start };
            process.OutputDataReceived += (_, e) => { if (e.Data is not null) Post(e.Data); };
            process.ErrorDataReceived += (_, e) => { if (e.Data is not null) Post(e.Data); };
            process.Start();
            _process = process;
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            await process.WaitForExitAsync();

            var took = clock.Elapsed.TotalMinutes >= 1 ? $"{(int)clock.Elapsed.TotalMinutes}m {clock.Elapsed.Seconds}s" : $"{clock.Elapsed.Seconds}s";
            if (_stopped)
            {
                SetStatus(Warn, $"Stopped after {took}. The {Channel} version stays at {version}.");
            }
            else if (process.ExitCode != 0)
            {
                SetStatus(Bad, $"The build failed after {took} (exit code {process.ExitCode}). The log says why. The {Channel} version stays at {version}.");
            }
            else
            {
                var built = new DirectoryInfo(Path.Combine(repo, "dist")).GetFiles("*.exe")
                    .Where(f => f.LastWriteTime >= startedAt.AddSeconds(-2))
                    .OrderBy(f => f.Name)
                    .ToList();
                _lastBuilt = built.FirstOrDefault(f => f.Name.Contains("Setup", StringComparison.OrdinalIgnoreCase))?.FullName ?? built.FirstOrDefault()?.FullName;
                SetStatus(test ? Warn : Good,
                    built.Count == 0 ? $"Finished in {took}, but no new .exe is in dist. Check the log."
                                     : $"Done in {took}: {string.Join(", ", built.Select(f => f.Name))}");
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            SetStatus(Bad, "Could not start PowerShell: " + ex.Message);
        }
        finally
        {
            _process = null;
            SetBuilding(false);
            UseRepository(repo);
            if (_lastBuilt is null) _version.Text = version; // not built: keep it on screen to try again; built: the next number is suggested
        }
    }

    private void SetBuilding(bool building)
    {
        _build.Enabled = !building && IsRepository(_repo.Text);
        _stop.Visible = building;
        _version.Enabled = _server.Enabled = _package.Enabled = !building;
        _nextPatch.Enabled = _nextMinor.Enabled = _nextMajor.Enabled = !building;
    }

    /// <summary>Output arrives on other threads; it is dropped once the window is closing.</summary>
    private void Post(string line)
    {
        if (IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(() => AppendLog(line)); }
        catch (InvalidOperationException) { /* handle gone while closing */ }
    }

    private void AppendLog(string line)
    {
        _log.AppendText(AnsiCodes.Replace(line, "") + Environment.NewLine);
    }

    private void SetStatus(Color color, string text)
    {
        _status.ForeColor = color;
        _status.Text = text;
    }

    private void OpenDist()
    {
        if (_lastBuilt is not null && File.Exists(_lastBuilt))
        {
            Process.Start("explorer.exe", $"/select,\"{_lastBuilt}\"");
            return;
        }
        var dist = Path.Combine(_repo.Text, "dist");
        if (Directory.Exists(dist)) Process.Start("explorer.exe", $"\"{dist}\"");
        else ShowWarning("There is no dist folder yet. Build an installer first.");
    }

    private void ShowWarning(string message) =>
        MessageBox.Show(this, message, MainForm.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
}
