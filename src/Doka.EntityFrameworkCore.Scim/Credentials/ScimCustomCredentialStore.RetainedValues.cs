namespace Doka.EntityFrameworkCore.Scim;

internal sealed partial class ScimCustomCredentialStore
{
    internal static void RetainServerExtensions(
        ScimResourceTypeDefinition type,
        JsonObject desired,
        IEnumerable<string> pointers
    )
    {
        foreach (var pointer in pointers)
        {
            var field = ScimPrivateFieldPath.BindStored(type, pointer);
            if (field.Schema == type.BaseSchema
                || field.Field.Mutability != ScimMutability.ReadOnly
                || field.AttributePath.Contains('.', StringComparison.Ordinal)
                || desired.ContainsKey(field.Schema.Id))
            {
                continue;
            }

            desired[field.Schema.Id] = new JsonObject();
            var schemas = desired
                .RequiredMember(ScimAttributeNames.Schemas)
                .AsArray();

            if (schemas.All(id => id?.GetValue<string>() != field.Schema.Id))
            {
                schemas.Add(field.Schema.Id);
            }
        }
    }

    internal static HashSet<string> RetainedPaths(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        JsonElement before,
        JsonElement after,
        Dictionary<string, JsonElement> stored,
        ScimPatchResult? patch
    )
    {
        var retained = new HashSet<string>(StringComparer.Ordinal);
        ScimPrivateReplacementOwners? owners = null;
        foreach (var (pointer, value) in stored)
        {
            if (ScimScalarComparison.IsUnassigned(value))
            {
                continue;
            }

            var field = ScimPrivateFieldPath.BindStored(type, pointer);
            var position = patch is null
                ? (owners ??= new ScimPrivateReplacementOwners(scope, type)).Rebind(
                    field.Schema,
                    before,
                    after,
                    pointer)
                : patch.GetRetainedPath(pointer);

            if (position is not null
                && ScimPrivateFieldPath
                    .BindStored(type, position)
                    .HasOwner(after))
            {
                retained.Add(position);
            }
        }

        return retained;
    }

    private static void ValidatePrimaryOwners(
        Dictionary<string, JsonElement> values
    )
    {
        const string suffix = "/primary";
        HashSet<string>? primaryLists = null;
        foreach (var (pointer, value) in values)
        {
            if (value.ValueKind != JsonValueKind.True
                || !pointer.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var owner = pointer.AsSpan(0, pointer.Length - suffix.Length);
            var position = owner.LastIndexOf('/');
            if (position < 0
                || !ScimJsonInput.TryParseArrayIndex(owner[(position + 1)..], out _))
            {
                continue;
            }

            primaryLists ??= new HashSet<string>(StringComparer.Ordinal);
            if (!primaryLists.Add(pointer[..position]))
            {
                throw ScimJsonInput.Invalid();
            }
        }
    }
}
