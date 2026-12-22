namespace Doka.Scim.Protocol.Discovery;

public sealed partial class ScimServiceCapabilities
{
    internal JsonObject? ToAuthorizedDocument(
        Uri location,
        Func<string, bool> canRead,
        string? effectiveAsyncRequest = null,
        bool? effectiveEtag = null,
        ScimPaginationCapabilities? effectivePagination = null,
        Uri? generatedDocumentation = null
    )
    {
        ArgumentNullException.ThrowIfNull(location);
        ArgumentNullException.ThrowIfNull(canRead);
        if (!canRead(ScimAttributeNames.Schemas))
        {
            return null;
        }

        var granted = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in ScimDiscoverySchemas.ServiceProviderConfig.Attributes)
        {
            if (!canRead(field.Name))
            {
                if (field.Required)
                {
                    return null;
                }

                continue;
            }

            var complete = true;
            foreach (var child in field.SubAttributes)
            {
                var path = field.Name + "." + child.Name;
                if (canRead(path))
                {
                    granted.Add(path);
                }
                else if (child.Required)
                {
                    complete = false;
                }
            }

            if (complete)
            {
                granted.Add(field.Name);
            }
            else if (field.Required)
            {
                return null;
            }
        }

        if (canRead(ScimAttributeNames.Meta))
        {
            granted.Add(ScimAttributeNames.Meta);
            if (canRead(ScimAttributePaths.MetaLocation))
            {
                granted.Add(ScimAttributePaths.MetaLocation);
            }

            if (canRead(ScimAttributePaths.MetaResourceType))
            {
                granted.Add(ScimAttributePaths.MetaResourceType);
            }
        }

        var asyncRequest = effectiveAsyncRequest ?? AsyncRequest;

        // WHY: A reference the host sets replaces the generated help page, which only fills the gap the host leaves.
        var document = BuildDocument(
            location,
            granted.Contains,
            asyncRequest,
            effectiveEtag ?? Etag,
            Documentation ?? generatedDocumentation,
            effectivePagination);

