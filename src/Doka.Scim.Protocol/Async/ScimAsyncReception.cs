namespace Doka.Scim.Protocol.Async;

/// <summary>The moment a channel received a request, from which an accepted request measures its wait.</summary>
internal sealed record ScimAsyncReception(
    TimeProvider Clock,
    long Timestamp
)
{
    internal TimeSpan Elapsed => Clock.GetElapsedTime(Timestamp);
}
