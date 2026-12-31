using System.Net;
using System.Net.Sockets;

namespace Levante.AuditMesh.Sandbox;

/// <summary>Which resolved addresses an outgoing connection may use.</summary>
public static class AddressRules
{
    private static readonly IPNetwork[] Private =
        [.. ((string[])["10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "100.64.0.0/10", "127.0.0.0/8", "fc00::/7", "::1/128"]).Select(static text => IPNetwork.Parse(text))];

    // Link-local holds the metadata services of clouds, two of them are elsewhere. The rest is reserved or can hide an address of version 4.
    private static readonly IPNetwork[] Never =
    [
        .. ((string[])[
            "0.0.0.0/8", "169.254.0.0/16", "100.100.100.200/32", "fd00:ec2::254/128", "192.0.0.0/24", "192.0.2.0/24", "192.88.99.0/24", "198.18.0.0/15", "198.51.100.0/24", "203.0.113.0/24", "224.0.0.0/4", "240.0.0.0/4",
            "::/128", "64:ff9b::/96", "64:ff9b:1::/48", "100::/64", "2001::/23", "2001:db8::/32", "2002::/16", "fe80::/10", "fec0::/10", "ff00::/8",
        ]).Select(static text => IPNetwork.Parse(text)),
    ];

    public static bool IsAllowed(IPAddress address, bool privateHost)
    {
        var plain = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        return plain.AddressFamily is AddressFamily.InterNetwork or AddressFamily.InterNetworkV6
            && !Array.Exists(Never, network => network.Contains(plain))
            && (privateHost || !Array.Exists(Private, network => network.Contains(plain)));
    }
}
