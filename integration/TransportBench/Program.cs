using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using MultiplayerFix;

// Developer-only measurement of reliable bursts on a local socket pair. It uses Valve's open-source
// library, not the Steam client, and never runs inside the game. Pass the library as lib=<path> or in
// GNS_LIBRARY. Every other option takes a comma-separated list, and all combinations are measured:
//   mode   A 512 KiB queue, drop on refusal (original game)    B 2 MiB queue, drop on refusal
//          C 512 KiB queue and backlog                         D 2 MiB queue and backlog
//   burst  MiB sent within one frame        size   KiB per message
//   net    clean, or lossy for 100 ms round trip and 2% loss in each direction
//   stall  seconds before the receiver starts reading
//   rate   KiB/s, 256 is the library default                   timeout  connected timeout in ms
//   beat   ms between unreliable messages, 0 for none         runs     repetitions
var options = args.Select(a => a.Split('=', 2)).ToDictionary(a => a[0], a => a[1]);
string[] List(string key, string fallback) => options.GetValueOrDefault(key, fallback).Split(',');
int[] Numbers(string key, string fallback) => List(key, fallback).Select(int.Parse).ToArray();

Native.Load(Path.GetFullPath(options.GetValueOrDefault("lib") ?? Environment.GetEnvironmentVariable("GNS_LIBRARY") ??
    throw new ArgumentException("Set lib=<path> or GNS_LIBRARY")));
Console.WriteLine("mode,burst_mib,size_kib,net,stall_s,rate_kib,timeout_ms,run,attempted,first_try,refused,held," +
    "delivered,missing,corrupted,out_of_order,duplicated,last_ms,peak_backlog_bytes,longest_wait_ms,state,end," +
    "beats,beats_refused,beats_delivered,beat_median_ms,beat_max_ms");
var modes = List("mode", "A,B,C,D");
foreach (int rate in Numbers("rate", "4096"))
foreach (int timeout in Numbers("timeout", "10000"))
foreach (string net in List("net", "clean"))
foreach (int stall in Numbers("stall", "0"))
foreach (int burst in Numbers("burst", "1"))
foreach (int size in Numbers("size", "64"))
for (int run = 1; run <= Numbers("runs", "3")[0]; run++)
    // Rotate the order so that no mode always runs first.
    for (int i = 0; i < modes.Length; i++)
        Console.WriteLine(new Trial(modes[(i + run - 1) % modes.Length], burst, size, net, stall, rate, timeout, run,
            Numbers("beat", "0")[0]).Run());

internal sealed class Trial(string mode, int burst, int size, string net, int stall, int rate, int timeout, int run, int beat)
{
    // FishySteamworks reads at most this many messages per connection and frame.
    private const int ReadLimit = 256;
    private const double Frame = 1 / 60.0;
    private const byte Data = 0, Beat = 1;
    // A typical unreliable game packet stays below one network packet.
    private const int BeatLength = 1000;

    private readonly int length = size * 1024, attempted = burst * 1024 / size;
    private readonly Stopwatch clock = new();
    private readonly IntPtr[] pointers = new IntPtr[ReadLimit];
    private readonly List<double> delays = new();
    private readonly List<BacklogEvent> events = new();
    private uint sender, receiver;
    private SendBacklog? backlog;
    private bool[] seen = Array.Empty<bool>();
    private int first, refused, held, released, delivered, corrupted, disordered, duplicated, last = -1;
    private int beats, beatsRefused, peak;
    private double lastDelivery, longestWait;

    internal string Run()
    {
        bool lossy = net == "lossy";
        Native.Require(Native.SetGlobal(Native.Utils, Native.FakeLagSend, lossy ? 50 : 0) &&
            Native.SetGlobal(Native.Utils, Native.FakeLossSend, lossy ? 2f : 0f) &&
            Native.SetGlobal(Native.Utils, Native.TimeoutConnected, timeout) &&
            // The maximum must never drop below the minimum.
            Native.SetGlobal(Native.Utils, Native.SendRateMin, 1024) &&
            Native.SetGlobal(Native.Utils, Native.SendRateMax, rate * 1024) &&
            Native.SetGlobal(Native.Utils, Native.SendRateMin, rate * 1024), "Global configuration");
        Native.Require(Native.CreatePair(Native.Sockets, out sender, out receiver, true, IntPtr.Zero, IntPtr.Zero), "Socket pair");
        try
        {
            if (mode is "B" or "D")
                Native.Require(Native.SetConnection(Native.Utils, sender, Native.SendBufferSize, 2 * 1024 * 1024), "Queue size");
            if (mode is "C" or "D") backlog = new SendBacklog(report =>
            {
                events.Add(report.Event);
                longestWait = Math.Max(longestWait, report.LongestWait);
            });
            Thread.Sleep(300);
            Measure();
            var status = new int[64];
            string state = Native.Status(Native.Sockets, sender, status, 0, IntPtr.Zero) == 1 && status[0] == Native.Connected
                ? "connected" : "ended";
            return Row(state);
        }
        finally
        {
            Native.Close(Native.Sockets, sender, 0, IntPtr.Zero, false);
            Native.Close(Native.Sockets, receiver, 0, IntPtr.Zero, false);
        }
    }

