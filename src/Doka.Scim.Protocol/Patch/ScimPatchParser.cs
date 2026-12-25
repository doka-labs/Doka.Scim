namespace Doka.Scim.Protocol.Patch;

/// <summary>
///     Decodes a PatchOp for a trusted resource and provisioning connection, including embedded Bulk data.
/// </summary>
[PublicAPI]
public static partial class ScimPatchParser
{
    internal const int DefaultMaximumOperations = 100;

    /// <summary>Gets the operation member that marks an operation on the element of a member agreement.</summary>
    /// <remarks>
    ///     WHY: The mark travels inside the rewritten request, so a queued or Bulk operation keeps it. It is read only
    ///     from a request that a member agreement rewrote, and the rewrite removes any mark the client sent.
    /// </remarks>
    internal const string AgreedElementMember = "urn:doka:scim:patch:agreedElement";

    /// <summary>Decodes a UTF-8 request and checks the operation count while reading its JSON tokens.</summary>
    public static ImmutableArray<ScimPatchOperation> Parse(
        ReadOnlyMemory<byte> utf8,
        ScimResourceTypeDefinition resource,
        ScimCompatibilityProfile profile = ScimCompatibilityProfile.Default,
        int maximumOperations = DefaultMaximumOperations,
        ScimFilterLimits? limits = null,
        int maximumJsonDepth = 64
    ) => ParseRewritten(
        utf8,
        resource,
        profile,
        maximumOperations,
        limits,
        maximumJsonDepth,
        false);

    /// <summary>
    ///     Decodes a UTF-8 request like <see cref="Parse" /> and, for a request that a member agreement rewrote,
    ///     honors the marks on operations of an agreed element.
    /// </summary>
    internal static ImmutableArray<ScimPatchOperation> ParseRewritten(
        ReadOnlyMemory<byte> utf8,
        ScimResourceTypeDefinition resource,
        ScimCompatibilityProfile profile,
        int maximumOperations,
        ScimFilterLimits? limits,
        int maximumJsonDepth,
        bool agreedElements
    )
    {
        ArgumentNullException.ThrowIfNull(resource);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumOperations);
        var expectsArray = false;
        var insideOperations = false;
        var count = 0;
        using var document = ScimJsonInput.Read(utf8, maximumJsonDepth, Observe);

        return ParseElement(document.RootElement, resource, profile, maximumOperations, limits, agreedElements);

