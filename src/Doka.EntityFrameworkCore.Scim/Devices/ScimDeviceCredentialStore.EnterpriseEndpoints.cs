namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class ScimDeviceCredentialStore
{
    internal const string EnterpriseSchema = ScimSchemaUris.EndpointApplications;
    internal IScimEnterpriseReferenceDeletion? ReferenceDeletion { get; }

    internal async Task<bool> AssignEnterpriseEndpointsAsync(
        DbContext db,
        ScimProvisioningScope scope,
        ScimResourceRecord resource,
        JsonObject body,
        JsonObject? previous,
        ScimPatchResult? patch,
        CancellationToken cancellationToken
    )
    {
        if (resource.BaseSchemaId != ScimDeviceSchemas.Device.Id
            || body[EnterpriseSchema] is not JsonObject fields)
        {
            return false;
        }

        if (_enterpriseEndpoints is null)
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "An enterprise endpoint assignment is required.");
        }

        if (fields[ScimAttributeNames.Applications] is not JsonArray { Count: > 0 } applications)
        {
            throw InvalidValue();
        }

        var requested = RequestedApplications(applications);
        var ids = requested
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var inventory = ScimIdentityReservation.KeyFor(scope.TenantId, scope.SourceId, string.Empty);
        var comparisonKeys = ids
            .Select(id => ScimIdentitySearchKeys.Match(ScimStringComparison.GetKey(id, false)))
            .ToArray();

        var permitted = ScimDeviceGrants.Allowed(db, scope, ScimDeviceAccessMode.Read);

        // WHY: The deletion of an application rejects or cleans the devices that reference it. A shared lock on the
        // referenced application rows makes the deletion wait for this write, and makes this write wait for a running
        // deletion and then find the application gone, so no reference outlives its application.
        var targets = await ScimRowLocking
            .Shared(
                db,
                db
                    .Set<ScimResourceRecord>()
                    .AsNoTracking()
                    .Where(row => row.InventoryDigest == inventory
                        && row.BaseSchemaId == ScimDeviceSchemas.EndpointApp.Id
                        && comparisonKeys.Contains(row.MembershipValueMatch)))
            .Select(row => new EndpointTarget(row.Id, row.ResourceEndpoint, permitted.Contains(row.StorageKey)))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var actual = targets
            .Where(row => row.Id.Length == 36 && Guid.TryParseExact(row.Id, "D", out _))
            .ToLookup(row => row.Id, StringComparer.OrdinalIgnoreCase);

        var old = PreviousReferences(previous, patch);
        var live = BindApplications(scope, applications, requested, actual, old, patch);

        var assigned = await _enterpriseEndpoints
            .ResolveAsync(db, scope, resource.Id, live.ToArray(), cancellationToken)
            .ConfigureAwait(false);

        if (assigned is null
            || !IsAbsoluteUri(assigned.Control)
            || (assigned.Telemetry is { } telemetry && !IsAbsoluteUri(telemetry)))
        {
            throw new ScimProtocolException(
                ScimHttpStatusCodes.ServiceUnavailable,
                null,
                "An authorized enterprise endpoint assignment is unavailable.");
        }

        fields[ScimAttributeNames.DeviceControlEnterpriseEndpoint] = assigned.Control;
        fields.Remove(ScimAttributeNames.TelemetryEnterpriseEndpoint);
        if (assigned.Telemetry is not null)
        {
            fields[ScimAttributeNames.TelemetryEnterpriseEndpoint] = assigned.Telemetry;
        }

        return true;
    }

    private static List<string> RequestedApplications(
        JsonArray applications
    )
    {
        var requested = new List<string>(applications.Count);
        foreach (var application in applications)
        {
            if (application is not JsonObject item
                || item[ScimAttributeNames.Value]
                    ?.GetValue<string>() is not { Length: 36 } id
                || !Guid.TryParseExact(id, "D", out var value))
            {
                throw InvalidValue();
            }

            requested.Add(value.ToString("D"));
        }

        return requested;
    }

    /// <summary>Indexes the stored application references by value, or by retained patch path and value.</summary>
    private static Dictionary<string, Queue<(string Id, string Reference)>> PreviousReferences(
        JsonObject? previous,
        ScimPatchResult? patch
    )
    {
        var old = new Dictionary<string, Queue<(string Id, string Reference)>>(StringComparer.OrdinalIgnoreCase);
        if (previous?[EnterpriseSchema]?[ScimAttributeNames.Applications] is JsonArray priorApplications)
        {
            for (var i = 0; i < priorApplications.Count; i++)
            {
                var item = priorApplications[i];
                var retainedPath = patch?.GetRetainedPath(ApplicationPath(i));
                if (patch is not null
                    && retainedPath is null)
                {
                    continue;
                }

                if (item?[ScimAttributeNames.Value]
                        ?.GetValue<string>() is { } id
                    && item[ScimAttributeNames.Ref]
                        ?.GetValue<string>() is { } reference)
                {
                    var key = retainedPath is null
                        ? id
                        : retainedPath + ":" + id;

                    if (!old.TryGetValue(key, out var references))
                    {
                        old[key] = references = new Queue<(string Id, string Reference)>();
                    }

                    references.Enqueue((id, reference));
                }
            }
        }

        return old;
    }

    /// <summary>
    ///     Keeps a stored reference to an application that is no longer found, or binds each requested application to
    ///     its one authorized target; returns the live target ids.
    /// </summary>
    private static HashSet<string> BindApplications(
        ScimProvisioningScope scope,
        JsonArray applications,
        List<string> requested,
        ILookup<string, EndpointTarget> actual,
        Dictionary<string, Queue<(string Id, string Reference)>> old,
        ScimPatchResult? patch
    )
    {
        var live = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < applications.Count; i++)
        {
            var candidates = actual[requested[i]]
                .ToArray();

            var oldKey = patch is null
                ? requested[i]
                : ApplicationPath(i) + ":" + requested[i];

            if (old.TryGetValue(oldKey, out var references)
                && references.TryDequeue(out var saved)
                && candidates.All(row => row.Id != saved.Id))
            {
                applications
                    .RequiredItem(i)[ScimAttributeNames.Value] = saved.Id;

                applications
                    .RequiredItem(i)[ScimAttributeNames.Ref] = saved.Reference;

                continue;
            }

            if (candidates is not [{ Authorized: true } target]
                || (scope.RelatedIds is not null && !scope.RelatedIds.Contains(target.Id)))
            {
                throw InvalidValue();
            }

            live.Add(target.Id);
            applications
                .RequiredItem(i)[ScimAttributeNames.Value] = target.Id;

            applications
                .RequiredItem(i)[ScimAttributeNames.Ref] = ScimServiceBase.ResourceLocation(
                scope.ServiceBase?.AbsoluteUri,
                target.ResourceEndpoint,
                target.Id);
        }

        return live;
    }

    private static string ApplicationPath(
        int index
    ) => "/" + EnterpriseSchema + "/applications/" + index.ToString(CultureInfo.InvariantCulture) + "/value";

    private static bool IsAbsoluteUri(
        string text
    ) => ScimReferenceUri.TryParse(text, out var uri) && uri.IsAbsoluteUri;

    private sealed record EndpointTarget(
        string Id,
        string ResourceEndpoint,
        bool Authorized
    );
}
