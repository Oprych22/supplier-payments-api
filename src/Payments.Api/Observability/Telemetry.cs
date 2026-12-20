using System.Diagnostics;
using System.Diagnostics.Metrics;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Payments.Api.Payments;

namespace Payments.Api.Observability;

public static class Telemetry
{
    public const string MeterName = "Payments.Api";
    public static readonly Meter Meter = new(MeterName);
    static readonly Counter<long> Created = Meter.CreateCounter<long>("payments.created");
    static readonly Counter<long> Released = Meter.CreateCounter<long>("payments.released");
    static readonly Counter<long> Refused = Meter.CreateCounter<long>("payments.approval_refused");
    static readonly Histogram<double> ApproveDuration = Meter.CreateHistogram<double>("payments.approve.duration", "ms");

    public static void RecordCreated() => Created.Add(1);
    public static void RecordReleased() => Released.Add(1);
    public static void RecordRefusal(string reason) => Refused.Add(1, new KeyValuePair<string, object?>("reason", reason));

    /// <summary>Records the outcome and duration of one approve request (call after the handler's work is committed).</summary>
    public static void RecordApprove(ApproveResult? r, long startTimestamp)
    {
        switch (r)
        {
            case ApproveResult.Released: RecordReleased(); break;
            case ApproveResult.AlreadyReleased: RecordRefusal("already_released"); break;
            case ApproveResult.LimitExceeded: RecordRefusal("limit_exceeded"); break;
            case ApproveResult.Refused { Decision: ApproveDecision.SelfApproval }: RecordRefusal("self_approval"); break;
            case ApproveResult.Refused { Decision: ApproveDecision.NotFound }: break;
            case ApproveResult.Refused { Decision: ApproveDecision.UnknownUser }: RecordRefusal("unknown_user"); break;
            case null: break;
            case ApproveResult.Refused: RecordRefusal("forbidden_role"); break;
        }
        ApproveDuration.Record(Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds);
    }

    public static void AddPaymentsTelemetry(this WebApplicationBuilder builder)
    {
        var console = builder.Configuration.GetValue("Otel:Console", builder.Environment.IsDevelopment());
        var otlp = !string.IsNullOrEmpty(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]);
        var resource = ResourceBuilder.CreateDefault().AddService("payments-api", serviceInstanceId: Environment.MachineName);

        builder.Logging.ClearProviders();
        builder.Logging.AddJsonConsole(o => { o.IncludeScopes = true; o.UseUtcTimestamp = true; });
        builder.Logging.AddOpenTelemetry(o =>
        {
            o.SetResourceBuilder(resource);
            o.IncludeFormattedMessage = true;
            if (console) o.AddConsoleExporter();
            if (otlp) o.AddOtlpExporter();
        });

        var ot = builder.Services.AddOpenTelemetry();
        ot.ConfigureResource(r => r.AddService("payments-api", serviceInstanceId: Environment.MachineName));
        ot.WithTracing(t =>
        {
            t.AddAspNetCoreInstrumentation().AddSqlClientInstrumentation();
            if (console) t.AddConsoleExporter();
            if (otlp) t.AddOtlpExporter();
        });
        ot.WithMetrics(m =>
        {
            m.AddAspNetCoreInstrumentation().AddMeter(MeterName);
            if (console) m.AddConsoleExporter();
            if (otlp) m.AddOtlpExporter();
        });
    }
}