    private void Measure()
    {
        seen = new bool[attempted];
        double limit = stall + 20 + 4.0 * burst * 1024 / rate, nextBeat = 0;
        double? complete = null;
        clock.Start();
        for (int i = 0; i < attempted; i++) SendReliable(Message(i));
        for (int frame = 1; clock.Elapsed.TotalSeconds < limit; frame++)
        {
            double now = clock.Elapsed.TotalSeconds;
            backlog?.Pump(now, (connection, data, flags) =>
            {
                var outcome = SendBacklog.Outcome(Send(connection, data, flags));
                if (outcome == SendOutcome.Accepted) released++;
                return outcome;
            });
            // Directly after the pump, when the queue has the least room for other traffic.
            if (beat > 0 && complete == null && now >= nextBeat)
            {
                nextBeat = now + beat / 1000.0;
                SendBeat();
            }
            if (now >= stall) Receive();
            // Keep reading briefly after the last expected message to notice duplicates.
            if (now >= stall && delivered == first + released && (backlog?.Count ?? 0) == 0) complete ??= now;
            else complete = null;
            if (now - complete > 0.5) break;
            double wait = frame * Frame - clock.Elapsed.TotalSeconds;
            if (wait > 0) Thread.Sleep(TimeSpan.FromSeconds(wait));
        }
    }

    private static int Send(uint connection, byte[] data, int flags) =>
        Native.Send(Native.Sockets, connection, data, (uint)data.Length, flags, out _);

    private void SendReliable(byte[] data)
    {
        if (backlog?.Pending(sender) != true)
        {
            int result = Send(sender, data, SendBacklog.Reliable);
            if (result == 1) { first++; return; }
            Native.Require(SendBacklog.Outcome(result) == SendOutcome.Full, $"Send ({result})");
            refused++;
        }
        if (backlog?.Hold(sender, data, SendBacklog.Reliable, clock.Elapsed.TotalSeconds) != true) return;
        held++;
        peak = Math.Max(peak, backlog.Bytes);
    }

    private void SendBeat()
    {
        var data = new byte[BeatLength];
        data[0] = Beat;
        BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(8), Stopwatch.GetTimestamp());
        beats++;
        if (Send(sender, data, 0) != 1) beatsRefused++;
    }

    // One kind byte, like the channel byte of the game transport, a sequence number and pseudorandom data.
    private byte[] Message(int index)
    {
        var data = new byte[length];
        uint x = (uint)(index + 1) * 2654435761 ^ (uint)run;
        foreach (ref uint word in MemoryMarshal.Cast<byte, uint>(data))
        {
            x ^= x << 13; x ^= x >> 17; x ^= x << 5;
            word = x;
        }
        data[0] = Data;
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(1), index);
        return data;
    }

    private void Receive()
    {
        int count = Native.Receive(Native.Sockets, receiver, pointers, ReadLimit);
        for (int i = 0; i < count; i++)
        {
            // SteamNetworkingMessage_t starts with the data pointer and the size.
            var data = new byte[Marshal.ReadInt32(pointers[i], IntPtr.Size)];
            Marshal.Copy(Marshal.ReadIntPtr(pointers[i]), data, 0, data.Length);
            Native.Release(pointers[i]);
            if (data.Length == BeatLength && data[0] == Beat)
            {
                delays.Add(Stopwatch.GetElapsedTime(BinaryPrimitives.ReadInt64LittleEndian(data.AsSpan(8))).TotalMilliseconds);
                continue;
            }
            int index = data.Length == length ? BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(1)) : -1;
            if (index < 0 || index >= attempted || !data.AsSpan().SequenceEqual(Message(index))) { corrupted++; continue; }
            if (seen[index]) { duplicated++; continue; }
            if (index < last) disordered++;
            seen[index] = true;
            last = Math.Max(last, index);
            delivered++;
            lastDelivery = clock.Elapsed.TotalMilliseconds;
        }
    }

    private string Row(string state)
    {
        delays.Sort();
        var values = new object[] { mode, burst, size, net, stall, rate, timeout, run, attempted, first, refused, held,
            delivered, seen.Count(x => !x), corrupted, disordered, duplicated, Math.Round(lastDelivery), peak,
            Math.Round(longestWait * 1000), state, events.Count == 0 ? "none" : events[^1], beats, beatsRefused, delays.Count,
            delays.Count == 0 ? "" : Math.Round(delays[delays.Count / 2]), delays.Count == 0 ? "" : Math.Round(delays[^1]) };
        return string.Join(',', values.Select(v => Convert.ToString(v, CultureInfo.InvariantCulture)));
    }
}
