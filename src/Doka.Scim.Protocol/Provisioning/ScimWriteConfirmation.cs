namespace Doka.Scim.Protocol.Provisioning;

internal sealed class ScimWriteConfirmation : IScimWriteConfirmation
{
    private readonly Func<bool> _eligible;
    private readonly IDataProtector _protector;
    private readonly string _requestDigest;
    private readonly Func<ScimResourceSnapshot, string[]?> _select;

    public ScimWriteConfirmation(
        IDataProtector protector,
        string requestDigest,
        Func<ScimResourceSnapshot, string[]?> select,
        Func<bool> eligible
    )
    {
        _protector = protector;
        _requestDigest = requestDigest;
        _select = select;
        _eligible = eligible;
    }

    public bool Eligible => _eligible();

    public string? Seal(
        string journalOperationId,
        ScimResourceSnapshot current
    )
    {
        try
        {
            return Commitment(journalOperationId, current) is { } digest
                ? Convert.ToBase64String(_protector.Protect(digest))
                : null;
        }
        catch (CryptographicException)
        {
            throw Unavailable();
        }
    }

    public bool Matches(
        string journalOperationId,
        ScimResourceSnapshot current,
        string evidence
    )
    {
        try
        {
            var stored = _protector.Unprotect(Convert.FromBase64String(evidence));
            try
            {
                return Commitment(journalOperationId, current) is { } expected
                    && CryptographicOperations.FixedTimeEquals(stored, expected);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(stored);
            }
        }
        catch (Exception error) when (error is CryptographicException or FormatException)
        {
            throw Unavailable();
        }
    }

    private static ScimProtocolException Unavailable() => new(
        ScimHttpStatusCodes.ServiceUnavailable,
        null,
        "Conditional write evidence protection is unavailable.");

    internal static bool IsOrdinaryRequest(
        ReadOnlyMemory<byte> bytes,
        int depth,
        ScimResourceTypeDefinition type,
        ImmutableArray<ScimPatchOperation> operations = default
    )
    {
        using var wire = JsonDocument.Parse(
            ScimJsonInput.WithoutPreamble(bytes),
            new JsonDocumentOptions { MaxDepth = depth });

        if (operations.IsDefault)
        {
            return ScimPrivateResponseCache.OnlyOrdinaryFields(
                type,
                JsonObject.Create(wire.RootElement)
                ?? throw new InvalidOperationException("Expected a resource object."));
        }

        // WHY: Unknown/ignored envelope fields can carry opaque host data outside the resolved PATCH assignments.
        var envelope = wire
            .RootElement
            .EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value, StringComparer.OrdinalIgnoreCase);

        if (envelope.Count != 2
            || !envelope.TryGetValue(ScimMessageMembers.Operations, out var items))
        {
            return false;
        }

        var index = 0;
        foreach (var item in items.EnumerateArray())
        {
            var operation = operations[index++];
            foreach (var entry in item.EnumerateObject())
            {
                if (entry.Name.Equals(ScimMessageMembers.Op, StringComparison.OrdinalIgnoreCase)
                    || entry.Name.Equals(ScimMessageMembers.Path, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!entry.Name.Equals(ScimMessageMembers.Value, StringComparison.OrdinalIgnoreCase)
                    || operation.Action == ScimPatchAction.Remove)
                {
                    return false;
                }
            }

            if (operation.Assignments.Any(assignment => ScimSensitiveFields.IsSensitive(assignment.Path.Parent)))
            {
                return false;
            }
        }

        return true;
    }

    internal static string? Digest(
        ReadOnlySpan<byte> bytes,
        bool ordinary,
        ScimProvisioningAccess access
    )
    {
        if (ordinary)
        {
            return Convert.ToHexString(SHA256.HashData(bytes));
        }

        if (access.ProtectedWriteCommitment is not { } bind)
        {
            return null;
        }

        var digest = SHA256.HashData(bytes);
        try
        {
            var bound = bind(digest);
            if (bound.Length < 32)
            {
                throw Unavailable();
            }

            return Convert.ToHexString(bound.Span);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(digest);
        }
    }

    private byte[]? Commitment(
        string operationId,
        ScimResourceSnapshot current
    ) => _select(current) is { } selected
        ? SHA256.HashData(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    requestDigest = _requestDigest,
                    operationId,
                    current.Revision,
                    selected,
                }))
        : null;
}
