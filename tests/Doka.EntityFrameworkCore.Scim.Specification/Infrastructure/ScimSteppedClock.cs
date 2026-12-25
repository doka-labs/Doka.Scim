namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>A clock that starts at a fixed time and moves only when a test advances it.</summary>
internal sealed class ScimSteppedClock : TimeProvider
{
    private DateTimeOffset _now = new(
        2026,
        1,
        2,
        3,
        4,
        5,
        TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    internal void Advance(
        TimeSpan by
    ) => _now += by;
}
