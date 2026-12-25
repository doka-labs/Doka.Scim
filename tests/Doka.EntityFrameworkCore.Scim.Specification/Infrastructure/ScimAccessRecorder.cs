using Doka.Scim.Protocol.Auditing;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>Keeps the access observations of a host in their order, or fails every record.</summary>
public sealed class ScimAccessRecorder : IScimAccessAudit
{
    private readonly ConcurrentQueue<ScimAccessObservation> _observations = new();

    /// <summary>Gets or sets whether the consumer fails after it received an observation.</summary>
    public bool Fails { get; set; }

    /// <summary>Gets the observations so far.</summary>
    public IReadOnlyList<ScimAccessObservation> Observations => _observations.ToArray();

    /// <inheritdoc />
    public Task RecordAsync(
        ScimAccessObservation observation,
        CancellationToken cancellationToken
    )
    {
        _observations.Enqueue(observation);

        return Fails
            ? Task.FromException(new InvalidOperationException("The audit store is unavailable."))
            : Task.CompletedTask;
    }

    /// <summary>Forgets the observations of the arranged steps.</summary>
    public void Clear() => _observations.Clear();
}
