namespace Doka.Scim.Protocol.Provisioning;

/// <summary>Capabilities and public service address bound to an authorized operation.</summary>
[PublicAPI]
public sealed class ScimProvisioningAccess
{
    private bool _channelRejectsUnknownMembers;
    private bool _channelRequiresIfMatch;
    private IScimRepresentationDisclosure? _disclosure;
    private Func<ScimProvisioningAccess, CancellationToken, Task<bool>>? _managerGrantsCurrent;

    /// <summary>Creates a request-specific grant with separate input and output field authorizations.</summary>
    /// <remarks>
    ///     Without <paramref name="searchGrant" />, an authorized search covers the full inventory of the scope's
    ///     tenant and source with the default search options. Supply a grant to restrict the inventory, to change
    ///     the options or to control continuation across policy changes. The host denies search by returning no
    ///     access for <see cref="ScimProvisioningOperation.Search" />.
    /// </remarks>
    public ScimProvisioningAccess(
        ScimProvisioningScope scope,
        Uri serviceBase,
        Func<string, bool> canReadSchema,
        Func<string, string, bool> canReadField,
        Func<string, string, bool> canWriteField,
        ScimSearchGrant? searchGrant = null
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(serviceBase);
        ScimServiceBase.Validate(serviceBase);
        ArgumentNullException.ThrowIfNull(canReadSchema);
        ArgumentNullException.ThrowIfNull(canReadField);
        ArgumentNullException.ThrowIfNull(canWriteField);

        SearchGrant = searchGrant;
        Scope = scope
            .WithServiceBase(serviceBase)
            .WithWritePolicy(canWriteField)
            .WithSchemaReadPolicy(canReadSchema)
            .WithReadPolicy(canReadField);

        ServiceBase = serviceBase;
        CanReadSchema = Scope.CanReadSchema;
        CanReadField = Scope.CanReadField;
        CanWriteField = Scope.CanWriteField;
    }

    /// <summary>
    ///     Authorizes the verified synchronous Bulk transport as a direct delivery channel for this recipient's
    ///     schema-returnable native credentials. Resource, field and independent credential grants remain required.
    /// </summary>
    public bool AllowDirectBulkCredentials { get; init; }

    /// <summary>Explicit field-by-field agreement for private revalidation of individual read responses.</summary>
    public ScimPrivateResponseCache? PrivateResponseCache { get; init; }

    /// <summary>
    /// Requires an If-Match precondition naming at least one entity tag on PUT, PATCH and DELETE of an existing
    /// resource. A missing header or the wildcard <c>If-Match: *</c> alone is answered with HTTP 428.
    /// </summary>
    /// <remarks>A configured channel that requires the precondition requires it whatever the host sets.</remarks>
    public bool RequireIfMatch
    {
        get => field || _channelRequiresIfMatch;
        init;
    }

    /// <summary>Authenticated retry identity supplied by the host for this attempt.</summary>
    public ScimLogicalWriteIdentity? LogicalWrite { get; init; }

    /// <summary>Optional trusted, independently keyed commitment for comparisons involving protected data.</summary>
    /// <remarks>
    ///     Computes a deterministic MAC of the supplied 256-bit transient digest using a dedicated key separate from
    ///     Data Protection. Return at least 32 bytes. Keep old operation keys available for their authorized evidence
    ///     lifetime or advance the authorization revision.
    /// </remarks>
    public Func<ReadOnlyMemory<byte>, ReadOnlyMemory<byte>>? ProtectedWriteCommitment { get; init; }

    /// <summary>Returns 412 even when authenticated evidence proves the same write already committed.</summary>
    public bool StrictWritePreconditions { get; init; }

    /// <summary>
    ///     Resolves a trusted modification time covering all changes to the exact selected representation and
    ///     authorization.
    /// </summary>
    /// <remarks>
    ///     The time decides date preconditions and is sent as <c>Last-Modified</c>. The response to a PUT does not
    ///     carry it, because RFC 9110 section 9.3.4 forbids a validator after a transformed write.
    /// </remarks>
    public Func<ScimResourceSnapshot, string, DateTimeOffset?>? RepresentationLastModified { get; init; }

    /// <summary>
    ///     Allows the host to select a bodyless successful PATCH when the response projection permits it.
    /// </summary>
    public bool PreferNoContentForPatch { get; init; }

    /// <summary>
    ///     Rejects a POST, PUT or PATCH with HTTP 400 and <c>invalidSyntax</c> when it carries a member that no schema
    ///     of the resource type defines and no member agreement maps. By default such members are ignored and logged
    ///     once per client, resource type and name.
    /// </summary>
    /// <remarks>A configured channel that rejects such members rejects them whatever the host sets.</remarks>
    public bool RejectUnknownMembers
    {
        get => field || _channelRejectsUnknownMembers;
        init;
    }

    /// <summary>Gets the authorized provisioning scope.</summary>
    public ScimProvisioningScope Scope { get; private set; }

