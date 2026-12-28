using System.Net;
using System.Net.NetworkInformation;
using System.Text.Json;
using HarmonyWin.Desktop;
using LumiShare.Core.Network;

// Synthetic addresses on a fictitious private subnet. No adapters or sockets are opened.
internal static class ComputerDiscoveryTests
{
    internal static (Peer Ready, Peer Idle) Run(Action<bool, string> check)
    {
        LocalNic[] nics = [new("fixture", "offline", "nic-test", IPAddress.Parse("10.246.57.2"),
            IPAddress.Parse("255.255.255.0"), IPAddress.Parse("10.246.57.255"), null,
            100_000_000, NetworkInterfaceType.Ethernet, false, 1)];
        Peer? Parse(string name, int type, string ip, int capabilities = 455, string service = "port:45000,")
        {
            var body = JsonSerializer.SerializeToUtf8Bytes(new
            {
                deviceId = JsonSerializer.Serialize(new { UDID = "fixture-" + ip }),
                devicename = name, type, mode = 10, bType = 5, wlanIp = ip,
                serviceData = service, capabilityBitmap = new[] { capabilities }
            });
            byte[] packet = [0x42, 2, 0, 9, 1, 2, 0xBD, 2, .."device_discover"u8, 0x11, 50, 0xFF, ..body];
            return LanDiscovery.Parse(packet, IPAddress.Parse(ip));
        }

        var mac = Parse("Mac fixture", 12, "10.246.57.10")!;
        var idle = Parse("Idle computer", 12, "10.246.57.11", 192)!;
        var mate = Parse("Mate 60 fixture", 14, "10.246.57.12", 448)!;
        var tablet = Parse("Tablet fixture", 17, "10.246.57.13")!;
        var iphone = Parse("iPhone fixture", 14, "10.246.57.14")!;
        var visible = TransferService.SelectPeers([idle, mate, mac, tablet, iphone], nics);
        check(visible.Length == 5 && visible.Count(p => p.Kind == PeerKind.Computer) == 2,
            "type 12 computers and mobile endpoints coexist");
        var ready = visible.Single(p => p.Id == mac.Id);
        var inactive = visible.Single(p => p.Id == idle.Id);
        check(ready is { Kind: PeerKind.Computer, Accepts: true, Port: 45000 } && ready.Name == mac.Name &&
            ready.Ip == mac.Ip && inactive is { Kind: PeerKind.Computer, Accepts: false, Port: 45000 },
            "computer visibility and the advertised receive bit are independent");
        check(new[]{mate, tablet, iphone}.All(device => visible.Any(p => p.Id == device.Id &&
            p.Kind == device.Kind && p.Accepts && p.Endpoint == device.Endpoint)) &&
            mate.Kind == PeerKind.Phone && tablet.Kind == PeerKind.Tablet && iphone.Kind == PeerKind.Phone,
            "synthetic Mate, tablet and iPhone endpoints remain selectable");
        check(TransferService.SameTarget(ready, mac), "same computer survives a refresh");
        mac.Kind = PeerKind.Phone;
        check(!TransferService.SameTarget(ready, mac), "a different device kind requires reselection");
        mac.Kind = PeerKind.Computer;
        mac.Port = 0;
        mac.Accepts = false;
        check(ready.Port == 45000 && ready.Accepts && !ReferenceEquals(ready, mac),
            "later announcements cannot mutate the selected computer snapshot");
        check(Parse("No service", 12, "10.246.57.15", service: "") == null &&
            Parse("Zero port", 12, "10.246.57.16", service: "port:0,") == null &&
            TransferService.SelectPeers([mac], nics).Length == 0, "portless computers are excluded");
        var expired = Parse("Expired", 12, "10.246.57.17")!;
        expired.LastSeen = DateTimeOffset.UtcNow.AddMinutes(-3);
        var outside = Parse("Off subnet", 12, "10.246.58.18")!;
        var unknown = Parse("Unknown", 99, "10.246.57.19")!;
        var self = Parse("Local", 12, "10.246.57.2")!;
        check(TransferService.SelectPeers([expired, outside, unknown, self], nics).Length == 0 &&
            TransferService.SelectPeers([ready], []).Length == 0,
            "expired, local, unrelated networks, missing interfaces and unknown device kinds are excluded");
        check(Parse("Nonlocal", 12, "192.0.2.10") == null && Parse("Loopback", 12, "127.0.0.1") == null,
            "non-private and loopback discovery datagrams are ignored");
        return (ready, inactive);
    }
}
