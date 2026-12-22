namespace Doka.Scim.Protocol.Search;

/// <summary>Runs one search of a collection or of the root without depending on a transport.</summary>
internal static partial class ScimSearchOperation
{
    /// <summary>
    ///     Authorizes, reads and admits the search, then searches the granted types and releases the page with its
    ///     cursors.
    /// </summary>
    internal static async Task<ScimSearchOperationOutcome> ExecuteAsync(
        ScimOperationContext context,
        ScimSearchOperationRequest request,
        CancellationToken cancellationToken
    )
    {
        // WHY: The budget starts before the first authorization so that a stalled access resolver is bounded too.
        using var budget = ScimOperationBudget.Enter(context, false, cancellationToken);
        try
        {
            var budgetCancellationToken = budget.Token;
            var grants = await AuthorizeAsync(context, request, budgetCancellationToken)
                .ConfigureAwait(false);

            var query = await ReadQueryAsync(context, request, grants, budgetCancellationToken)
                .ConfigureAwait(false);

            // WHY: Agreed members become their targets before the privacy rule, the candidate admission and the field
            // grants judge the search.
            query = query with
            {
                Request = ScimMemberAgreement.MapSearch(context, grants.Scope, request.Types, query.Request),
            };

            var ordered = grants.Ordered();
            var sensitiveUri = await AdmitCandidatesAsync(
                    context,
                    request,
                    grants,
                    (query.Request, ordered),
                    budgetCancellationToken)
                .ConfigureAwait(false);

            using var rate = await ScimSearchRateAdmission
                .AcquireAsync(
                    context,
                    request.RateLimiter,
                    grants.Scope,
                    grants.ReauthorizeAsync,
                    0,
                    budgetCancellationToken)
                .ConfigureAwait(false);

            if (sensitiveUri)
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.Forbidden,
                    ScimErrorKeywords.Sensitive,
                    "Submit this filter in the body of a POST search.");
            }

            await using var admission = await ScimSearchRateAdmission
                .EnterWorkAsync(context, request.Admission, grants.Scope, rate, budgetCancellationToken)
                .ConfigureAwait(false);

            budgetCancellationToken.ThrowIfCancellationRequested();
            try
            {
                return await SearchAsync(context, request, grants, query, ordered, budget)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException error) when (!request.ResponseStarted())
            {
                throw budget.GetTimeout(error);
            }
        }
        catch (OperationCanceledException error) when (!request.ResponseStarted()
            && budget.GetTimeout(error) is ScimProtocolException timeout)
        {
            throw timeout;
        }
    }

    /// <summary>Resolves the search grant of every addressed type the caller may search and binds them.</summary>
    private static async Task<SearchGrants> AuthorizeAsync(
        ScimOperationContext context,
        ScimSearchOperationRequest request,
        CancellationToken cancellationToken
    )
    {
        var grants = new SearchGrants(context, request);
        foreach (var type in request.Types)
        {
            var access = await grants
                .Resolver
                .ResolveAsync(context.Caller, type, ScimProvisioningOperation.Search, null, cancellationToken)
                .ConfigureAwait(false);

            if (ScimSearchPrerequisites.CanSearch(access, type))
            {
                await access
                    .EnsureProfileAsync(context.Services, cancellationToken)
                    .ConfigureAwait(false);

                grants.Add(type, access);
            }
        }

        grants.Bind();

        return grants;
    }

    /// <summary>
    ///     Resolves the effective pagination under the service configuration and reads the search request with the
    ///     policy key its cursors are bound to.
    /// </summary>
    private static async Task<SearchQuery> ReadQueryAsync(
        ScimOperationContext context,
        ScimSearchOperationRequest request,
        SearchGrants grants,
        CancellationToken cancellationToken
    )
    {
        var primary = grants.Primary;
        var service = await ScimOperationCapabilities
            .ResolveAsync(
                context.Services,
                context.Caller,
                context.ChannelId,
                context.Input,
                primary.Access,
                cancellationToken)
            .ConfigureAwait(false);

        var (options, policy, cursorAvailable) = grants.ResolveOptions(service);
        options = options with
        {
            AcceptElementComparison = primary.Access.CompatibilityProfile == ScimCompatibilityProfile.Entra,
        };

        var (read, tokenBudget) = await grants
            .ReadSearchAsync(options, cancellationToken)
            .ConfigureAwait(false);

        var search = read.WithoutHidden(grants.IsHidden);

        ScimSearchExceptionLog.Record(
            () => request.LoggerFor(context, typeof(ScimSearchExceptionLog)),
            grants.Granted.Values.Select(item => item.Grant.PolicyRevision),
            search);

        if (search.Method == ScimPaginationMethod.Cursor
            && cursorAvailable == false)
        {
            throw Unavailable();
        }

        return new SearchQuery(options, policy, search, tokenBudget);
    }

    /// <summary>
    ///     Admits a filter that compares confidential credentials through the candidate budget, which always ends
    ///     the search. Returns whether the URI carries a sensitive filter value.
    /// </summary>
    private static async Task<bool> AdmitCandidatesAsync(
        ScimOperationContext context,
        ScimSearchOperationRequest request,
        SearchGrants grants,
        (ScimSearchRequest Search, GrantedType[] Ordered) read,
        CancellationToken cancellationToken
    )
    {
        var (search, ordered) = read;
        var (candidates, sensitiveUri, rejectedUriCandidates) = PasswordCandidates(request.UriFilters, search, ordered);
        if (candidates <= 0
            && rejectedUriCandidates <= 0)
        {
            return sensitiveUri;
        }

        grants.ComparePasswords();
        var comparisonScopes = ordered
            .Where(item => item.Type.BaseSchema.Id == ScimIdentitySchemas.User.Id)
            .Select(item => item.Access.Scope);

        await ScimPasswordCandidateAdmission
            .CheckAsync(
                context,
                request.RateLimiter,
                () => request.LoggerFor(context, typeof(ScimPasswordCandidateAdmission)),
                grants.Scope,
                comparisonScopes,
                Math.Max(candidates, rejectedUriCandidates),
                sensitiveUri,
                grants.ReauthorizeAsync,
                cancellationToken)
            .ConfigureAwait(false);

        throw ScimPasswordCandidates.Unsupported();
    }
}
