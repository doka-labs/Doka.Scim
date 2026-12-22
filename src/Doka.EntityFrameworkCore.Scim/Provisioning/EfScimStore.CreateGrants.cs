namespace Doka.EntityFrameworkCore.Scim;

public sealed partial class EfScimStore<TContext>
{
    /// <summary>Returns the submitted fields without the members of a group, or the fields unchanged.</summary>
    private static JsonElement WithoutMembers(
        ScimResourceTypeDefinition type,
        JsonElement submittedFields
    )
    {
        if (ScimMembershipTarget.FieldForSchema(type.BaseSchema.Id) != ScimAttributeNames.Members
            || JsonObject.Create(submittedFields) is not { } body
            || !body.Remove(ScimAttributeNames.Members))
        {
            return submittedFields;
        }

        return JsonSerializer.SerializeToElement(body);
    }

    /// <summary>Checks the created fields against the write grants of the scope.</summary>
    /// <remarks>
    ///     WHY: A grant per type value selects the members by their type, so the element check sees the members
    ///     completed with the type and reference of the resources they name; the field check judges only what the
    ///     caller sent, without those derived values, as an update does.
    /// </remarks>
    private async Task AuthorizeCreateAsync(
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type,
        ScimResourceRecord identity,
        JsonElement submittedFields,
        CancellationToken cancellationToken
    )
    {
        var submitted = ScimJsonValues.Required<JsonObject>(submittedFields);
        var members = await ScimMemberCompletion
            .ResolveAsync(_context, scope, type, identity, [submitted], cancellationToken)
            .ConfigureAwait(false);

        if (members is null)
        {
            ScimFieldWriteAuthorization.ValidateChanges(scope, type, default, submittedFields);

            return;
        }

        var completed = submitted
            .DeepClone()
            .AsObject();

        members.Supply(completed);
        var evaluator = new ScimFilterEvaluator(null, scope.ServiceBase, scope.MembershipTypes);
        ScimChannelElements.Authorize(scope, type, default, JsonSerializer.SerializeToElement(completed), evaluator);
        ScimFieldWriteAuthorization.ValidateFieldChanges(
            scope,
            type,
            default,
            members.WithoutDerivedValues(submitted),
            null,
            evaluator);
    }
}