    /// <summary>
    ///     Gets the search inventory and continuation policy supplied by the host. Null selects the full inventory
    ///     of the scope's tenant and source with the default search options.
    /// </summary>
    public ScimSearchGrant? SearchGrant { get; }

    internal ScimSearchGrant EffectiveSearchGrant => SearchGrant ?? ScimSearchGrant.ImplicitFullInventory;

    /// <summary>Gets the integration profile of the channel the operation runs as; the host cannot choose it.</summary>
    public ScimCompatibilityProfile CompatibilityProfile { get; private set; }

    internal ScimServiceCapabilities? Capabilities { get; private set; }
    internal string? DisclosureRevision { get; private set; }

    internal Uri ServiceBase { get; }
    internal Func<string, bool> CanReadSchema { get; private set; }
    internal Func<string, string, bool> CanReadField { get; private set; }
    internal Func<string, string, bool> CanWriteField { get; private set; }

    /// <summary>Gets the member agreement whose members this caller's responses show, or null.</summary>
    internal ScimMemberAgreement? MemberMirror { get; private set; }

    /// <summary>
    ///     Narrows the host's access to the field table and options of the configured channel the operation runs
    ///     as. The host can only narrow the channel: every field delegate requires both grants.
    /// </summary>
    internal ScimProvisioningAccess ForChannel(
        ScimChannel channel,
        ScimChannelResourcePolicy fields,
        IScimChannelFields tenant
    )
    {
        var copy = (ScimProvisioningAccess)MemberwiseClone();
        var scope = Scope
            .WithSchemaReadPolicy(fields.CanReadSchema)
            .WithReadPolicy(fields.CanReadField)
            .WithWritePolicy(fields.CanWriteValue)
            .WithChannel(channel.Id, tenant);

        // WHY: The channel configuration alone selects the client profile; a host resolver only narrows access.
        copy.CompatibilityProfile = channel.CompatibilityProfile;

        if (copy.CompatibilityProfile == ScimCompatibilityProfile.Entra
            && scope.EntraConnectionId is null)
        {
            scope = scope.WithEntraConnection(scope.ActorId);
        }

        copy.Scope = scope;
        copy.CanReadSchema = scope.CanReadSchema;
        copy.CanReadField = scope.CanReadField;
        copy.CanWriteField = scope.CanWriteField;
        copy._channelRequiresIfMatch = channel.RequireIfMatch;
        copy._channelRejectsUnknownMembers = channel.RejectUnknownMembers;

        return copy;
    }

    internal ScimProvisioningAccess ObserveWriteFields(
        HashSet<(string Schema, string Path)> fields
    )
    {
        var copy = (ScimProvisioningAccess)MemberwiseClone();
        copy.Scope = Scope.WithWritePolicy((schema, path) =>
        {
            fields.Add((schema, path));

            return true;
        });

        return copy;
    }

    internal Task<bool> ManagerGrantsCurrentAsync(
        ScimProvisioningAccess current,
        CancellationToken cancellationToken
    ) => _managerGrantsCurrent?.Invoke(current, cancellationToken) ?? Task.FromResult(true);

