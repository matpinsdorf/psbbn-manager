using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace PsbbnManager.Tests;

public sealed class FinderTests : IDisposable
{
    readonly TcpListener server = new(IPAddress.Loopback, 0);
    readonly int port = Finder.Port;
    readonly Func<IEnumerable<IPAddress>> addresses = Finder.Addresses;

    public FinderTests()
    {
        server.Start();
        Finder.Port = ((IPEndPoint)server.LocalEndpoint).Port;
        Finder.Addresses = () => [IPAddress.Parse("127.0.0.2"), IPAddress.Loopback];
    }

    public void Dispose() { server.Dispose(); (Finder.Port, Finder.Addresses) = (port, addresses); }

    /// <summary>Answers one client as lwNBD does, with these drives.</summary>
    async Task Serve(params string[] drives)
    {
        using var client = await server.AcceptTcpClientAsync();
        var s = client.GetStream();
        await s.WriteAsync("NBDMAGICIHAVEOPT\0\u0003"u8.ToArray());
        var question = new byte[20];
        await s.ReadExactlyAsync(question);
        Assert.Equal("00000003" + Convert.ToHexString("IHAVEOPT"u8) + "0000000300000000", Convert.ToHexString(question));
        foreach (var d in drives) await Reply(2, [0, 0, 0, (byte)d.Length, .. Encoding.ASCII.GetBytes(d + "PlayStation 2 HDD")]);
        await Reply(1, []);
        Assert.Equal(0, await s.ReadAsync(question));       // the client leaves first, without a word

        async Task Reply(uint kind, byte[] data)
        {
            var b = new byte[20];
            BinaryPrimitives.WriteUInt64BigEndian(b, 0x3e889045565a9);
            BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(8), 3);
            BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(12), kind);
            BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(16), (uint)data.Length);
            await s.WriteAsync((byte[])[.. b, .. data]);
        }
    }

    [Fact]
    public async Task FindsThePs2AmongTheNeighbors()
    {
        var serving = Serve("bios", "hdd0");
        Assert.Equal(IPAddress.Loopback, await Finder.Search("", default));
        await serving;
    }

    [Fact]
    public async Task TriesTheLastAddressFirst()
    {
        Finder.Addresses = () => throw new InvalidOperationException("should not look further");
        var serving = Serve("hdd0");
        Assert.Equal(IPAddress.Loopback, await Finder.Search("127.0.0.1", default));
        await serving;
    }

    [Fact]
    public async Task IgnoresAnotherNbdServer()
    {
        var serving = Serve("backup", "hdd0-old");
        Assert.Null(await Finder.Search("", default));
        await serving;
    }

    [Fact]
    public async Task IgnoresWhoeverStaysSilentOrTalksNonsense()
    {
        var silent = server.AcceptTcpClientAsync();
        Assert.Null(await Finder.Search("", default));
        (await silent).Dispose();
        var search = Finder.Search("", default);
        using var c = await server.AcceptTcpClientAsync();
        await c.GetStream().WriteAsync("HTTP/1.1 400 Bad Request\r\n\r\n"u8.ToArray());
        Assert.Null(await search);
    }

    [Fact]
    public void OnlyLooksAtTheHomeNetwork() =>
        Assert.All(addresses(), a => Assert.True(a.GetAddressBytes() is [10, ..] or [172, >= 16 and <= 31, ..] or [192, 168, ..], a.ToString()));
}
