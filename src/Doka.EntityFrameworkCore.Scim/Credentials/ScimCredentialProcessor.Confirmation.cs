namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class ScimCredentialProcessor
{
    /// <summary>
    ///     Accepts inside the write transaction the change that was prepared before it, without another derivation.
    ///     The write grant is checked again, and the policy runs again when the context values changed since then.
    /// </summary>
    internal async Task<ScimPreparedCredentialChange?> ConfirmAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ImmutableArray<ScimWriteOnlyInput> inputs,
        JsonElement effectiveResource,
        ScimPreparedCredentialChange? prepared,
        CancellationToken cancellationToken
    )
    {
        if (inputs.IsDefaultOrEmpty)
        {
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();
        RequireSupportedInputs(scope, type, inputs);
        if (inputs.All(item => item.GetValue()
                .ValueKind
            == JsonValueKind.Null))
        {
            return new ScimPreparedCredentialChange(null, inputs, []);
        }

        if (prepared is null
            || !SameInputs(prepared.Inputs, inputs))
        {
            // WHY: Deriving here would hold the row locks of the write for the whole derivation. The submitted values
            // differ from the prepared ones only when a concurrent writer changed the resource in between, so the
            // caller gets the retryable answer of a lost race.
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The resource changed while its password was processed.");
        }

        var policy = _policy ?? throw Unavailable();
        var context = await ReadyContextAsync(scope, effectiveResource, policy, cancellationToken)
            .ConfigureAwait(false);

        if (!context.SequenceEqual(prepared.Context, StringComparer.Ordinal))
        {
            var (password, _) = await AdmitFinalPasswordAsync(scope, type, inputs, effectiveResource, cancellationToken)
                .ConfigureAwait(false);

            password?.Dispose();
        }

        return prepared;
    }

    private static bool SameInputs(
        ImmutableArray<ScimWriteOnlyInput> prepared,
        ImmutableArray<ScimWriteOnlyInput> current
    ) => prepared.Length == current.Length
        && prepared
            .Zip(current)
            .All(pair => pair.First.Path == pair.Second.Path
                && JsonElement.DeepEquals(pair.First.GetValue(), pair.Second.GetValue()));
}
