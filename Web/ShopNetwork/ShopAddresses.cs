using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Web.ShopNetwork;

public static class ShopAddresses
{
    /// <summary>This PC's addresses on the shop network. Adapters without a router (virtual machines) only when there is no other, and the usual shop ranges before a VPN's.</summary>
    public static IReadOnlyList<string> OfThisPc()
    {
        try
        {
            var all = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                .Select(n => n.GetIPProperties())
                .SelectMany(p => p.UnicastAddresses
                    .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && !a.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal))
                    .Select(a => (Address: a.Address.ToString(), HasRouter: p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(System.Net.IPAddress.Any)))))
                .ToList();
            var routed = all.Where(a => a.HasRouter).ToList();
            return (routed.Count > 0 ? routed : all).Select(a => a.Address).Distinct().OrderBy(a => IsShopRange(a) ? 0 : 1).ToList();
        }
        catch (NetworkInformationException)
        {
            return [];
        }
    }

    private static bool IsShopRange(string address)
    {
        var part = System.Net.IPAddress.Parse(address).GetAddressBytes();
        return part[0] == 10 || (part[0] == 172 && part[1] is >= 16 and < 32) || (part[0] == 192 && part[1] == 168);
    }
}
