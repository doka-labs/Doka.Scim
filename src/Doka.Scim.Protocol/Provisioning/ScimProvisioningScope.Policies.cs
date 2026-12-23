namespace Doka.Scim.Protocol.Provisioning;

public sealed partial class ScimProvisioningScope
{
    /// <summary>Authorizes deriving a manager display name from a referenced User in this tenant and source.</summary>
    /// <remarks>The callback must verify current access to the target resource and its id, schemas and displayName
    /// fields.
    /// Additional callbacks restrict the existing grant. Without a grant the local EF store omits the derived
    /// name.</remarks>
    public ScimProvisioningScope WithManagerDisplayAccess(
        Func<ScimResourceTypeDefinition, string, CancellationToken, Task<bool>> authorize
    )
    {
        ArgumentNullException.ThrowIfNull(authorize);
        var copy = (ScimProvisioningScope)MemberwiseClone();
        copy.ManagerDisplayAccess = ManagerDisplayAccess is { } existing
            ? async (type, id, cancellationToken) => await existing(type, id, cancellationToken)
                    .ConfigureAwait(false)
                && await authorize(type, id, cancellationToken)
                    .ConfigureAwait(false)
            : authorize;

        return copy;
    }

    /// <summary>
    ///     Uses the trusted mounted resource catalog when the host did not already bind source-specific reference
    ///     types.
    /// </summary>
    public ScimProvisioningScope WithReferenceCatalog(
        ScimResourceCatalog catalog
    )
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (!ReferenceTypes.IsEmpty
            || catalog.ResourceTypes.IsEmpty)
        {
            return this;
        }

        var copy = (ScimProvisioningScope)MemberwiseClone();
        copy.MembershipCatalog = catalog;

