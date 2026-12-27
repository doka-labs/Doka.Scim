namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Trusted host attribution for a single provisioning operation.</summary>
[PublicAPI]
public sealed partial class ScimProvisioningScope
{
    private Func<string, string, bool> _canRead;
    private Func<string, string, bool> _canWrite;
    private Func<string, bool>? _schemaRead;

    /// <summary>Binds stable tenant, source and actor identifiers authorized by the host.</summary>
    public ScimProvisioningScope(
        string tenantId,
        string sourceId,
        string actorId,
        Func<string, string, bool>? canWrite = null,
        Uri? serviceBase = null,
        ScimPutPolicy? putPolicy = null,
        IEnumerable<ScimResourceTypeDefinition>? referenceTypes = null,
        IEnumerable<string>? relatedIds = null,
        bool discloseObjectDenial = false,
        Func<string, string, bool>? canRead = null
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(actorId);
        ServiceBase = serviceBase is null
            ? null
            : Normalize(serviceBase);

        _canRead = canRead ?? ((_, _) => true);
        _canWrite = canWrite ?? ((_, _) => true);
        PutPolicy = putPolicy;
        DiscloseObjectDenial = discloseObjectDenial;
        RelatedIds = relatedIds?.ToImmutableHashSet(StringComparer.Ordinal);
        ReferenceTypes = referenceTypes is null
            ? []
            : [.. referenceTypes];

        if (RelatedIds?.Any(string.IsNullOrEmpty) == true)
        {
            throw new ArgumentException(
                "Expected a nonempty identifier for each authorized relationship target.",
                nameof(relatedIds));
        }

        // WHY: Hosts compiled without nullable analysis can pass null entries; the guard rejects them here.
        // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
        if (ReferenceTypes.Any(type => type is null)
            || ReferenceTypes
                .Select(type => type.Name)
                .Distinct(StringComparer.Ordinal)
                .Count()
            != ReferenceTypes.Length
            || ReferenceTypes
                .Select(ScimReferenceComparison.CollectionPrefix)
                .Distinct(StringComparer.Ordinal)
                .Count()
            != ReferenceTypes.Length)
        {
            throw new ArgumentException(
                "Source reference type names and endpoints must be unique.",
                nameof(referenceTypes));
        }

        TenantId = tenantId;
        SourceId = sourceId;
        ActorId = actorId;
    }

    /// <summary>
    ///     IDs visible as membership targets within this inventory. Null grants all relationships; empty grants none.
    /// </summary>
    public ImmutableHashSet<string>? RelatedIds { get; private set; }

    /// <summary>Resource endpoint declarations available to this source for typed reference comparisons.</summary>
    public ImmutableArray<ScimResourceTypeDefinition> ReferenceTypes { get; }

    private ScimResourceCatalog? MembershipCatalog { get; set; }

    /// <summary>
    ///     Gets the authorized membership target endpoints, falling back to the mounted catalog and then standard
    ///     endpoints.
    /// </summary>
    public ImmutableArray<ScimResourceTypeDefinition> MembershipTypes => EffectiveReferenceTypes.IsEmpty
        ? ScimResourceCatalog.Standard.ResourceTypes
        : EffectiveReferenceTypes;

    internal ImmutableArray<ScimResourceTypeDefinition> EffectiveReferenceTypes => !ReferenceTypes.IsEmpty
        ? ReferenceTypes
        : MembershipCatalog?.ResourceTypes ?? [];

    internal Func<ScimResourceTypeDefinition, string, CancellationToken, Task<bool>>? ManagerDisplayAccess
    {
        get;
        private set;
    }

    /// <summary>Gets the compiled omission policy for this authorized write.</summary>
    public ScimPutPolicy? PutPolicy { get; }

    /// <summary>Allows a 403 for a known object in this inventory when its specific access grant is denied.</summary>
    public bool DiscloseObjectDenial { get; }

    /// <summary>Gets the optional transaction observation bound to this individual operation.</summary>
    public ScimTransactionEvidence? TransactionEvidence { get; private set; }

    /// <summary>Gets the absolute SCIM service base supplied by the host for reference resolution.</summary>
    public Uri? ServiceBase { get; private set; }

