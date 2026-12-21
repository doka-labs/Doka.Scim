namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Host-selected parameters for new Argon2id version 19 verifier records.</summary>
[PublicAPI]
public sealed class ScimPasswordProfile
{
    /// <summary>Defaults to 19 MiB, two passes, one lane, a 16-byte salt and a 32-byte tag.</summary>
    public ScimPasswordProfile(
        int memoryKiB = 19456,
        int iterations = 2,
        int lanes = 1,
        int saltBytes = 16,
        int tagBytes = 32,
        int minimumCodePoints = 15,
        int maximumCodePoints = 1024
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(lanes);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(lanes, 0xFFFFFF);
        ArgumentOutOfRangeException.ThrowIfLessThan(memoryKiB, checked(8 * lanes));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(iterations);
        ArgumentOutOfRangeException.ThrowIfLessThan(saltBytes, 8);
        ArgumentOutOfRangeException.ThrowIfLessThan(tagBytes, 4);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(minimumCodePoints);
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumCodePoints, minimumCodePoints);
        (MemoryKiB, Iterations, Lanes, SaltBytes, TagBytes, MinimumCodePoints, MaximumCodePoints) = (memoryKiB,
            iterations, lanes, saltBytes, tagBytes, minimumCodePoints, maximumCodePoints);
    }

    /// <summary>Additional trusted historical Argon2id parameter sets allowed for reading existing records.</summary>
    public ImmutableArray<ScimPasswordProfile> HistoricalProfiles { get; init; } = [];

    /// <summary>Gets the total memory cost in KiB.</summary>
    public int MemoryKiB { get; }

    /// <summary>Gets the number of passes.</summary>
    public int Iterations { get; }

    /// <summary>Gets the number of lanes.</summary>
    public int Lanes { get; }

    /// <summary>Gets the random salt length.</summary>
    public int SaltBytes { get; }

    /// <summary>Gets the complete derived tag length.</summary>
    public int TagBytes { get; }

    /// <summary>Gets the minimum prepared password length.</summary>
    public int MinimumCodePoints { get; }

    /// <summary>Gets the maximum prepared password length.</summary>
    public int MaximumCodePoints { get; }

    internal bool Matches(
        ScimPasswordVerifier verifier
    ) => verifier.MemoryKiB == MemoryKiB
        && verifier.Iterations == Iterations
        && verifier.Lanes == Lanes
        && verifier.Salt.Length == SaltBytes
        && verifier.Tag.Length == TagBytes;
}
