using System.Security.Cryptography;

namespace Doka.EntityFrameworkCore.Scim.Tests.Credentials;

/// <summary>A host cryptography that records its input and returns the SHA-256 value of it.</summary>
internal sealed class ScimRecordingCryptography : IScimPasswordCryptography
{
    internal List<byte[]> Inputs { get; } = [];

    public void Derive(
        ReadOnlySpan<byte> password,
        ReadOnlySpan<byte> salt,
        int memoryKiB,
        int iterations,
        int lanes,
        Span<byte> tag
    )
    {
        Inputs.Add(password.ToArray());
        SHA256.HashData(password, tag);
    }
}

/// <summary>A host assignment policy whose readiness and decision the test chooses.</summary>
internal sealed class ScimRecordingPolicy : IScimPasswordAssignmentPolicy
{
    internal Func<string, bool> Decide { get; init; } = _ => true;

    internal Func<CancellationToken, Task> Ready { get; init; } = _ => Task.CompletedTask;

    internal List<(string TenantId, string SourceId, string Password, string[] Context)> Decisions { get; } = [];

    public Task WaitUntilReadyAsync(
        CancellationToken cancellationToken
    ) => Ready(cancellationToken);

    public bool Allows(
        ScimProvisioningScope scope,
        ReadOnlySpan<byte> prepared,
        IReadOnlyList<string> context
    )
    {
        var password = Encoding.UTF8.GetString(prepared);
        Decisions.Add((scope.TenantId, scope.SourceId, password, context.ToArray()));

        return Decide(password);
    }
}

/// <summary>A host key service that holds HMAC keys by reference and can lose them.</summary>
internal sealed class ScimTestPepper : IScimPasswordPepper
{
    private const string Current = "v1";

    private readonly string? _context;

    public ScimTestPepper(
        string? context = null
    )
    {
        _context = context;
    }

    internal Dictionary<string, byte[]> Keys { get; } = new(StringComparer.Ordinal);

    public ScimPasswordPepperKey Resolve(
        ScimProvisioningScope scope
    ) => Key(Current);

    public ScimPasswordPepperKey ResolveVersion(
        ScimProvisioningScope scope,
        string contextId,
        string versionedKeyReference
    ) => Key(versionedKeyReference);

    private ScimTestPepperKey Key(
        string reference
    ) => Keys.TryGetValue(reference, out var material)
        ? ScimTestPepperKey.Create(_context, reference, material)
        : throw new InvalidOperationException("The key service lost " + reference + ".");
}

internal sealed class ScimTestPepperKey : ScimPasswordPepperKey
{
    private readonly byte[] _material;

    private ScimTestPepperKey(
        string reference,
        byte[] material
    ) : base(reference)
    {
        _material = material;
    }

    private ScimTestPepperKey(
        string context,
        string reference,
        byte[] material
    ) : base(context, reference)
    {
        _material = material;
    }

    internal static ScimTestPepperKey Create(
        string? context,
        string reference,
        byte[] material
    ) => context is null
        ? new ScimTestPepperKey(reference, material)
        : new ScimTestPepperKey(context, reference, material);

    public override void ComputeMac(
        ReadOnlySpan<byte> message,
        Span<byte> mac
    ) => HMACSHA256.HashData(_material, message, mac);
}
