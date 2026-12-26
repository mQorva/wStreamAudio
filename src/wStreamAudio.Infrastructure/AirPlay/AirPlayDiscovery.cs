using System.Net;
using Makaretu.Dns;
using Microsoft.Extensions.Logging;
using wStreamAudio.Core.Abstractions;
using wStreamAudio.Core.Models;

namespace wStreamAudio.Infrastructure.AirPlay;

/// <summary>
/// Sucht AirPlay-1-Empfänger per mDNS über den Dienst <c>_raop._tcp</c>. Geräte, die nur AirPlay 2 anbieten,
/// kann die App nicht ansteuern und zeigt sie deshalb nicht an.
/// </summary>
public sealed class AirPlayDiscovery(ILogger<AirPlayDiscovery> log) : IAirPlayDiscovery
{
    private static readonly DomainName Service = new("_raop._tcp.local");

    public async Task<IReadOnlyList<AirPlayDevice>> DiscoverAsync(TimeSpan? timeout = null, CancellationToken ct = default)
    {
        var records = new AirPlayRecords();
        using var mdns = new MulticastService();
        mdns.AnswerReceived += (_, e) =>
        {
            IReadOnlyList<DomainName> incomplete;
            lock (records)
            {
                records.Add(e.Message, e.RemoteEndPoint.Address);
                incomplete = records.TakeIncomplete();
            }
            foreach (var name in incomplete)
            {
                mdns.SendQuery(name, type: DnsType.SRV);
                mdns.SendQuery(name, type: DnsType.TXT);
            }
        };
        mdns.NetworkInterfaceDiscovered += (_, _) => mdns.SendQuery(Service, type: DnsType.PTR);
        mdns.Start();

        var duration = timeout ?? TimeSpan.FromSeconds(5);
        await Task.Delay(duration / 3, ct).ConfigureAwait(false);
        // mDNS-Pakete können verloren gehen, daher einmal nachfragen.
        try { mdns.SendQuery(Service, type: DnsType.PTR); }
        catch (Exception ex) { log.LogDebug(ex, "mDNS-Nachfrage fehlgeschlagen"); }
        await Task.Delay(duration * 2 / 3, ct).ConfigureAwait(false);

        lock (records)
        {
            var devices = records.Build();
            foreach (var d in devices) Streaming.StreamLog.Write($"AirPlay: {d.FriendlyName} @ {d.Host}:{d.Port} id={d.Id} et={d.EncryptionTypes}");
            return devices;
        }
    }

    /// <summary>
    /// Sammelt die DNS-Einträge getrennt nach Dienstname. Eine Antwort kann mehrere Empfänger enthalten,
    /// und unter einer IP-Adresse können mehrere laufen (z.B. die Räume einer AirPlay-Brücke im LMS).
    /// </summary>
    internal sealed class AirPlayRecords
    {
        private sealed class Instance
        {
            public SRVRecord? Srv;
            public TXTRecord? Txt;
            public IPAddress? Sender;
            public bool Requested;
        }

        private readonly Dictionary<DomainName, Instance> _instances = [];
        private readonly Dictionary<DomainName, IPAddress> _addresses = [];

        public void Add(Message message, IPAddress sender)
        {
            foreach (var record in message.Answers.Concat(message.AdditionalRecords))
            {
                switch (record)
                {
                    case PTRRecord ptr when ptr.Name == Service: Get(ptr.DomainName, sender); break;
                    case SRVRecord srv when srv.Name.IsSubdomainOf(Service): Get(srv.Name, sender).Srv = srv; break;
                    case TXTRecord txt when txt.Name.IsSubdomainOf(Service): Get(txt.Name, sender).Txt = txt; break;
                    case ARecord a: _addresses[a.Name] = a.Address; break;
                }
            }
        }

        /// <summary>Empfänger, deren Port oder Eigenschaften noch fehlen. Jeder wird nur einmal genannt.</summary>
        public IReadOnlyList<DomainName> TakeIncomplete()
        {
            var open = _instances.Where(i => !i.Value.Requested && (i.Value.Srv is null || i.Value.Txt is null)).ToList();
            foreach (var i in open) i.Value.Requested = true;
            return open.Select(i => i.Key).ToList();
        }

        public IReadOnlyList<AirPlayDevice> Build()
        {
            var devices = new List<AirPlayDevice>();
            foreach (var (name, instance) in _instances)
            {
                if (instance.Srv is not { Port: > 0 } srv) continue;
                var host = _addresses.GetValueOrDefault(srv.Target) ?? instance.Sender;
                if (host is null) continue;

                // Dienstname: „<MAC>@<Anzeigename>._raop._tcp.local"
                var label = name.Labels[0];
                var at = label.IndexOf('@');
                var txt = (instance.Txt?.Strings ?? []).Select(s => s.Split('=', 2)).Where(p => p.Length == 2)
                    .GroupBy(p => p[0], StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First()[1], StringComparer.OrdinalIgnoreCase);
                devices.Add(new AirPlayDevice
                {
                    Id = at > 0 ? label[..at] : label,
                    FriendlyName = label[(at + 1)..].Trim(),
                    Host = (host.IsIPv4MappedToIPv6 ? host.MapToIPv4() : host).ToString(),
                    Port = srv.Port,
                    EncryptionTypes = txt.GetValueOrDefault("et"),
                    Model = txt.GetValueOrDefault("am"),
                });
            }
            return devices.OrderBy(d => d.FriendlyName, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        private Instance Get(DomainName name, IPAddress sender)
        {
            if (!_instances.TryGetValue(name, out var instance)) _instances[name] = instance = new Instance();
            instance.Sender ??= sender;
            return instance;
        }
    }
}