    internal async Task VerifyManagerGrantsAsync(
        ScimProvisioningAccess current,
        CancellationToken cancellationToken
    )
    {
        if (!await ManagerGrantsCurrentAsync(current, cancellationToken)
            .ConfigureAwait(false))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The authorization changed before release.");
        }
    }

    internal ScimProvisioningAccess WithManagerDisplayAccess(
        ScimResourceTypeDefinition resourceType,
        IServiceProvider services,
        ClaimsPrincipal caller,
        IScimProvisioningAccessResolver resolver
    )
    {
        if (resourceType.BaseSchema.Id != ScimIdentitySchemas.User.Id
            || resourceType.Extensions.All(extension => extension.Schema.Id != ScimIdentitySchemas.EnterpriseUser.Id))
        {
            return this;
        }

        var copy = (ScimProvisioningAccess)MemberwiseClone();
        HashSet<(ScimResourceTypeDefinition Type, string Id)>? granted = null;

        async Task<bool> CanReadAsync(
            ScimResourceTypeDefinition type,
            string managerId,
            CancellationToken cancellationToken
        )
        {
            var manager = await resolver
                .ResolveAsync(caller, type, ScimProvisioningOperation.Read, managerId, cancellationToken)
                .ConfigureAwait(false);

            if (manager is null
                || !HasSameReadContext(manager))
            {
                return false;
            }

            var schema = type.BaseSchema.Id;
            if (!manager.CanReadSchema(schema)
                || !manager.CanReadField(schema, ScimAttributeNames.Id)
                || !manager.CanReadField(schema, ScimAttributeNames.Schemas)
                || !manager.CanReadField(schema, ScimAttributeNames.DisplayName))
            {
                return false;
            }

            await manager
                .EnsureProfileAsync(services, cancellationToken)
                .ConfigureAwait(false);

            return true;
        }

        copy.Scope = Scope.WithManagerDisplayAccess(async (type, id, cancellationToken) =>
        {
            if (!await CanReadAsync(type, id, cancellationToken)
                .ConfigureAwait(false))
            {
                return false;
            }

            (granted ??= []).Add((type, id));

            return true;
        });

        copy._managerGrantsCurrent = async (released, cancellationToken) =>
        {
            if (granted is null)
            {
                return true;
            }

            foreach (var target in granted)
            {
                if (released.Scope.ManagerDisplayAccess is not { } allowed
                    || !await allowed(target.Type, target.Id, cancellationToken)
                        .ConfigureAwait(false))
                {
                    return false;
                }
            }

            return true;
        };

        return copy;
    }

    /// <summary>Binds the mirroring member agreement of the caller for the resource type, if it has one.</summary>
    internal ScimProvisioningAccess WithMemberMirror(
        ScimResourceTypeDefinition type,
        IServiceProvider services,
        ClaimsPrincipal caller
    )
    {
        if (ScimMemberAgreement.Mirroring(services, caller, Scope.TenantId, Scope.SourceId, type) is not { } agreement)
        {
            return this;
        }

        var copy = (ScimProvisioningAccess)MemberwiseClone();
        copy.MemberMirror = agreement;

        return copy;
    }

    internal ScimProvisioningAccess WithReferenceCatalog(
        ScimResourceCatalog? catalog
    )
    {
        if (catalog is null
            || !Scope.ReferenceTypes.IsEmpty)
        {
            return this;
        }

        var copy = (ScimProvisioningAccess)MemberwiseClone();
        copy.Scope = Scope.WithReferenceCatalog(catalog);

        return copy;
    }

    internal ScimProvisioningAccess WithCompletionChannels(
        ScimProvisioningScope operation,
        ScimProvisioningScope? feed,
        Func<string, string, bool>? credential = null,
        Func<ScimResourceSnapshot, CancellationToken, Task>? revalidate = null
    )
    {
        var copy = (ScimProvisioningAccess)MemberwiseClone();
        copy.Scope = Scope.WithCompletionReadScope(operation, feed, credential, revalidate);

        return copy;
    }

    /// <summary>Returns a copy that may also read the key attribute a channel search resolves.</summary>
    /// <remarks>
    ///     WHY: The key attribute of a file channel is configuration, not data the channel reads. Only its key
    ///     searches widen the access, and they return no more than the resource ids.
    /// </remarks>
    internal ScimProvisioningAccess WithResolvableKey(
        Func<string, string?, bool> key
    )
    {
        var copy = (ScimProvisioningAccess)MemberwiseClone();
        copy.Scope = Scope.WithKeyRead(key);
        copy.CanReadSchema = copy.Scope.CanReadSchema;
        copy.CanReadField = copy.Scope.CanReadField;

        return copy;
    }

    internal ScimProvisioningAccess ForCompletionResponse()
    {
        var copy = (ScimProvisioningAccess)MemberwiseClone();
        copy.Scope = Scope.CreateCompletionReadScope();
        copy.CanReadSchema = copy.Scope.CanReadSchema;
        copy.CanReadField = copy.Scope.CanReadField;

        return copy;
    }

    internal ScimProvisioningAccess WithCapabilities(
        ScimServiceCapabilities? capabilities
    )
    {
        if (capabilities is null)
        {
            return this;
        }

        var copy = (ScimProvisioningAccess)MemberwiseClone();
        copy.Capabilities = capabilities;

        return copy;
    }

    internal async Task EnsureProfileAsync(
        IServiceProvider services,
        CancellationToken cancellationToken
    )
    {
        if (Scope.EntraConnectionId is not { } binding)
        {
            return;
        }

        var verifier = services.GetService<IScimEntraProfileVerifier>()
            ?? throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The configured SCIM compatibility verifier is unavailable.");

        await verifier
            .EnsureActiveAsync(Scope, binding, cancellationToken)
            .ConfigureAwait(false);
    }

    internal ScimProvisioningAccess BindDisclosure(
        IServiceProvider services,
        ScimResourceTypeDefinition type
    )
    {
        if (services.GetService<IScimRepresentationDisclosure>() is not { } disclosure)
        {
            return this;
        }

        var copy = (ScimProvisioningAccess)MemberwiseClone();
        copy._disclosure = disclosure;
        copy.DisclosureRevision = disclosure.GetRevision(Scope, type);

        return copy;
    }

    internal void VerifyDisclosure(
        ScimResourceTypeDefinition type
    )
    {
        if (_disclosure?.GetRevision(Scope, type) != DisclosureRevision)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "The disclosure policy changed during the operation.");
        }
    }

    internal bool HasSameReadContext(
        ScimProvisioningAccess other
    ) => Scope.TenantId == other.Scope.TenantId
        && Scope.SourceId == other.Scope.SourceId
        && Scope.ActorId == other.Scope.ActorId
        && Scope.EntraConnectionId == other.Scope.EntraConnectionId
        && Scope.ChannelId == other.Scope.ChannelId
        && ServiceBase.AbsoluteUri == other.ServiceBase.AbsoluteUri;
}
