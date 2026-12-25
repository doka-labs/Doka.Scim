namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimStore<TContext>
{
    private sealed partial class UpdateRun
    {
        /// <summary>
        ///     Runs the checks that precede the password policy and returns the submitted credentials with the fields
        ///     the resource gets; returns nothing when the caller already applied the same write.
        /// </summary>
        public async Task<PendingPassword?> ReadPasswordAsync(
            CancellationToken cancellationToken
        )
        {
            if (await LoadAsync(cancellationToken)
                .ConfigureAwait(false) is not null)
            {
                return null;
            }

            await LoadProtectedAsync(cancellationToken)
                .ConfigureAwait(false);

            await ApplyInputAsync(cancellationToken)
                .ConfigureAwait(false);

            // WHY: A host generator assigns its values once, inside the transaction that stores them, so this pass
            // validates server values only when no generator could still supply them.
            if (_store._attributeGenerators.Length == 0)
            {
                ScimResourceInputValidator.ValidateServerValues(
                    _type,
                    _fields,
                    new ProtectedPaths(
                        _scope,
                        _type,
                        _current.Snapshot.Resource,
                        _fields,
                        _changes,
                        _storedPrivate,
                        _assigned,
                        _patchResult).Contains,
                    _evaluator);
            }

            await ValidateIdentityRulesAsync(cancellationToken)
                .ConfigureAwait(false);

            return new PendingPassword(_credentials, _fields);
        }
    }

    /// <summary>The submitted credentials of an update and the fields its resource gets.</summary>
    private sealed record PendingPassword(
        ImmutableArray<ScimWriteOnlyInput> Credentials,
        JsonElement Fields
    )
    {
        // WHY: The generated text would name every member, and the credentials hold the submitted password.
        /// <summary>Returns the type name without any value.</summary>
        public override string ToString() => nameof(PendingPassword);
    }
}
