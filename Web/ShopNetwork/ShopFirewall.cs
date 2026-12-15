using System.ComponentModel;
using System.Diagnostics;

namespace Web.ShopNetwork;

public interface IShopFirewall
{
    /// <summary>Whether Windows Firewall lets the shop's PCs in on <paramref name="port"/>.</summary>
    bool IsOpen(int port);

    /// <summary>Opens it. Windows asks the person at this PC for permission; false when they refuse or it fails.</summary>
    Task<bool> OpenAsync(int port, CancellationToken ct = default);
}

/// <summary>
/// The Windows Firewall rule of the shop network: this program, this port, and only from the PC's own network. Changing the firewall needs
/// administrator rights, which Coduo POS does not run with, so it starts itself once more, elevated, just for that
/// (<c>Web.exe --open-firewall 5643</c>).
/// </summary>
public sealed class ShopFirewall(ILogger<ShopFirewall> logger) : IShopFirewall
{
    private const string Argument = "--open-firewall";
    private const string RuleName = "Coduo POS shop network";

    /// <summary>Set for trying things out on one PC, where the firewall is not in the way.</summary>
    private static bool Skipped => Environment.GetEnvironmentVariable("NEXPOS_SKIP_FIREWALL") == "1";

    private static string NameFor(int port) => $"{RuleName} {port}";

    public bool IsOpen(int port) => Skipped || Netsh("show", "rule", $"name={NameFor(port)}") == 0;

    public async Task<bool> OpenAsync(int port, CancellationToken ct = default)
    {
        if (IsOpen(port)) return true;
        if (!OperatingSystem.IsWindows() || Environment.ProcessPath is not { } self) return false;
        try
        {
            using var elevated = Process.Start(new ProcessStartInfo(self, $"{Argument} {port}") { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden });
            if (elevated is null) return false;
            await elevated.WaitForExitAsync(ct);
            return IsOpen(port);
        }
        catch (Win32Exception e)
        {
            logger.LogWarning(e, "The firewall rule was not added (permission refused?)"); // 1223: the person pressed No
            return false;
        }
    }

    /// <summary>The elevated run. True when <paramref name="args"/> asked for it: the program then ends.</summary>
    public static bool RunIfAsked(string[] args)
    {
        if (args is not [Argument, var text] || !int.TryParse(text, out var port) || port is < 1 or > 65535) return false;
        // Windows may have asked earlier whether to let this program in; a "no" left blocking rules that would win over ours.
        Netsh("delete", "rule", "name=all", $"program={Environment.ProcessPath}");
        Environment.ExitCode = Netsh("add", "rule", $"name={NameFor(port)}", "dir=in", "action=allow", "protocol=TCP", $"localport={port}",
            $"program={Environment.ProcessPath}", "remoteip=localsubnet", "profile=any");
        return true;
    }

    private static int Netsh(params string[] rule)
    {
        try
        {
            var start = new ProcessStartInfo("netsh") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var part in (string[])["advfirewall", "firewall", .. rule]) start.ArgumentList.Add(part);
            using var process = Process.Start(start);
            if (process is null) return -1;
            process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            return process.ExitCode;
        }
        catch (Win32Exception)
        {
            return -1;
        }
    }
}
