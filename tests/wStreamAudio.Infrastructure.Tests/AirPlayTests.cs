using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Makaretu.Dns;
using Microsoft.Extensions.Logging.Abstractions;
using wStreamAudio.Core.Models;
using wStreamAudio.Infrastructure.AirPlay;
using Xunit;

namespace wStreamAudio.Infrastructure.Tests;

public sealed class AirPlayTests
{
    [Fact]
    public void Discovery_keeps_receivers_apart_that_share_an_address()
    {
        var message = new Message();
        foreach (var (id, name, port, et) in new[] { ("7FF3", "Bad", 43963, "0,1"), ("0006", "Kino      ", 7000, "0,4") })
        {
            var instance = new DomainName($"{id}@{name}", "_raop", "_tcp", "local");
            message.Answers.Add(new PTRRecord { Name = "_raop._tcp.local", DomainName = instance });
            message.AdditionalRecords.Add(new SRVRecord { Name = instance, Port = (ushort)port, Target = "Tower.local" });
            message.AdditionalRecords.Add(new TXTRecord { Name = instance, Strings = { "et=" + et, "am=Model" } });
        }
        message.AdditionalRecords.Add(new ARecord { Name = "Tower.local", Address = IPAddress.Parse("192.0.2.6") });

        var records = new AirPlayDiscovery.AirPlayRecords();
        records.Add(message, IPAddress.Parse("192.0.2.99"));

        Assert.Empty(records.TakeIncomplete());
        Assert.Equal([("7FF3", "Bad", "192.0.2.6", 43963, "0,1"), ("0006", "Kino", "192.0.2.6", 7000, "0,4")],
            records.Build().Select(d => (d.Id, d.FriendlyName, d.Host, d.Port, d.EncryptionTypes!)));
    }

    /// <summary>Fingerabdruck des Schlüssels, der zum bekannten privaten AirPort-Express-Schlüssel gehört.</summary>
    [Fact]
    public void AirPort_key_is_the_published_one()
    {
        using var rsa = RSA.Create();
        rsa.ImportFromPem(RaopSender.AirPortExpressPublicKeyPem);
        var modulus = rsa.ExportParameters(false).Modulus!;
        Assert.Equal((256, "E7D744F2A2E2788B", "82117625CDBF98447B"), (modulus.Length, Convert.ToHexString(modulus[..8]), Convert.ToHexString(modulus[^9..])));
    }

