namespace Doka.Scim.Protocol.Provisioning;

internal static partial class ScimResourceOperation
{
    /// <summary>
    ///     Resolves the subject binding of the caller within an operation budget of its own and returns the location
    ///     of its bound resource, or null when the caller has no bound resource, the binding does not authorize this
    ///     method or the budget ends first.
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
        catch (ScimProtocolException)
        {
            return null;
        }
        catch (OperationCanceledException error) when (budget.GetTimeout(error) != error)
        {
            return null;
        }
    }
}