        return copy;
    }

    /// <summary>Returns a copy carrying commit or rollback evidence for this attempt.</summary>
    public ScimProvisioningScope WithTransactionEvidence(
        ScimTransactionEvidence evidence
    )
    {
        ArgumentNullException.ThrowIfNull(evidence);

        return new ScimProvisioningScope(
            TenantId,
            SourceId,
            ActorId,
            _canWrite,
            ServiceBase,
            PutPolicy,
            ReferenceTypes,
            RelatedIds,
            DiscloseObjectDenial,
            _canRead)
        {
            SubjectCommitCheck = SubjectCommitCheck,
            CreationClaim = CreationClaim,
            KeptValues = KeptValues,
            _completion = _completion,
            _channel = _channel,
            _schemaRead = _schemaRead,
            MembershipCatalog = MembershipCatalog,
            ManagerDisplayAccess = ManagerDisplayAccess,
            WriteConfirmation = WriteConfirmation,
            MemberCarriers = MemberCarriers,
            TransactionEvidence = evidence,
            EntraConnectionId = EntraConnectionId,
            EnrollmentFieldVisible = EnrollmentFieldVisible,
        };
    }

    /// <summary>Returns a copy bound to the trusted externally visible service address.</summary>
    public ScimProvisioningScope WithServiceBase(
        Uri serviceBase
    )
    {
        ArgumentNullException.ThrowIfNull(serviceBase);

        return new ScimProvisioningScope(
            TenantId,
            SourceId,
            ActorId,
            _canWrite,
            serviceBase,
            PutPolicy,
            ReferenceTypes,
            RelatedIds,
            DiscloseObjectDenial,
            _canRead)
        {
            SubjectCommitCheck = SubjectCommitCheck,
            CreationClaim = CreationClaim,
            KeptValues = KeptValues,
            _completion = _completion,
            _channel = _channel,
            _schemaRead = _schemaRead,
            MembershipCatalog = MembershipCatalog,
            ManagerDisplayAccess = ManagerDisplayAccess,
            WriteConfirmation = WriteConfirmation,
            MemberCarriers = MemberCarriers,
            TransactionEvidence = TransactionEvidence,
            EntraConnectionId = EntraConnectionId,
            EnrollmentFieldVisible = EnrollmentFieldVisible,
        };
    }

    /// <summary>Returns a copy restricted by both the original grant and this additional policy.</summary>
    public ScimProvisioningScope WithWritePolicy(
        Func<string, string, bool> canWrite
    )
    {
        ArgumentNullException.ThrowIfNull(canWrite);

        return new ScimProvisioningScope(
            TenantId,
            SourceId,
            ActorId,
            (schema, path) => _canWrite(schema, path) && canWrite(schema, path),
            ServiceBase,
            PutPolicy,
            ReferenceTypes,
            RelatedIds,
            DiscloseObjectDenial,
            _canRead)
        {
            SubjectCommitCheck = SubjectCommitCheck,
            CreationClaim = CreationClaim,
            KeptValues = KeptValues,
            _completion = _completion,
            _channel = _channel,
            _schemaRead = _schemaRead,
            MembershipCatalog = MembershipCatalog,
            ManagerDisplayAccess = ManagerDisplayAccess,
            WriteConfirmation = WriteConfirmation,
            MemberCarriers = MemberCarriers,
            TransactionEvidence = TransactionEvidence,
            EntraConnectionId = EntraConnectionId,
            EnrollmentFieldVisible = EnrollmentFieldVisible,
        };
    }

    /// <summary>Returns a copy restricted by the original and additional read grants.</summary>
    public ScimProvisioningScope WithReadPolicy(
        Func<string, string, bool> canRead
    )
    {
        ArgumentNullException.ThrowIfNull(canRead);

        return new ScimProvisioningScope(
            TenantId,
            SourceId,
            ActorId,
            _canWrite,
            ServiceBase,
            PutPolicy,
            ReferenceTypes,
            RelatedIds,
            DiscloseObjectDenial,
            (schema, path) => _canRead(schema, path) && canRead(schema, path))
        {
            SubjectCommitCheck = SubjectCommitCheck,
            CreationClaim = CreationClaim,
            KeptValues = KeptValues,
            _completion = _completion,
            _channel = _channel,
            _schemaRead = _schemaRead,
            MembershipCatalog = MembershipCatalog,
            ManagerDisplayAccess = ManagerDisplayAccess,
            WriteConfirmation = WriteConfirmation,
            MemberCarriers = MemberCarriers,
            TransactionEvidence = TransactionEvidence,
            EntraConnectionId = EntraConnectionId,
            EnrollmentFieldVisible = EnrollmentFieldVisible,
        };
    }

    /// <summary>Restricts enrollment output to the fields carried by the current response channel.</summary>
    public ScimProvisioningScope WithEnrollmentResponse(
        Func<string, bool> visible
    )
    {
        ArgumentNullException.ThrowIfNull(visible);

        return new ScimProvisioningScope(
            TenantId,
            SourceId,
            ActorId,
            _canWrite,
            ServiceBase,
            PutPolicy,
            ReferenceTypes,
            RelatedIds,
            DiscloseObjectDenial,
            _canRead)
        {
            SubjectCommitCheck = SubjectCommitCheck,
            CreationClaim = CreationClaim,
            KeptValues = KeptValues,
            _completion = _completion,
            _channel = _channel,
            _schemaRead = _schemaRead,
            MembershipCatalog = MembershipCatalog,
            ManagerDisplayAccess = ManagerDisplayAccess,
            WriteConfirmation = WriteConfirmation,
            MemberCarriers = MemberCarriers,
            TransactionEvidence = TransactionEvidence,
            EntraConnectionId = EntraConnectionId,
            EnrollmentFieldVisible = path => (EnrollmentFieldVisible?.Invoke(path) ?? true) && visible(path),
        };
    }

    /// <summary>Intersects the existing schema grant with an additional source policy.</summary>
    public ScimProvisioningScope WithSchemaReadPolicy(
        Func<string, bool> canReadSchema
    )
    {
        ArgumentNullException.ThrowIfNull(canReadSchema);
        var copy = (ScimProvisioningScope)MemberwiseClone();
        copy._schemaRead = schema => CanReadSchema(schema) && canReadSchema(schema);

        return copy;
    }

    /// <summary>Returns a copy requiring the specified Entra connection to remain active in the inventory.</summary>
    public ScimProvisioningScope WithEntraConnection(
        string connectionId
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);

        return new ScimProvisioningScope(
            TenantId,
            SourceId,
            ActorId,
            _canWrite,
            ServiceBase,
            PutPolicy,
            ReferenceTypes,
            RelatedIds,
            DiscloseObjectDenial,
            _canRead)
        {
            SubjectCommitCheck = SubjectCommitCheck,
            CreationClaim = CreationClaim,
            KeptValues = KeptValues,
            _completion = _completion,
            _channel = _channel,
            _schemaRead = _schemaRead,
            MembershipCatalog = MembershipCatalog,
            ManagerDisplayAccess = ManagerDisplayAccess,
            WriteConfirmation = WriteConfirmation,
            MemberCarriers = MemberCarriers,
            TransactionEvidence = TransactionEvidence,
            EntraConnectionId = connectionId,
            EnrollmentFieldVisible = EnrollmentFieldVisible,
        };
    }

    /// <summary>Returns a copy that may also read the schema and the fields of a resolvable key attribute.</summary>
    internal ScimProvisioningScope WithKeyRead(
        Func<string, string?, bool> key
    )
    {
        var copy = (ScimProvisioningScope)MemberwiseClone();
        var canRead = _canRead;
        copy._schemaRead = schema => CanReadSchema(schema) || key(schema, null);
        copy._canRead = (schema, path) => canRead(schema, path) || key(schema, path);

        return copy;
    }

    /// <summary>Returns a copy whose creation claims the given record key.</summary>
    internal ScimProvisioningScope WithCreationClaim(
        string claim
    )
    {
        var copy = (ScimProvisioningScope)MemberwiseClone();
        copy.CreationClaim = claim;

        return copy;
    }

    /// <summary>Returns a copy whose write keeps the given stored values.</summary>
    internal ScimProvisioningScope WithKeptValues(
        ScimKeptValues kept
    )
    {
        var copy = (ScimProvisioningScope)MemberwiseClone();
        copy.KeptValues = kept;

        return copy;
    }

    internal ScimProvisioningScope WithSubjectCommitCheck(
        Func<CancellationToken, Task> check
    )
    {
        var copy = (ScimProvisioningScope)MemberwiseClone();
        copy.SubjectCommitCheck = check;

        return copy;
    }

    /// <summary>Returns a copy whose write records the carriers of a mirrored member agreement.</summary>
    internal ScimProvisioningScope WithMemberCarriers(
        ScimMemberCarrierWrite? carriers
    )
    {
        var copy = (ScimProvisioningScope)MemberwiseClone();
        copy.MemberCarriers = carriers;

        return copy;
    }

    /// <summary>Binds trusted conditional-write evidence for a single execution or clears a previous binding.</summary>
    public ScimProvisioningScope WithWriteConfirmation(
        IScimWriteConfirmation? confirmation
    )
    {
        if (ReferenceEquals(WriteConfirmation, confirmation))
        {
            return this;
        }

        var copy = (ScimProvisioningScope)MemberwiseClone();
        copy.WriteConfirmation = confirmation;

        return copy;
    }
}
