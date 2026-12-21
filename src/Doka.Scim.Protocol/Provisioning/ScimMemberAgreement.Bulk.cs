namespace Doka.Scim.Protocol.Provisioning;

public sealed partial class ScimMemberAgreement
{
    /// <summary>
    ///     Applies the member agreement of the client to every operation of a Bulk request before it is planned,
    ///     and keeps the member use of each mapped operation in the binding.
    /// </summary>
    /// <remarks>
    ///     WHY: Planning resolves each PATCH path to find bulkId references, and an agreed member is no path of the
    ///     schema. Mapping first lets planning, authorization and validation judge the target alike. A mapping error
    ///     becomes the error of its operation, as a Bulk operation reports its own failure.
    /// </remarks>
    internal static ScimBulkRequest MapBulk(
        ScimOperationContext context,
        ScimBulkAgreementBinding binding,
        IReadOnlyList<ScimResourceTypeDefinition> types,
        ScimBulkRequest request
    )
    {
        if (!context
            .Services
            .GetServices<ScimMemberAgreement>()
            .Any())
        {
            return request;
        }

        var entries = request.Entries.ToBuilder();
        for (var index = 0; index < entries.Count; index++)
        {
            var entry = entries[index];
            if (entry is not { Error: null, Data: { } data, Method: { } method, Path: { } path }
                || (binding.SubjectFor(index)
                        ?.ResourceType
                    ?? ScimBulkRequest.ResolveTarget(method, path, types, out _)) is not { } type)
            {
                continue;
            }

            try
            {
                var body = Map(
                    context.Services,
                    context.Caller,
                    binding.TenantId,
                    binding.SourceId,
                    type,
                    method,
                    Encoding.UTF8.GetBytes(data.GetRawText()),
                    binding.MaximumJsonDepth,
                    out var usage,
                    out var carriers);

                if (carriers is not null)
                {
                    binding.RecordMemberCarriers(index, carriers);
                }

                if (usage is not null)
                {
                    binding.RecordMemberUse(index, usage);
                    using var mapped = JsonDocument.Parse(
                        body,
                        new JsonDocumentOptions { MaxDepth = binding.MaximumJsonDepth });

                    entries[index] = entry with { Data = mapped.RootElement.Clone() };
                }
            }
            catch (ScimProtocolException error)
            {
                entries[index] = entry with { Error = error };
            }
        }

        return request.WithBoundEntries(entries.MoveToImmutable());
    }
}
