using System.Buffers.Binary;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace PsbbnManager;

/// <summary>
/// Finds the PS2 on the local network. RiptOPL does not announce its NBD server, so this knocks on
/// the port of every address next to this computer and asks whoever answers which drives it has.
/// The PS2 is the one with a drive named "hdd0".
/// </summary>
static partial class Finder
{
    // The tests change these.
    internal static int Port = 10809;
    internal static Func<IEnumerable<IPAddress>> Addresses = Neighbors;
    internal static Func<string?, CancellationToken, Task<IPAddress?>> Find = Search;

    /// <summary>Tries the last known address first, and only then the others.</summary>
    internal static async Task<IPAddress?> Search(string? last, CancellationToken stop)
    {
        if (IPAddress.TryParse(last, out var known) && known.AddressFamily == AddressFamily.InterNetwork && await IsPs2(known, stop)) return known;
        using var done = CancellationTokenSource.CreateLinkedTokenSource(stop);
        await foreach (var attempt in Task.WhenEach(Addresses().Select(async a => await IsPs2(a, done.Token) ? a : null)))
        {
            if (await attempt is not { } found) continue;
            done.Cancel();
            return found;
        }
        return null;
    }

    static async Task<bool> IsPs2(IPAddress address, CancellationToken stop)
    {
        const ulong option = 0x49484156454F5054, reply = 0x3e889045565a9;      // "IHAVEOPT" and the magic number of the replies
        const uint list = 3, server = 2;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        using var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            limit.CancelAfter(1500);
            await s.ConnectAsync(new IPEndPoint(address, Port), limit.Token);
            limit.CancelAfter(3000);
            var hello = await Read(18);
            if (!hello.AsSpan(0, 8).SequenceEqual("NBDMAGIC"u8) || BinaryPrimitives.ReadUInt64BigEndian(hello.AsSpan(8)) != option) return false;

            var question = new byte[20];
            BinaryPrimitives.WriteUInt32BigEndian(question, (uint)hello[17] & 3);       // the server only takes its own flags back
            BinaryPrimitives.WriteUInt64BigEndian(question.AsSpan(4), option);
            BinaryPrimitives.WriteUInt32BigEndian(question.AsSpan(12), list);
            await s.SendAsync(question, limit.Token);
            // Listens to the end even after finding it: leaving with something unread would cut the PS2 off.
            var found = false;
            for (var n = 0; n < 16; n++)
            {
                var answer = await Read(20);
                var length = BinaryPrimitives.ReadUInt32BigEndian(answer.AsSpan(16));
                if (BinaryPrimitives.ReadUInt64BigEndian(answer) != reply) return false;
                if (BinaryPrimitives.ReadUInt32BigEndian(answer.AsSpan(12)) != server || length is < 4 or > 4096) return found;
                var data = await Read((int)length);
                found |= data.AsSpan().StartsWith("\0\0\0\u0004hdd0"u8);
            }
            return found;
        }
        catch (Exception e) when (e is SocketException or OperationCanceledException or IOException) { }
        return false;

        async Task<byte[]> Read(int length)
        {
            var b = new byte[length];
            for (var got = 0; got < length;)
            {
                var n = await s.ReceiveAsync(b.AsMemory(got), limit.Token);
                if (n == 0) throw new IOException();
                got += n;
            }
            return b;
        }
    }

    /// <summary>The 254 addresses around each private address of this computer.</summary>
    static IEnumerable<IPAddress> Neighbors()
    {
        try
        {
            return [.. NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback && !NotAHomeNetwork().IsMatch($"{n.Name}\n{n.Description}"))
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Select(a => a.Address.GetAddressBytes())
                .Where(a => a is [10, _, _, _] or [172, >= 16 and <= 31, _, _] or [192, 168, _, _])
                .SelectMany(a => Enumerable.Range(1, 254).Where(n => n != a[3]).Select(n => new IPAddress([a[0], a[1], a[2], (byte)n]))).Distinct()];
        }
        catch (NetworkInformationException) { return []; }
    }

    // Virtual machines, containers and VPNs.
    [GeneratedRegex(@"virtual|hyper-v|vmware|docker|podman|lima|wsl|vpn|tailscale|zerotier|wireguard|^(br-|veth|virbr|utun|tun|tap|wg|bridge)", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex NotAHomeNetwork();
}
