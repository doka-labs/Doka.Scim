namespace Doka.Scim.Protocol.Async;

internal static partial class ScimAsyncRequests
{
    internal static bool CheckBody(
        ReadOnlyMemory<byte> bytes,
        ScimResourceTypeDefinition type,
        ScimProvisioningAccess access,
        string method,
        int maximumJsonDepth,
        int maximumPatchOperations,
        ScimFilterLimits patchPathLimits
    )
    {
        var sensitive = false;
        if (method == ScimHttpMethods.Patch)
        {
            var patch = ScimPatchParser.Parse(
                bytes,
                type,
                access.CompatibilityProfile,
                maximumPatchOperations,
                patchPathLimits,
                maximumJsonDepth);

            ScimProvisioningFields.CheckPatch(access, patch);

            // WHY: The indexable collection is walked by index; the body leaves it unchanged.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var i = 0; i < patch.Length; i++)
            {
                var operation = patch[i];
                var assignments = operation.Assignments;

                // WHY: The indexable collection is walked by index; the body leaves it unchanged.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var j = 0; j < assignments.Length; j++)
                {
                    var assignment = assignments[j];
                    sensitive |= ScimSensitiveFields.IsSensitive(assignment.Path.Parent);
                }
            }

            return sensitive;
        }

        if (method != ScimHttpMethods.Delete)
        {
            var input = ScimProvisioningFields.ParseInput(
                bytes,
                type,
                maximumJsonDepth,
                access,
                method == ScimHttpMethods.Post);

            ScimProvisioningFields.CheckInput(access, type, input);
            sensitive = !input.GetWriteOnlyValues()
                    .IsEmpty

                // WHY: The Okta placeholder password is ignored when bound but stays in the request bytes.
                || input.IgnoredCreationPassword
                || type == ScimDeviceResourceTypes.Device
                || type == ScimDeviceResourceTypes.EndpointApp
                || type.BaseSchema.Attributes.Any(field
                    => ScimSensitiveFields.IsSensitive(field)
                    && input.WritableAttributes.TryGetProperty(field.Name, out _))
                || type.Extensions.Any(extension
                    => input.WritableAttributes.TryGetProperty(extension.Schema.Id, out var fields)
                    && extension.Schema.Attributes.Any(field
                        => ScimSensitiveFields.IsSensitive(field) && fields.TryGetProperty(field.Name, out _)));
        }

        return sensitive;
    }

    internal static ScimAsyncIntent CreateIntent(
        IServiceProvider services,
        ScimProvisioningAccess access,
        ScimResourceTypeDefinition type,
        string method,
        string txn,
        string subject,
        ReadOnlyMemory<byte> bytes,
        ScimAsyncData data,
        ScimAsyncOptions options,
        ScimAsyncBatchSlot? slot
    )
    {
        var protector = Protector(services, access.Scope, txn, "request");
        byte[]? protectedBody = null;
        DateTimeOffset? expires = null;
        if (data.Sensitive)
        {
            var plaintext = bytes.ToArray();
            try
            {
                protectedBody = Protector(services, access.Scope, txn, "sensitive")
                    .Protect(plaintext);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }

            expires = services
                    .GetRequiredService<TimeProvider>()
                    .GetUtcNow()
                + options.SensitiveInputLifetime;
        }

        return new ScimAsyncIntent(
            txn,
            access.Scope,
            type.Name,
            method,
            subject,
            protector.Protect(JsonSerializer.SerializeToUtf8Bytes(data)),
            protectedBody,
            expires,
            slot) { CollectionKey = data.CollectionKey };
    }
}