    [Theory]
    [InlineData("0,4", false)]
    [InlineData("0,1", false)]
    [InlineData("1", true)]
    public async Task Sender_completes_the_handshake_and_delivers_audio(string encryption, bool encrypted)
    {
        using var receiver = new Receiver();
        await using var sender = new RaopSender(NullLogger<RaopSender>.Instance);
        var device = new AirPlayDevice { Id = "x", FriendlyName = "x", Host = "127.0.0.1", Port = receiver.Port, EncryptionTypes = encryption };
        await sender.PlayAsync(device, 50);

        var pcm = new byte[352 * 4 * 2];
        for (var i = 0; i < pcm.Length; i++) pcm[i] = (byte)(i * 7);
        sender.PushPcmFrame(pcm, 44100);

        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var sync = (await receiver.Control.ReceiveAsync(limit.Token)).Buffer;
        var audio = (await receiver.Audio.ReceiveAsync(limit.Token)).Buffer;
        var timing = await receiver.AskTimeAsync(limit.Token);
        await sender.SetVolumeAsync(device, 0);
        await sender.StopAsync(device);

        Assert.Equal((0x90, 0xd4, 20), (sync[0], sync[1], sync.Length));
        Assert.Equal(0xE0, audio[1]);
        Assert.Equal(audio[4..8], sync[16..20]);
        Assert.Equal(44100u, BinaryPrimitives.ReadUInt32BigEndian(sync.AsSpan(16)) - BinaryPrimitives.ReadUInt32BigEndian(sync.AsSpan(4)));
        Assert.Equal(0xd3, timing[1]);
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }, timing[8..16]);
        if (!encrypted) Assert.Equal(pcm[..(352 * 4)], DecodeAlac(audio[12..]));
        Assert.Equal(encrypted, receiver.Requests.Any(r => r.Contains("a=rsaaeskey:")));
        Assert.Equal(encryption.Contains('4'), receiver.Requests.Any(r => r.StartsWith("POST /auth-setup")));
        Assert.Contains(receiver.Requests, r => r.StartsWith("ANNOUNCE") && r.Contains("a=rtpmap:96 AppleLossless"));
        Assert.Contains(receiver.Requests, r => r.Contains("volume: -15.000000"));
        Assert.Contains(receiver.Requests, r => r.Contains("volume: -144.000000"));
        Assert.StartsWith("TEARDOWN", receiver.Requests[^1]);
    }

    private static byte[] DecodeAlac(byte[] data)
    {
        var position = 0;
        uint Read(int bits)
        {
            uint value = 0;
            for (; bits > 0; bits--, position++) value = value << 1 | (uint)(data[position >> 3] >> (7 - (position & 7)) & 1);
            return value;
        }
        Assert.Equal(1u, Read(3));
        Read(16);
        Assert.Equal(1u, Read(1));
        Read(2);
        Assert.Equal(1u, Read(1));
        var pcm = new byte[Read(32) * 4];
        for (var i = 0; i < pcm.Length; i += 2) BinaryPrimitives.WriteUInt16LittleEndian(pcm.AsSpan(i), (ushort)Read(16));
        Assert.Equal(7u, Read(3));
        return pcm;
    }

    private sealed class Receiver : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly UdpClient _timing = new(0, AddressFamily.InterNetwork);
        private int _senderTimingPort;
        public UdpClient Audio { get; } = new(0, AddressFamily.InterNetwork);
        public UdpClient Control { get; } = new(0, AddressFamily.InterNetwork);
        public List<string> Requests { get; } = [];
        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
        private static int PortOf(UdpClient udp) => ((IPEndPoint)udp.Client.LocalEndPoint!).Port;

        public Receiver()
        {
            _listener.Start();
            _ = ServeAsync();
        }

        public async Task<byte[]> AskTimeAsync(CancellationToken ct)
        {
            var query = new byte[32];
            (query[0], query[1], query[3]) = (0x80, 0xd2, 0x07);
            for (byte i = 0; i < 8; i++) query[24 + i] = (byte)(i + 1);
            await _timing.SendAsync(query, new IPEndPoint(IPAddress.Loopback, _senderTimingPort), ct);
            return (await _timing.ReceiveAsync(ct)).Buffer;
        }

        private async Task ServeAsync()
        {
            using var client = await _listener.AcceptTcpClientAsync();
            using var reader = new StreamReader(client.GetStream(), Encoding.Latin1);
            while (await reader.ReadLineAsync() is { Length: > 0 } request)
            {
                var text = new StringBuilder(request).Append('\n');
                var (length, cseq, extra) = (0, "", "");
                while (await reader.ReadLineAsync() is { Length: > 0 } line)
                {
                    text.Append(line).Append('\n');
                    if (line.StartsWith("Content-Length:")) length = int.Parse(line[15..]);
                    if (line.StartsWith("CSeq:")) cseq = line[5..].Trim();
                    if (line.StartsWith("Transport:"))
                    {
                        _senderTimingPort = int.Parse(line.Split("timing_port=")[1]);
                        extra = $"Session: 1\r\nTransport: RTP/AVP/UDP;server_port={PortOf(Audio)};control_port={PortOf(Control)};timing_port={PortOf(_timing)}\r\n";
                    }
                }
                var body = new char[length];
                if (length > 0) await reader.ReadBlockAsync(body);
                Requests.Add(text.Append(body).ToString());
                await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes($"RTSP/1.0 200 OK\r\nCSeq: {cseq}\r\n{extra}\r\n"));
            }
        }

        public void Dispose()
        {
            _listener.Stop();
            Audio.Dispose();
            Control.Dispose();
            _timing.Dispose();
        }
    }
}
