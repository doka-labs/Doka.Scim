namespace Doka.EntityFrameworkCore.Scim;

internal readonly struct ScimSearchMeasurement : IDisposable
{
    private static readonly Histogram<double> s_duration = ScimTelemetry.Meter.CreateHistogram<double>(
        "doka.scim.search.duration",
        "s",
        "Elapsed time for a relational SCIM search attempt.");

    private readonly long? _start = s_duration.Enabled
        ? Stopwatch.GetTimestamp()
        : null;

    private readonly Activity? _activity;
    private readonly bool _multiple;

    public ScimSearchMeasurement(
        bool multiple
    )
    {
        _multiple = multiple;
        _activity = ScimTelemetry.Start("scim.store.search");
        _activity?.SetTag("scim.search.scope", Scope);
    }

    private string Scope => _multiple
        ? "root"
        : "collection";

    public void Dispose()
    {
        _activity?.Dispose();
        if (_start is { } start)
        {
            s_duration.Record(
                Stopwatch.GetElapsedTime(start)
                    .TotalSeconds,
                new KeyValuePair<string, object?>("scim.search.scope", Scope));
        }
    }
}
