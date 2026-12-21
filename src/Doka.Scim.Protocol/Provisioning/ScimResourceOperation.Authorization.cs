namespace Doka.Scim.Protocol.Provisioning;

internal static partial class ScimResourceOperation
{
    internal static async Task<ScimProvisioningAccess> AuthorizeAsync(
        IServiceProvider services,
        ClaimsPrincipal caller,
        string? channelId,
        ScimChannelKind kind,
        ScimResourceTypeDefinition type,
        string method,
        string? id,
        CancellationToken cancellationToken
    )
    {
        if (caller.Identities.All(identity => !identity.IsAuthenticated))
        {
            throw new ScimProtocolException(ScimHttpStatusCodes.Unauthorized, null, "Authentication required.");
        }

        var operation = OperationFor(method, id);
        var resolver = ScimChannelAccessResolver.For(services, channelId, kind);
        var access = await resolver
            .ResolveAsync(caller, type, operation, id, cancellationToken)
            .ConfigureAwait(false);

        if (access is not null)
        {
            await access
                .EnsureProfileAsync(services, cancellationToken)
                .ConfigureAwait(false);
        }

        var schema = type.BaseSchema.Id;
        if (access is null
            || !access.CanReadSchema(schema)
            || !access.CanReadField(schema, ScimAttributeNames.Id)
            || !access.CanReadField(schema, ScimAttributeNames.Schemas))
        {
            throw Missing();
        }

        ScimRequiredExtensions.Require(services, type, access);
        var capabilities = await ScimOperationCapabilities
            .ResolveAsync(services, caller, channelId, kind, access, cancellationToken)
            .ConfigureAwait(false);

        var authorized = access
            .WithCapabilities(capabilities)
            .BindDisclosure(services, type);

        return authorized
            .WithManagerDisplayAccess(type, services, caller, resolver)
            .WithMemberMirror(type, services, caller);
    }

    internal static ScimProvisioningOperation OperationFor(
        string method,
        string? id
    ) => method switch
    {
        ScimHttpMethods.Post when id is null => ScimProvisioningOperation.Create,
        ScimHttpMethods.Get or ScimHttpMethods.Head when id is not null => ScimProvisioningOperation.Read,
        ScimHttpMethods.Patch when id is not null => ScimProvisioningOperation.Patch,
        ScimHttpMethods.Put when id is not null => ScimProvisioningOperation.Replace,
        ScimHttpMethods.Delete when id is not null => ScimProvisioningOperation.Delete,
        _ => throw new ScimProtocolException(
            ScimHttpStatusCodes.MethodNotAllowed,
            null,
            "Unsupported resource operation."),
    };
}
