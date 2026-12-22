namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimStore<TContext>
{
    private static void ValidateExternalId(
        string? externalId
    )
    {
        if (externalId is { Length: 0 })
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.BadRequest,
                ScimErrorKeywords.InvalidValue,
                "A supplied external identifier must be nonempty.");
        }
    }

    // WHY: RFC 7643 section 4.2 requires a human-readable name for every group; blank text names nothing.
    // https://www.rfc-editor.org/rfc/rfc7643.html#section-4.2
    private static void ValidateGroupName(
        ScimResourceTypeDefinition type,
        string? displayName
    )
    {
        if (IsGroup(type)
            && string.IsNullOrWhiteSpace(displayName))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.BadRequest,
                ScimErrorKeywords.InvalidValue,
                "A group requires a human-readable display name.");
        }
    }

    private string PrepareName(
        string name
    )
    {
        string nameKey;
        try
        {
            nameKey = _names.GetComparisonKey(name);
        }
        catch (ArgumentException)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.BadRequest,
                ScimErrorKeywords.InvalidValue,
                "The user name fails SCIM preparation.");
        }

        if (string.IsNullOrEmpty(nameKey))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.BadRequest,
                ScimErrorKeywords.InvalidValue,
                "The user name has no valid comparison key.");
        }

        return nameKey;
    }

    private ScimStoredResource NewResource(
        ScimProvisioningScope scope,
        string type,
        string? userName,
        string? externalId,
        string? displayName,
        bool? active,
        string? reservedId
    )
    {
        var now = _clock.GetUtcNow();
        var operation = _context.GetService<ScimCreateSession>()
            .AsyncExecution;

        if (operation is not null
            && (operation.Intent.Method != ScimHttpMethods.Post || operation.Intent.ResourceType != type))
        {
            throw new InvalidOperationException("The asynchronous create target changed.");
        }

        return new ScimStoredResource(
            operation?.Intent.SubjectId ?? reservedId ?? IdAllocator.Allocate(scope.TenantId, scope.SourceId, type),
            type,
            userName,
            externalId,
            displayName,
            active,
            now,
            now,
            1);
    }

    private IQueryable<ScimResourceRecord> Resources(
        ScimProvisioningScope scope,
        string id
    )
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentException.ThrowIfNullOrEmpty(id);
        _context
            .GetService<ScimCreateSession>()
            .ThrowIfQuarantined();

        var key = ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, id);

        return _context
            .Set<ScimResourceRecord>()
            .AsNoTracking()
            .Where(item => item.StorageKey == key
                && item.TenantId == scope.TenantId
                && item.SourceId == scope.SourceId
                && item.Id == id);
    }

    private static bool MatchesIdentity(
        ScimResourceRecord row,
        ScimProvisioningScope scope,
        string id,
        ScimResourceTypeDefinition type
    )
    {
        if (row.TenantId != scope.TenantId
            || row.SourceId != scope.SourceId
            || row.Id != id
            || row.ResourceType != type.Name
            || row.BaseSchemaId != type.BaseSchema.Id)
        {
            return false;
        }

        if (row.ResourceEndpoint != type.Endpoint)
        {
            throw ScimReferenceSource.EndpointMismatch();
        }

        return true;
    }

    private static ScimStoredResource ToResource(
        ScimResourceRecord row,
        string? name,
        bool? active
    ) => new(
        row.Id,
        row.ResourceType,
        name,
        row.ExternalId,
        row.DisplayName,
        active,
        new DateTimeOffset(row.CreatedUtcTicks, TimeSpan.Zero),
        new DateTimeOffset(row.ModifiedUtcTicks, TimeSpan.Zero),
        row.Revision);

    private ScimResourceRecord StageIdentity(
        ScimProvisioningScope scope,
        ScimStoredResource resource,
        string key,
        ScimCreateSession session,
        ScimResourceTypeDefinition type
    )
    {
        if (session.AsyncExecution is null)
        {
            ScimIdentityReservation.Stage(_context, scope.TenantId, scope.SourceId, resource.Id);
        }

        var identity = new ScimResourceRecord
        {
            StorageKey = key,
            TenantId = scope.TenantId,
            SourceId = scope.SourceId,
            Id = resource.Id,
            BaseSchemaId = type.BaseSchema.Id,
            ResourceEndpoint = type.Endpoint,
            ResourceType = resource.ResourceType,
            DisplayName = resource.DisplayName,
            ExternalId = resource.ExternalId,
            CreatedUtcTicks = resource.Created.UtcTicks,
            ModifiedUtcTicks = resource.LastModified.UtcTicks,
            Revision = resource.Revision,
            ChannelBaseRevision = resource.Revision,
            ChannelBaseModifiedUtcTicks = resource.Created.UtcTicks,
        };

        ScimIdentitySearchKeys.Apply(identity, scope, ScimTextOrderOptions.Of(_context));
        var entry = _context.Add(identity);
        ScimIdOrderPrefix.InitializeTrackedValue(entry);
        session.Approve(entry);

        return identity;
    }

    private async Task RunCreateMappingsAsync(
        ScimProvisioningScope scope,
        ScimStoredResource resource,
        CancellationToken cancellationToken
    )
    {
        foreach (var mapping in _mappings)
        {
            _context
                .GetService<ScimCreateSession>()
                .BeginHostMapping();

            await mapping
                .StageAsync(_context, scope, resource, cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
