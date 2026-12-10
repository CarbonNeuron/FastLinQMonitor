using FastLinQMonitor.Contracts;

namespace FastLinQMonitor.Web;

public sealed record ChartPoint(long Time, double? Value);
public sealed record ChartSeries(string Label, string Color, ChartPoint[] Points);

internal static class NetworkHistory
{
    public static (ChartSeries[] Traffic, ChartSeries[] Events) Build(List<NodeSnapshot> history, string port)
    {
        var traffic = new[]
        {
            Series(history, port, "Receive", "#53d8bb", c => c.RxBytes, 8d / 1_000_000),
            Series(history, port, "Transmit", "#7daafa", c => c.TxBytes, 8d / 1_000_000)
        };
        var events = new[]
        {
            Series(history, port, "RX pause", "#53d8bb", c => c.RxPauseFrames),
            Series(history, port, "TX pause", "#7daafa", c => c.TxPauseFrames),
            Series(history, port, "CRC", "#ff8484", c => c.RxCrcErrors),
            Series(history, port, "No buffer", "#e7bb6b", c => c.RxNoBufferDiscards),
            Series(history, port, "BRB discards", "#c9a2ff", c => c.RxBufferDiscards)
        };
        return (traffic, events);
    }

    private static ChartSeries Series(List<NodeSnapshot> snapshots, string address, string label, string color,
        Func<PortCounters, ulong?> counter, double scale = 1)
    {
        var points = new List<ChartPoint>(snapshots.Count);
        NodeSnapshot? previous = null;
        ulong? last = null;
        foreach (var snapshot in snapshots)
        {
            var sample = snapshot.Ports.FirstOrDefault(port => port.PciAddress == address);
            var current = sample is null ? null : counter(sample.Counters);
            var seconds = previous is null ? 0 : (snapshot.CapturedAt - previous.CapturedAt).TotalSeconds;
            var rate = previous?.BootId == snapshot.BootId && seconds is > 0 and <= 60 &&
                current is { } newer && last is { } older && newer >= older
                ? (newer - older) * scale / seconds
                : (double?)null;
            points.Add(new(snapshot.CapturedAt.ToUnixTimeMilliseconds(), rate));
            previous = snapshot;
            last = current;
        }
        return new(label, color, points.ToArray());
    }
}