        // WHY: RFC 7644 section 4 makes /ServiceProviderConfig the endpoint every client reads its capabilities from.
        // A caller who may not read securityEvents receives the members it may read, as for every other optional
        // member, instead of no document.
        // https://www.rfc-editor.org/rfc/rfc7644#section-4
        return document;
    }

    private JsonObject BuildDocument(
        Uri location,
        Func<string, bool> canRead,
        string? asyncRequest,
        bool etag,
        Uri? documentation,
        ScimPaginationCapabilities? effectivePagination = null
    )
    {
        JsonObject document = new()
        {
            [ScimAttributeNames.Schemas] = new JsonArray(ScimSchemaUris.ServiceProviderConfig),
            [ScimAttributeNames.Patch] = Supported(Patch),
            [ScimAttributeNames.Bulk] = new JsonObject
            {
                [ScimAttributeNames.Supported] = Bulk,
                [ScimAttributeNames.MaxOperations] = BulkMaxOperations,
                [ScimAttributeNames.MaxPayloadSize] = BulkMaxPayloadSize,
            },
            [ScimAttributeNames.Filter] = new JsonObject
            {
                [ScimAttributeNames.Supported] = Filter,
                [ScimAttributeNames.MaxResults] = MaxPageSize,
            },
            [ScimAttributeNames.Sort] = Supported(Sort),
            [ScimAttributeNames.ChangePassword] = Supported(ChangePassword),
            [ScimAttributeNames.Etag] = Supported(etag),
            [ScimAttributeNames.AuthenticationSchemes] = AuthenticationSchemes(location, canRead),
        };

        if (canRead(ScimAttributeNames.Meta)
            && Meta(location, canRead) is { } meta)
        {
            document[ScimAttributeNames.Meta] = meta;
        }

        if (documentation is not null
            && canRead(ScimAttributeNames.DocumentationUri))
        {
            document[ScimAttributeNames.DocumentationUri] = HelpUrl(location, documentation);
        }

        if ((effectivePagination ?? Pagination) is { } pagination
            && canRead(ScimAttributeNames.Pagination))
        {
            document[ScimAttributeNames.Pagination] = PaginationDetails(pagination, canRead);
        }

        if (canRead(ScimAttributeNames.SecurityEvents)
            && (asyncRequest is not null || !_eventUris.IsEmpty)
            && SecurityEvents(asyncRequest, canRead) is { } events)
        {
            document[ScimAttributeNames.SecurityEvents] = events;
        }

        return document;
    }

    private JsonArray AuthenticationSchemes(
        Uri location,
        Func<string, bool> canRead
    )
    {
        JsonArray authentication = [];
        foreach (var scheme in _schemes)
        {
            JsonObject entry = new()
            {
                [ScimAttributeNames.Type] = scheme.Type,
                [ScimAttributeNames.Name] = scheme.Name,
                [ScimAttributeNames.Description] = scheme.Description,
            };

            if (scheme.Specification is not null
                && canRead(ScimAttributePaths.AuthenticationSchemesSpecUri))
            {
                entry[ScimAttributeNames.SpecUri] = HelpUrl(location, scheme.Specification);
            }

            if (scheme.Documentation is not null
                && canRead(ScimAttributePaths.AuthenticationSchemesDocumentationUri))
            {
                entry[ScimAttributeNames.DocumentationUri] = HelpUrl(location, scheme.Documentation);
            }

            if (scheme.Primary
                && canRead(ScimAttributePaths.AuthenticationSchemesPrimary))
            {
                entry[ScimAttributeNames.Primary] = true;
            }

            authentication.Add(entry);
        }

        return authentication;
    }

    /// <summary>Builds the readable meta members.</summary>
    /// <returns>The members, or null when none is readable.</returns>
    private static JsonObject? Meta(
        Uri location,
        Func<string, bool> canRead
    )
    {
        JsonObject meta = [];
        if (canRead(ScimAttributePaths.MetaLocation))
        {
            meta[ScimAttributeNames.Location] = location.AbsoluteUri;
        }

        if (canRead(ScimAttributePaths.MetaResourceType))
        {
            meta[ScimAttributeNames.ResourceType] = "ServiceProviderConfig";
        }

        return meta.Count > 0
            ? meta
            : null;
    }

    private static JsonObject PaginationDetails(
        ScimPaginationCapabilities pagination,
        Func<string, bool> canRead
    )
    {
        JsonObject details = new()
        {
            [ScimAttributeNames.Cursor] = pagination.Cursor,
            [ScimAttributeNames.Index] = pagination.Index,
        };

        if (pagination.DefaultPaginationMethod is { } method
            && canRead(ScimAttributePaths.PaginationDefaultPaginationMethod))
        {
            details[ScimAttributeNames.DefaultPaginationMethod] = method;
        }

        if (pagination.DefaultPageSize is { } size
            && canRead(ScimAttributePaths.PaginationDefaultPageSize))
        {
            details[ScimAttributeNames.DefaultPageSize] = size;
        }

        if (pagination.MaxPageSize is { } maximum
            && canRead(ScimAttributePaths.PaginationMaxPageSize))
        {
            details[ScimAttributeNames.MaxPageSize] = maximum;
        }

        if (pagination.CursorTimeoutSeconds is { } timeout
            && canRead(ScimAttributePaths.PaginationCursorTimeout))
        {
            details[ScimAttributeNames.CursorTimeout] = timeout;
        }

        return details;
    }

    /// <summary>Builds the readable security event members.</summary>
    /// <returns>The members, or null when none is readable.</returns>
    private JsonObject? SecurityEvents(
        string? asyncRequest,
        Func<string, bool> canRead
    )
    {
        JsonObject events = [];
        if (asyncRequest is not null
            && canRead(ScimAttributePaths.SecurityEventsAsyncRequest))
        {
            events[ScimAttributeNames.AsyncRequest] = asyncRequest;
        }

        if (!_eventUris.IsEmpty
            && canRead(ScimAttributePaths.SecurityEventsEventUris))
        {
            JsonArray uris = [.. _eventUris];

            events[ScimAttributeNames.EventUris] = uris;
        }

        return events.Count > 0
            ? events
            : null;
    }

    private static JsonObject Supported(
        bool supported
    ) => new() { [ScimAttributeNames.Supported] = supported };
}