    /// <summary>Checks whether the actual enrollment response can carry one canonical EndpointApp field.</summary>
    public Func<string, bool>? EnrollmentFieldVisible { get; private set; }

    /// <summary>
    ///     Gets the trusted connection requiring an activated Entra inventory before this operation can proceed.
    /// </summary>
    public string? EntraConnectionId { get; private set; }

    internal Func<CancellationToken, Task>? SubjectCommitCheck { get; private set; }

    /// <summary>
    ///     Gets the record key a creation claims in the store, so that a concurrent creation of the same key fails
    ///     with a uniqueness conflict; null when the creation claims no key.
    /// </summary>
    internal string? CreationClaim { get; private set; }

    /// <summary>Gets the customer keys the write was resolved by, or null.</summary>
    internal ScimKeyBinding? KeyBinding { get; private set; }

    /// <summary>Gets the file record the write belongs to, or null.</summary>
    internal ScimFileWrite? FileWrite { get; private set; }

    /// <summary>Gets the stored values the write leaves alone although its body lacks them, or null.</summary>
    internal ScimKeptValues? KeptValues { get; private set; }

    /// <summary>Gets the fields of its channel the write states completely, or null.</summary>
    internal ScimOwnFields? OwnFields { get; private set; }

    /// <summary>Optional authenticated evidence for the current logical conditional write.</summary>
    public IScimWriteConfirmation? WriteConfirmation { get; private set; }

    /// <summary>
    ///     Gets what the write asks the store to record for a client whose member agreement mirrors responses, or
    ///     null. See <see cref="IScimMemberCarrierStore" />.
    /// </summary>
    public ScimMemberCarrierWrite? MemberCarriers { get; private set; }

    /// <summary>Gets the authorized tenant.</summary>
    public string TenantId { get; }

    /// <summary>Gets the source inventory within the tenant.</summary>
    public string SourceId { get; }

    /// <summary>Gets the identity to attribute to the journal entry.</summary>
    public string ActorId { get; }

    internal ScimResourceTypeDefinition ResolveCompactType(
        ScimResourceTypeDefinition standard
    )
    {
        var standardEndpointOccupied = false;
        foreach (var type in EffectiveReferenceTypes)
        {
            if (type.Name == standard.Name)
            {
                if (type.BaseSchema.Id != standard.BaseSchema.Id)
                {
                    throw new ScimProtocolException(
                        ScimHttpStatusCodes.ServiceUnavailable,
                        null,
                        "The registered identity type has an incompatible base schema.");
                }

                return type;
            }

            standardEndpointOccupied |= string.Equals(
                type.EndpointComparisonPath,
                standard.EndpointComparisonPath,
                StringComparison.OrdinalIgnoreCase);
        }

        if (standardEndpointOccupied)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "Another resource type owns the standard identity endpoint.");
        }

        return standard;
    }

    internal bool AllowsEnrollmentField(
        string schema,
        string path
    )
    {
        if (schema != ScimDeviceSchemas.EndpointApp.Id
            || EnrollmentFieldVisible is not { } visible)
        {
            return true;
        }

        return (path is not (ScimAttributeNames.ClientToken or ScimAttributeNames.CertificateInfo)
                && !path.StartsWith(ScimAttributeNames.CertificateInfo + ".", StringComparison.Ordinal))
            || visible(path);
    }

    /// <summary>Checks whether the source grant permits disclosure of a schema.</summary>
    public bool CanReadSchema(
        string schema
    )
    {
        ArgumentNullException.ThrowIfNull(schema);

        return _schemaRead?.Invoke(schema) ?? true;
    }

    /// <summary>Checks the effective schema and field grant for this source.</summary>
    public bool CanReadField(
        string schema,
        string path
    )
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(path);

        return CanReadSchema(schema) && _canRead(schema, path);
    }

    /// <summary>Checks write access to one canonical field path.</summary>
    public bool CanWriteField(
        string schema,
        string path
    )
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(path);

        return _canWrite(schema, path);
    }

    private static Uri Normalize(
        Uri serviceBase
    )
    {
        ScimServiceBase.Validate(serviceBase);

        return serviceBase.AbsolutePath.EndsWith('/')
            ? serviceBase
            : new Uri(serviceBase.AbsoluteUri + "/");
    }
}
