using System.Diagnostics.Metrics;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
/// Collects the activities of one trace and the counter values of one asynchronous flow from the SCIM sources.
/// </summary>
/// <remarks>
/// Listeners are process wide and test classes run in parallel. Activities are kept only for the trace the capture
/// started, and measurements only while the flow that recorded them runs under this capture, so other cases do not
/// leak in.
/// </remarks>
internal sealed class ScimTelemetryCapture : IDisposable
{
    private static readonly AsyncLocal<ScimTelemetryCapture?> s_current = new();
    private static readonly ActivitySource s_test = new("Doka.Scim.Tests.Telemetry");

    private readonly ConcurrentQueue<Activity> _activities = new();
    private readonly ActivityListener _activityListener;
    private readonly ConcurrentDictionary<(string Instrument, string Tag), long> _counts = new();
    private readonly MeterListener _meterListener;
    private readonly Activity _root;
    private readonly ConcurrentQueue<string> _started = new();
    private readonly ActivityTraceId _trace;

    internal ScimTelemetryCapture()
    {
        _activityListener = new ActivityListener
        {
            // WHY: A host that traces requests listens to the HTTP sources too; only then does the request continue
            // the caller's trace across the HTTP boundary.
            ShouldListenTo =
                source => source.Name.StartsWith("Doka.", StringComparison.Ordinal)
                    || source.Name is "Microsoft.AspNetCore" or "System.Net.Http",
            Sample = (ref _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStarted = activity =>
            {
                if (activity.TraceId == _trace)
                {
                    _started.Enqueue(activity.OperationName);
                }
            },
            ActivityStopped = activity =>
            {
                if (activity.TraceId == _trace)
                {
                    _activities.Enqueue(activity);
                }
            },
        };

        ActivitySource.AddActivityListener(_activityListener);
        _meterListener = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name.StartsWith("Doka.", StringComparison.Ordinal))
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            },
        };

        _meterListener.SetMeasurementEventCallback<long>(Record);
        _meterListener.Start();
        _root = s_test.StartActivity("test", ActivityKind.Internal, default(ActivityContext))
            ?? throw new InvalidOperationException("The test trace did not start.");

        _trace = _root.TraceId;
        s_current.Value = this;
    }

    /// <summary>Gets the names of the activities of the trace, in the order they started.</summary>

    // WHY: The fluent chain stays an explicit materialization instead of a spread.
    // ReSharper disable once UseCollectionExpression
    internal string[] Started => _started.ToArray();

    /// <summary>Gets the activities of the trace, in the order they stopped.</summary>

    // WHY: The fluent chain stays an explicit materialization instead of a spread.
    // ReSharper disable once UseCollectionExpression
    internal Activity[] Activities => _activities.ToArray();

    public void Dispose()
    {
        s_current.Value = null;
        _root.Dispose();
        _meterListener.Dispose();
        _activityListener.Dispose();
    }

    /// <summary>Ends the ambient trace, so work after it runs without a parent of its own.</summary>
    internal void Leave() => Activity.Current = _root.Parent;

    /// <summary>Gets the sum the flow recorded on the counter for measurements with the given tag value.</summary>
    internal long Count(
        string instrument,
        string tag
    ) => _counts.GetValueOrDefault((instrument, tag));

    private static void Record(
        Instrument instrument,
        long measurement,
        ReadOnlySpan<KeyValuePair<string, object?>> tags,
        object? state
    )
    {
        if (s_current.Value is not { } capture)
        {
            return;
        }

        foreach (var tag in tags)
        {
            capture._counts.AddOrUpdate(
                (instrument.Name, tag.Value?.ToString() ?? string.Empty),
                measurement,
                (_, sum) => sum + measurement);
        }
    }
}
