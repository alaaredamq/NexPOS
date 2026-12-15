using System.Net;
using System.Net.Sockets;

namespace Web.ShopNetwork;

public enum OpenShopNetworkOutcome { Open, FirewallRefused, PortTaken }

/// <summary>Turns the shop network on and off on the main PC: firewall, listening address, and keeping the PC awake.</summary>
public sealed class ShopNetworkSwitch(ShopNetworkSettings settings, IShopFirewall firewall, KeepAwake awake) : IHostedService
{
    public bool Enabled => settings.Enabled;
    public int Port => settings.Port;

    /// <summary>On, but Windows would turn the other PCs away (the rule was removed, or the program moved).</summary>
    public bool FirewallOpen => firewall.IsOpen(settings.Port);

    public async Task<OpenShopNetworkOutcome> OpenAsync(CancellationToken ct)
    {
        if (!settings.Enabled && !PortIsFree()) return OpenShopNetworkOutcome.PortTaken;
        // Before listening, or Windows shows its own "allow access?" box as well.
        if (!await firewall.OpenAsync(settings.Port, ct)) return OpenShopNetworkOutcome.FirewallRefused;
        settings.Save(true);
        awake.Set(true);
        return OpenShopNetworkOutcome.Open;
    }

    public void Close()
    {
        settings.Save(false);
        awake.Set(false);
    }

    private bool PortIsFree()
    {
        try
        {
            using var probe = new TcpListener(IPAddress.Any, settings.Port);
            probe.Start();
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    Task IHostedService.StartAsync(CancellationToken ct)
    {
        awake.Set(settings.Enabled);
        return Task.CompletedTask;
    }

    Task IHostedService.StopAsync(CancellationToken ct) => Task.CompletedTask;
}
