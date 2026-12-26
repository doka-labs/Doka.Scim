namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Structured, source-owned SCIM password verifier stored on the user row.</summary>
[PublicAPI]
public sealed class ScimPasswordVerifier
{
    /// <summary>Gets the logical verifier format version.</summary>
    public int RecordVersion { get; internal set; }

    /// <summary>Gets the version of the credential preparation and input encoding.</summary>
    public string Preparation { get; internal set; } = "";

    /// <summary>Gets the KDF identifier.</summary>
    public string Algorithm { get; internal set; } = "";

    /// <summary>Gets the Argon2 algorithm version.</summary>
    public int AlgorithmVersion { get; internal set; }

    /// <summary>Gets total algorithmic memory in KiB.</summary>
    public int MemoryKiB { get; internal set; }

    /// <summary>Gets the number of Argon2 passes over the memory.</summary>
    public int Iterations { get; internal set; }

    /// <summary>Gets the Argon2 degree of parallelism, which changes the output.</summary>
    public int Lanes { get; internal set; }

    /// <summary>Gets the random salt of this assignment.</summary>
    [JsonIgnore]
    public byte[] Salt { get; internal set; } = [];

    /// <summary>Gets the complete KDF output.</summary>
    [JsonIgnore]
    public byte[] Tag { get; internal set; } = [];

    /// <summary>Gets the stable protection context for the versioned pepper message.</summary>
    public string? PepperContext { get; internal set; }

    /// <summary>Gets the nonsecret host reference for an explicitly selected versioned pepper context.</summary>
    public string? PepperReference { get; internal set; }
}
