using System;
using System.Diagnostics;
using System.Threading;
using DAW.Core.Net;

int port = args.Length > 0 && int.TryParse(args[0], out var p) ? p : Wire.RelayPort;
using var transport = new UdpTransport(port);
var relay = new Relay(transport);
var clock = Stopwatch.StartNew();
Console.WriteLine($"Dragon AR Warriors relay listening on UDP port {port}");

int rooms = -1;
while (true)
{
    relay.Update(clock.Elapsed.TotalSeconds);
    if (relay.RoomCount != rooms) Console.WriteLine($"rooms: {rooms = relay.RoomCount}");
    Thread.Sleep(2);
}
