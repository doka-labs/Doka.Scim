namespace Doka.Scim.Protocol.Provisioning;

internal static partial class ScimBulkOperation
{
    /// <summary>
    ///     Confirms before the commit that the subject of a Bulk operation still has the access and may still
    ///     submit the fields the operation was admitted with.
    /// </summary>
    private sealed class SubjectCheck
    {
        private readonly ScimProvisioningAccess _access;
        private readonly ScimBulkBinding _binding;
        private readonly ClaimsPrincipal _caller;
        private readonly ScimBulkCommand _command;
        private readonly HashSet<(string Schema, string Path)>? _fields;
        private readonly IServiceProvider _services;

        internal SubjectCheck(
            IServiceProvider services,
            ClaimsPrincipal caller,
            ScimBulkBinding binding,
            ScimBulkCommand command,
            ScimProvisioningAccess access,
            HashSet<(string Schema, string Path)>? fields
        )
        {
            _services = services;
            _caller = caller;
            _binding = binding;
            _command = command;
            _access = access;
            _fields = fields;
        }

        internal async Task ValidateAsync(
            CancellationToken cancellationToken
        )
        {
            var current = await EnsureAccessAsync(_services, _caller, _binding, _command, false, cancellationToken)
                .ConfigureAwait(false);

            if (!_access.HasSameReadContext(current)
                || _access.CompatibilityProfile != current.CompatibilityProfile)
            {
                throw ScimResourceOperation.Missing();
            }

            if (_fields is null)
            {
                return;
            }

            foreach (var (schema, path) in _fields)
            {
                ScimSubmittedFields.Demand(current.Scope, schema, path);
                if (schema == ScimIdentitySchemas.User.Id
                    && path == ScimAttributeNames.Password
                    && current.Capabilities?.ChangePassword == false)
                {
                    throw new ScimProtocolException(
                        ScimHttpStatusCodes.NotImplemented,
                        null,
                        "Password assignment is disabled.");
                }
            }
        }
    }
}
