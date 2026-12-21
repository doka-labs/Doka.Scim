namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class ScimDeviceCredentialStore
{
    internal async Task<bool> CheckEndpointTokenAsync(
        DbContext db,
        ScimEndpointBindingId binding,
        ScimEndpointPeer peer,
        ReadOnlyMemory<byte> token,
        CancellationToken cancellationToken
    )
    {
        if (token.Length is 0 or > 2000)
        {
            return false;
        }

        var field = s_endpointFields[0];
        var key = ScimIdentityReservation.KeyFor(binding.Tenant, binding.Source, binding.EndpointApp);
        var fieldKey = ScimIdentityReservation.KeyFor(key, field.SchemaId, field.Name);
        var pair = await (from resource in db
                    .Set<ScimResourceRecord>()
                    .AsNoTracking()
                join credential in db
                    .Set<ScimDeviceCredentialRecord>()
                    .AsNoTracking() on resource.StorageKey equals credential.StorageKey
                where resource.StorageKey == key
                    && resource.Revision == binding.ResourceRevision
                    && credential.CredentialKey == fieldKey
                select new
                {
                    Resource = resource,
                    Credential = credential,
                    Role = db
                        .Set<ScimAttributeRecord>()
                        .Where(attribute
                            => attribute.StorageKey == key
                            && attribute.SchemaId == field.SchemaId
                            && attribute.AttributePath == ScimAttributeNames.ApplicationType)
                        .Select(attribute => attribute.TextValue)
                        .SingleOrDefault(),
                })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (pair is null
            || pair.Resource.Id != binding.EndpointApp
            || pair.Resource.SourceId != binding.Source
            || pair.Resource.TenantId != binding.Tenant
            || pair.Resource.BaseSchemaId != field.SchemaId
            || pair.Credential.SchemaId != field.SchemaId
            || pair.Credential.Attribute != field.Name
            || !string.Equals(pair.Role, binding.ApplicationType, StringComparison.OrdinalIgnoreCase)
            || !pair.Credential.Returnable
            || pair.Credential.AssignmentId != binding.CredentialRevision)
        {
            return false;
        }

        var scope = new ScimProvisioningScope(binding.Tenant, binding.Source, peer.Connection.ToString("N"));
        byte[]? envelope = null;
        try
        {
            envelope = _protection?.Unprotect(Binding(scope, pair.Resource, field), pair.Credential.Ciphertext);
            if (envelope is null
                || envelope.Length > 12002)
            {
                return false;
            }

            return CompareToken(envelope, token.Span);
        }
        catch (CryptographicException)
        {
            return false;
        }
        catch (JsonException)
        {
            return false;
        }
        finally
        {
            if (envelope is not null)
            {
                CryptographicOperations.ZeroMemory(envelope);
            }
        }
    }

    private static bool CompareToken(
        ReadOnlySpan<byte> envelope,
        ReadOnlySpan<byte> supplied
    )
    {
        var reader = new Utf8JsonReader(envelope);
        if (!reader.Read()
            || reader.TokenType != JsonTokenType.String)
        {
            return false;
        }

        Span<byte> expected = stackalloc byte[2000];
        Span<byte> a = stackalloc byte[32];
        Span<byte> b = stackalloc byte[32];
        try
        {
            var length = reader.CopyString(expected);
            if (reader.Read())
            {
                return false;
            }

            SHA256.HashData(expected[..length], a);
            SHA256.HashData(supplied, b);

            return CryptographicOperations.FixedTimeEquals(a, b);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(expected);
            CryptographicOperations.ZeroMemory(a);
            CryptographicOperations.ZeroMemory(b);
        }
    }
}