        void Observe(
            in Utf8JsonReader reader
        )
        {
            if (reader.CurrentDepth == 1)
            {
                insideOperations = expectsArray && reader.TokenType == JsonTokenType.StartArray;

                // WHY: GetString only decodes the current token; running it on the defensive copy of the in
                // parameter leaves the parser's reader untouched and happens only for top-level member names.
                // ReSharper disable once PossiblyImpureMethodCallOnReadonlyVariable
                expectsArray = reader.TokenType == JsonTokenType.PropertyName
                    && string.Equals(
                        reader.GetString(),
                        ScimMessageMembers.Operations,
                        StringComparison.OrdinalIgnoreCase);
            }
            else if (insideOperations
                && reader.CurrentDepth == 2
                && reader.TokenType is not (JsonTokenType.EndArray or JsonTokenType.EndObject))
            {
                if (++count > maximumOperations)
                {
                    throw CountLimit();
                }
            }
        }
    }

    /// <summary>Resolves all operations before returning them to the atomic write service.</summary>
    /// <param name="body">A JSON object from the bounded input reader.</param>
    /// <param name="resource">The resource type selected by routing.</param>
    /// <param name="profile">The trusted connection's compatibility policy.</param>
    /// <param name="maximumOperations">Maximum operations per request, including repeated operations.</param>
    /// <param name="limits">Filter language limits for each full path.</param>
    public static ImmutableArray<ScimPatchOperation> ParseElement(
        JsonElement body,
        ScimResourceTypeDefinition resource,
        ScimCompatibilityProfile profile = ScimCompatibilityProfile.Default,
        int maximumOperations = DefaultMaximumOperations,
        ScimFilterLimits? limits = null
    ) => ParseElement(body, resource, profile, maximumOperations, limits, false);

    private static ImmutableArray<ScimPatchOperation> ParseElement(
        JsonElement body,
        ScimResourceTypeDefinition resource,
        ScimCompatibilityProfile profile,
        int maximumOperations,
        ScimFilterLimits? limits,
        bool agreedElements
    )
    {
        ArgumentNullException.ThrowIfNull(resource);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumOperations);
        if (!Enum.IsDefined(profile))
        {
            throw new ArgumentOutOfRangeException(nameof(profile));
        }

        limits ??= new ScimFilterLimits();
        var envelope = Properties(body);
        var schemas = envelope.GetValueOrDefault(ScimAttributeNames.Schemas);
        if (!HasPatchSchema(schemas))
        {
            throw Syntax();
        }

        var operations = envelope.GetValueOrDefault(ScimMessageMembers.Operations);
        if (operations.ValueKind != JsonValueKind.Array
            || operations.GetArrayLength() == 0)
        {
            throw Syntax();
        }

        if (operations.GetArrayLength() > maximumOperations)
        {
            throw CountLimit();
        }

        var result = ImmutableArray.CreateBuilder<ScimPatchOperation>(operations.GetArrayLength());
        foreach (var operation in operations.EnumerateArray())
        {
            result.Add(ReadOperation(operation, resource, profile, limits, agreedElements));
        }

        return result.MoveToImmutable();
    }

    private static bool HasPatchSchema(
        JsonElement schemas
    )
    {
        if (schemas.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        var found = false;
        HashSet<string>? additional = null;
        foreach (var value in schemas.EnumerateArray())
        {
            if (value.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            if (ScimUrnEquivalence.AreEquivalent(value.GetString(), ScimMessageUris.PatchOp))
            {
                if (found)
                {
                    return false;
                }

                found = true;
                continue;
            }

            var uri = value.GetRequiredString();
            if (!ScimReferenceUri.IsAbsoluteUri(uri))
            {
                return false;
            }

            additional ??= new HashSet<string>(StringComparer.Ordinal);
            if (!additional.Add(uri))
            {
                return false;
            }
        }

        return found;
    }

    private static ScimPatchOperation ReadOperation(
        JsonElement operation,
        ScimResourceTypeDefinition resource,
        ScimCompatibilityProfile profile,
        ScimFilterLimits limits,
        bool agreedElements
    )
    {
        var action = ReadFields(operation, out var path, out var value);

        // WHY: RFC 7643 section 2.5 treats a null value as unassigned, so a remove with a null path has an
        // unspecified path, which RFC 7644 section 3.5.2.2 answers with noTarget.
        // https://www.rfc-editor.org/rfc/rfc7643#section-2.5
        // https://www.rfc-editor.org/rfc/rfc7644#section-3.5.2.2
        if (path.ValueKind == JsonValueKind.Undefined
            || (path.ValueKind == JsonValueKind.Null && action == ScimPatchAction.Remove))
        {
            if (action == ScimPatchAction.Remove)
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.BadRequest,
                    ScimErrorKeywords.NoTarget,
                    "A remove operation requires a path.");
            }

            var assignments = ObjectAssignments(value, resource, profile, limits);
            if (assignments.IsEmpty
                && action == ScimPatchAction.Replace)
            {
                throw InvalidValue();
            }

            return new ScimPatchOperation(action, assignments, limits);
        }

        if (path.ValueKind != JsonValueKind.String)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.BadRequest,
                ScimErrorKeywords.InvalidPath,
                "A PATCH path must be a string.");
        }

        var text = path.GetRequiredString();
        var target = ScimPatchPathResolver.Resolve(
            profile == ScimCompatibilityProfile.Entra
                ? ScimEntraManagerForm.Qualify(text, resource)
                : text,
            resource,
            limits,
            true);

        var agreed = agreedElements
            && Properties(operation)
                .GetValueOrDefault(AgreedElementMember)
                .ValueKind
            == JsonValueKind.True;

        if (action == ScimPatchAction.Remove)
        {
            // WHY: RFC 7644 section 3.5.2.2 removes every value of a multi-valued attribute when no filter is given,
            // and RFC 6902 section 4 requires members an operation does not define, such as a value of remove, to be
            // ignored. Only the Entra profile reads the value as the members to remove, as Entra ID sends it.
            // https://www.rfc-editor.org/rfc/rfc7644#section-3.5.2.2
            // https://www.rfc-editor.org/rfc/rfc6902#section-4
            if (value.ValueKind != JsonValueKind.Undefined
                && profile == ScimCompatibilityProfile.Entra
                && IsWhole(target, ScimIdentitySchemas.Group, ScimAttributeNames.Members))
            {
                return new ScimPatchOperation(
                    ScimPatchAction.RemoveMembersById,
                    [new ScimPatchAssignment(target, default)],
                    limits,
                    MemberIds(value));
            }

            return new ScimPatchOperation(
                action,
                [new ScimPatchAssignment(target, default)],
                limits,
                agreedElement: agreed);
        }

        return new ScimPatchOperation(
            action,
            [new ScimPatchAssignment(target, Normalize(target, value, profile))],
            limits,
            agreedElement: agreed);
    }

    private static ScimPatchAction ReadFields(
        JsonElement operation,
        out JsonElement path,
        out JsonElement value
    )
    {
        if (TryReadFields(operation, out var fields, out var repeated))
        {
            path = fields.Path;
            value = fields.Value;

            return fields.Action;
        }

        throw repeated
            ? ScimJsonInput.Duplicate()
            : Syntax();
    }

    /// <summary>Reads the action, path and value of one operation without judging the path or the value.</summary>
    /// <param name="operation">The operation object.</param>
    /// <param name="fields">The fields; a missing path or value is undefined.</param>
    /// <param name="repeated">Whether the operation names one member twice.</param>
    /// <returns>False when the operation is no object, names a member twice or has no known action.</returns>
    internal static bool TryReadFields(
        JsonElement operation,
        out (ScimPatchAction Action, JsonElement Path, JsonElement Value) fields,
        out bool repeated
    )
    {
        fields = default;
        if (!TryProperties(operation, null, out var members, out repeated)
            || !members.TryGetValue(ScimMessageMembers.Op, out var op)
            || op.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        ScimPatchAction? action = op.GetString() switch
        {
            { } token when Matches(token, ScimPatchOperations.Add) => ScimPatchAction.Add,
            { } token when Matches(token, ScimPatchOperations.Replace) => ScimPatchAction.Replace,
            { } token when Matches(token, ScimPatchOperations.Remove) => ScimPatchAction.Remove,
            _ => null,
        };

        if (action is not { } known)
        {
            return false;
        }

        fields = (known, members.GetValueOrDefault(ScimMessageMembers.Path),
            members.GetValueOrDefault(ScimMessageMembers.Value));

        return true;
    }

    private static ScimProtocolException InvalidValue() => new(
        ScimHttpStatusCodes.BadRequest,
        ScimErrorKeywords.InvalidValue,
        "The operation contains an invalid or ambiguous assignment.");

    internal static ScimProtocolException CountLimit() => new(
        ScimHttpStatusCodes.BadRequest,
        null,
        "The PATCH operation count exceeds the configured limit.");

    private static ScimProtocolException Syntax() => new(
        ScimHttpStatusCodes.BadRequest,
        ScimErrorKeywords.InvalidSyntax,
        "The PATCH document has invalid operation syntax.");
}
