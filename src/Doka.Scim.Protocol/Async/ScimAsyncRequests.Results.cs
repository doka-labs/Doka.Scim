namespace Doka.Scim.Protocol.Async;

internal static partial class ScimAsyncRequests
{
    internal static bool CarriesCredentials(
        ScimResourceTypeDefinition type,
        ScimAsyncResult result
    ) => result is { Status: < ScimHttpStatusCodes.BadRequest, Resource: { } document }
        && ScimNativeCredentialFields
            .Present(type, document)
            .Any();

    internal static ScimAsyncResult OpenResult(
        IServiceProvider services,
        ScimAsyncRecord record,
        ScimAsyncGrant? current
    )
    {
        if (current is null
            || !Matches(current, record.Intent.Scope, current.ResourceType)
            || current.ResourceType.Name != record.Intent.ResourceType
            || record.Intent.CollectionKey != ScimScopedKey.ForCollection(current.ResourceType))
        {
            throw Missing();
        }

        if (record.Removed)
        {
            throw Removed(services.GetRequiredService<ScimAsyncOptions>());
        }

        RequireLiveResult(services, record.Completed);

        var bytes = record.ProtectedResult ?? throw Unavailable();
        ScimAsyncResult value;
        try
        {
            var plain = Protector(services, current.Scope, record.Intent.TransactionId, "result")
                .Unprotect(bytes);

            try
            {
                value = JsonSerializer.Deserialize<ScimAsyncResult>(plain) ?? throw Unavailable();
                if (value.CollectionKey != ScimScopedKey.ForCollection(current.ResourceType))
                {
                    throw Missing();
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plain);
            }
        }
        catch (Exception error) when (error is CryptographicException or JsonException or ArgumentException)
        {
            throw Unavailable();
        }

        var credentials = CarriesCredentials(current.ResourceType, value);
        if ((credentials
                && (value.Binding.CredentialRevision is null || !ScimCompletionCredentialPolicy.Available(current)))
            || value.DisclosureRevision != current.DisclosureRevision
            || value.Issuer != current.Issuer
            || value.Audience != current.Audience
            || value.Binding != ScimCompletionBinding.For(current, credentials))
        {
            throw Missing();
        }

        return value;

        static ScimProtocolException Unavailable() => new(
            ScimHttpStatusCodes.ServiceUnavailable,
            null,
            "The stored completion cannot be read.");
    }

    /// <summary>
    ///     Confirms that the caller may still receive the historical result. A result with credentials is only
    ///     released through a retrieval whose transport the channel can qualify.
    /// </summary>
    /// <param name="authority">The host authority of asynchronous results.</param>
    /// <param name="caller">The caller of the retrieval.</param>
    /// <param name="record">The stored operation.</param>
    /// <param name="expected">The grant the result was opened under.</param>
    /// <param name="retrieval">
    ///     The services of the retrieval and its transport check, or null outside a retrieval.
    /// </param>
    /// <param name="result">The opened result, or null when it is not opened.</param>
    /// <param name="cancellationToken">Cancels the checks.</param>
    internal static async Task VerifyResultReleaseAsync(
        IScimAsyncAuthority authority,
        ClaimsPrincipal caller,
        ScimAsyncRecord record,
        ScimAsyncGrant expected,
        (IServiceProvider Services, Func<CancellationToken, Task<bool>> TransportQualifiedAsync)? retrieval,
        ScimAsyncResult? result,
        CancellationToken cancellationToken
    )
    {
        var intent = record.Intent;
        var owner = await authority
            .IdentifyAsync(caller, cancellationToken)
            .ConfigureAwait(false);

        if (owner is null
            || !Matches(expected, owner, expected.ResourceType)
            || !Matches(expected, intent.Scope, expected.ResourceType)
            || expected.ResourceType.Name != intent.ResourceType
            || intent.CollectionKey != ScimScopedKey.ForCollection(expected.ResourceType))
        {
            throw Missing();
        }

        var current = await authority
            .ResolveAsync(caller, intent.ResourceType, intent.Method, intent.SubjectId, true, cancellationToken)
            .ConfigureAwait(false);

        var credentials = result is not null && CarriesCredentials(expected.ResourceType, result);
        if (!MatchesHistoricalGrant(expected, current, credentials))
        {
            throw Missing();
        }

        if (credentials && result is { Resource: { } document })
        {
            if (retrieval is not { } release
                || current is null
                || (current.Encryption is null
                    && !await release
                        .TransportQualifiedAsync(cancellationToken)
                        .ConfigureAwait(false)))
            {
                throw Missing();
            }

            var access = await ScimChannelAccessResolver
                .For(release.Services, result.ChannelId, ScimChannelKind.Scim)
                .ResolveAsync(
                    caller,
                    current.ResourceType,
                    ScimProvisioningOperation.Read,
                    intent.SubjectId,
                    cancellationToken)
                .ConfigureAwait(false);

            if (access is null
                || !Matches(current, access.Scope, current.ResourceType))
            {
                throw Missing();
            }

            foreach (var field in ScimNativeCredentialFields.Present(current.ResourceType, document))
            {
                if (!ScimCompletionCredentialPolicy.Allows(
                    release.Services,
                    caller,
                    current,
                    intent,
                    field.SchemaId,
                    field.Attribute,
                    historical: true,
                    reader: access.Scope))
                {
                    throw Missing();
                }
            }
        }
    }

    internal static ScimProtocolException Removed(
        ScimAsyncOptions options
    ) => options.ConcealRemoved
        ? Missing()
        : new ScimProtocolException(ScimHttpStatusCodes.Gone, null, "The completion is no longer available.");

    internal static void RequireLiveResult(
        IServiceProvider services,
        DateTimeOffset? completed
    )
    {
        if (completed is null
            || services
                .GetRequiredService<TimeProvider>()
                .GetUtcNow()
            - completed.Value
            >= services.GetRequiredService<ScimAsyncOptions>()
                .ResultLifetime)
        {
            throw Missing();
        }
    }

    internal static bool MatchesHistoricalGrant(
        ScimAsyncGrant expected,
        ScimAsyncGrant? current,
        bool credentials = false
    ) => current is not null
        && Matches(current, expected.Scope, expected.ResourceType)
        && current.DisclosureRevision == expected.DisclosureRevision
        && current.Issuer == expected.Issuer
        && current.Audience == expected.Audience
        && ScimCompletionBinding.For(current, credentials) == ScimCompletionBinding.For(expected, credentials);

    internal static bool Matches(
        [NotNullWhen(true)] ScimAsyncGrant? grant,
        ScimProvisioningScope scope,
        ScimResourceTypeDefinition type
    ) => grant is not null
        && grant.Scope.SourceId == scope.SourceId
        && grant.Scope.TenantId == scope.TenantId
        && grant.Scope.ActorId == scope.ActorId
        && grant.ResourceType == type
        && !string.IsNullOrEmpty(grant.DisclosureRevision);

    internal static IDataProtector Protector(
        IServiceProvider services,
        ScimProvisioningScope scope,
        string txn,
        string purpose
    ) => services
        .GetRequiredService<IDataProtectionProvider>()
        .CreateProtector("Doka.Scim.Async.v1", scope.TenantId, scope.SourceId, scope.ActorId, txn, purpose);

    internal static ScimProtocolException Missing() => new(
        ScimHttpStatusCodes.NotFound,
        null,
        "Asynchronous operation not found.");
}
