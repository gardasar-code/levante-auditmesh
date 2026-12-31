using System.Net;
using System.Net.Sockets;

namespace Levante.AuditMesh.Sandbox;

/// <summary>Connects to the address that was checked. A second look at the name could give another one.</summary>
public static class GuardedSocket
{
    /// <exception cref="AddressRefusedException">The name leads to an address that is not allowed.</exception>
    public static async ValueTask<Stream> ConnectAsync(DnsEndPoint target, bool privateHost, CancellationToken ct)
    {
        var addresses = await Dns.GetHostAddressesAsync(target.Host, ct);
        if (addresses.Length == 0 || !Array.TrueForAll(addresses, address => AddressRules.IsAllowed(address, privateHost)))
        {
            throw new AddressRefusedException();
        }

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(addresses, target.Port, ct);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}

public sealed class AddressRefusedException() : Exception("The name leads to an address that is not allowed.");
