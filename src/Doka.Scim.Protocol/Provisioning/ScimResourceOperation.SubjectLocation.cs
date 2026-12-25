namespace Doka.Scim.Protocol.Provisioning;

internal static partial class ScimResourceOperation
{
    /// <summary>
    ///     Resolves the subject binding of the caller within an operation budget of its own and returns the location
    ///     of its bound resource, or null when the caller has no bound resource, the binding does not authorize this
    ///     method or the budget ends first.
    ///     An outage also returns null, because the answer already reports the input error; it is logged as event 4021.
    /// </summary>
    /// <remarks>
    ///     WHY: An input error found before the operation began leaves the binding unresolved, while RFC 7644
    ///     section 3.11 lets a client learn the permanent location behind the alias from every answer.
    ///     https://www.rfc-editor.org/rfc/rfc7644#section-3.11
    /// </remarks>
    internal static async Task<string?> BoundSubjectLocationAsync(
        ScimOperationContext context,
        ScimResourceTypeDefinition[] aliasTypes,
        CancellationToken cancellationToken
    )
    {
        using var budget = ScimOperationBudget.Enter(context, false, cancellationToken);
        try
        {
            var (type, alias) = await ResolveSubjectAsync(context, aliasTypes, budget.Token)
                .ConfigureAwait(false);

            if (alias.ResourceId is not { } id)
            {
                return null;
            }

            var access = await AuthorizeAsync(
                    context.Services,
                    context.Caller,
                    context.ChannelId,
                    context.Input,
                    type,
                    context.Method,
                    id,
                    budget.Token)
                .ConfigureAwait(false);

            CheckAlias(alias, access, type, id);

            return ScimProvisioningSelection.Location(access, type, id);
        }
        catch (ScimProtocolException error)
        {
            ScimSubjectLocationLog.Omitted(context, error);

            return null;
        }
        catch (Exception error) when (budget.IsTimeout(error))
        {
            ScimSubjectLocationLog.Omitted(context, error);

            return null;
        }
    }
}
