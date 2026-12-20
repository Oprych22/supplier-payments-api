using System.Diagnostics.Metrics;
using Payments.Api.Observability;

namespace Payments.UnitTests;

public class TelemetryTests
{
    [Fact]
    public void Approve_refusal_increments_counter_with_reason()
    {
        var seen = new List<(string Name, long Value, string? Reason)>();
        using var l = new MeterListener();
        l.InstrumentPublished = (i, ml) => { if (i.Meter.Name == "Payments.Api") ml.EnableMeasurementEvents(i); };
        l.SetMeasurementEventCallback<long>((i, v, tags, _) =>
        {
            string? r = null;
            foreach (var t in tags) if (t.Key == "reason") r = t.Value as string;
            seen.Add((i.Name, v, r));
        });
        l.Start();

        Telemetry.RecordRefusal("limit_exceeded");

        var m = Assert.Single(seen);
        Assert.Equal("payments.approval_refused", m.Name);
        Assert.Equal(1, m.Value);
        Assert.Equal("limit_exceeded", m.Reason);
    }
}
