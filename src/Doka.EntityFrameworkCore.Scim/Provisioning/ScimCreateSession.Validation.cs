namespace Doka.EntityFrameworkCore.Scim;

internal sealed partial class ScimCreateSession
{
    internal static bool IsOwned(
        object entity
    ) => entity is IScimResumeState
        or ScimSubjectBindingRecord
        or ScimIdentityReservation
        or ScimAsyncOperation
        or ScimSetDelivery
        or ScimSetDependency
        or ScimLifecycleReceipt
        or ScimSetDeletion
        or ScimUser
        or ScimGroup
        or ScimResourceRecord
        or ScimJournalEntry
        or ScimJournalInventory
        or ScimEntraBindingState
        or ScimDeviceGrantBasis
        or ScimDeviceCreatorHold
        or ScimDeviceGrant
        or ScimDeviceGrantChange
        or ScimDeviceGrantGeneration
        or ScimUniquePolicy
        or ScimTextOrderRecord
        or ScimAttributeClaim
        or ScimIndexKeyEnvelope
        or ScimReferenceSource
        or ScimFdoTransferRecord
        or ScimDeviceCredentialRecord
        or ScimPrivateAttributeRecord
        or ScimMemberCarrierRecord
        or ScimFieldOriginRecord
        or ScimChannelVersionRecord
        or ScimAttributeRecord
        or ScimGroupMemberRecord
        or ScimGroupAffiliationRecord
        or ScimMembershipGeneration
        or ScimIdempotencyReservation
        or ScimCoordinationLock
        or IScimDeliveryState
        or IScimAccountState;

    internal void Validate(
        DbContext context
    )
    {
        RequireOwner(context);

        if (context.ChangeTracker.AutoDetectChangesEnabled)
        {
            context.ChangeTracker.DetectChanges();
        }

        var updates = context
            .GetService<IUpdateAdapterFactory>()
            .Create();

        var observed = 0;
        foreach (var update in updates.Entries)
        {
            if (Check(update))
            {
                observed++;
            }
        }

        if (observed != _approved.Count)
        {
            throw new InvalidOperationException("The authorized SCIM write set was modified.");
        }
    }

    /// <summary>Checks the entries of one command batch against the approved write set.</summary>
    /// <remarks>
    /// The complete write set was checked before the first batch, so only these entries can have changed.
    /// </remarks>
    internal void ValidateEntries(
        DbContext context,
        IReadOnlyList<IUpdateEntry> entries
    )
    {
        RequireOwner(context);

        foreach (var update in entries)
        {
            // WHY: EF Core fixes the commands of a save before its first batch, so an approved entry that left its
            // state during the save still sends its command.
            if (update.EntityState is EntityState.Unchanged or EntityState.Detached
                && _approved.ContainsKey(
                    update.ToEntityEntry()
                        .Entity))
            {
                throw new InvalidOperationException("The authorized SCIM write set was modified.");
            }

            Check(update);
        }
    }

    private void RequireOwner(
        DbContext context
    )
    {
        ThrowIfQuarantined();
        if (_transactionId.HasValue
            && (!_canSave || context.Database.CurrentTransaction?.TransactionId != _transactionId))
        {
            throw new InvalidOperationException("The SCIM operation exclusively owns the mapped save.");
        }
    }

    /// <summary>
    ///     Rejects a changed or unapproved entry and reports whether it belongs to the approved write set.
    /// </summary>
    private bool Check(
        IUpdateEntry update
    )
    {
        if (update.EntityState is EntityState.Unchanged or EntityState.Detached)
        {
            return false;
        }

        var entry = update.ToEntityEntry();
        switch (entry.Entity)
        {
            case ScimAdmissionState:
                throw new InvalidOperationException("SCIM capacity accounting belongs to the admission coordinator.");
            case ScimSearchRateState:
                throw new InvalidOperationException("SCIM temporal budgets are owned by the search rate coordinator.");
            case ScimCursorReference:
                throw new InvalidOperationException("SCIM cursor references are owned by the continuation store.");
        }

        if (!IsOwned(entry.Entity))
        {
            return false;
        }

        if (!_approved.TryGetValue(entry.Entity, out var expected)
            || expected.State != entry.State)
        {
            throw new InvalidOperationException("The tracked SCIM changes are outside the authorized operation.");
        }

        foreach (var value in expected.Values)
        {
            var property = value.Property;
            if (!SameValue(value.Current, update.GetCurrentValue(property))
                || !SameValue(value.Original, update.GetOriginalValue(property))
                || (value.Modified != update.IsModified(property) && !IsGeneratedPrefixReadback()))
            {
                throw new InvalidOperationException(
                    "A tracked SCIM value changed after validation "
                    + $"({entry.Metadata.ClrType.Name}.{property.Name}).");
            }

            // WHY: EF marks the value modified after reading the generated column back during a multi-batch save.
            bool IsGeneratedPrefixReadback() => !value.Modified
                && entry.Entity is ScimResourceRecord
                && property.Name == ScimIdOrderPrefix.Name
                && update.HasStoreGeneratedValue(property);
        }

        return true;
    }

    private static bool SameValue(
        object? expected,
        object? actual
    ) => expected is byte[] bytes
        ? actual is byte[] current
        && bytes
            .AsSpan()
            .SequenceEqual(current)
        : Equals(expected, actual);

    private sealed record ApprovedEntry(
        EntityState State,
        ExpectedValue[] Values
    );

    private readonly record struct ExpectedValue(
        IProperty Property,
        object? Current,
        object? Original,
        bool Modified
    );
}
