using System.Diagnostics;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

/// <summary>Moves the clock of the body reception window at a chosen reading once armed.</summary>

// WHY: Admission, operation budgets and asynchronous work read the same clock a varying number of times per entry
// point, so only readings the body reader itself takes after arming are counted.
internal sealed class ScimReceptionClock : TimeProvider
{
    private int _armed;
    private int _expireAt = int.MaxValue;
    private int _readings;
    private long _seconds;

    internal int Readings => Volatile.Read(ref _readings);

    internal void Arm(
        int expireAt,
        long seconds = 301
    )
    {
        Volatile.Write(ref _seconds, seconds);
        Volatile.Write(ref _readings, 0);
        Volatile.Write(ref _expireAt, expireAt);
        Volatile.Write(ref _armed, 1);
    }

    public override long GetTimestamp()
    {
        var real = System.GetTimestamp();
        if (Volatile.Read(ref _armed) == 0
            || !IsReadByTheBodyReader())
        {
            return real;
        }

        return Interlocked.Increment(ref _readings) < Volatile.Read(ref _expireAt)
            ? 0
            : checked(Volatile.Read(ref _seconds) * TimestampFrequency);
    }

    private static bool IsReadByTheBodyReader()
    {
        var trace = new StackTrace();
        for (var index = 0; index < trace.FrameCount; index++)
        {
            var owner = trace
                .GetFrame(index)
                ?.GetMethod()
                ?.DeclaringType;

            if (owner is null
                || owner == typeof(ScimReceptionClock)
                || owner == typeof(TimeProvider))
            {
                continue;
            }

            return owner.FullName?.Contains("ScimIdentityBody", StringComparison.Ordinal) == true;
        }

        return false;
    }
}
