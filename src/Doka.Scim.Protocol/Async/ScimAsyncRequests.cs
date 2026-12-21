namespace Doka.Scim.Protocol.Async;

internal static partial class ScimAsyncRequests
{
    /// <summary>
    ///     Accepts the write for asynchronous execution when the host and the request ask for it, and answers with
    ///     the completed result within the wait budget or with the accepted state. Returns null to run it now.
    /// </summary>
    internal static async Task<ScimResourceOperationOutcome?> TryAcceptAsync(
        ScimOperationContext context,
        ScimResourceOperationRequest request,
        ScimAsyncChannel channel,
        ScimResourceOperationRequest.AsyncWrite write,
        CancellationToken cancellationToken
    )
    {
        var services = context.Services;
        var options = services.GetService<ScimAsyncOptions>();
        if (options is not { Enabled: true })
        {
            return null;
        }

        var access = write.Access;
        var mode = options.EffectiveMode(access.Capabilities);
        if (mode == ScimAsyncMode.None)
        {
            return null;
        }

        var requested = TryPreference(channel.Prefer, out var requestedWait);
        if (!requested
            && mode == ScimAsyncMode.Request)
        {
            return null;
        }

        var wait = WaitBudget(options, requested, requestedWait);

        var method = context.Method;
        if (services.GetService<IScimAsyncAuthority>() is not { } authority
            || services.GetService<IScimAsyncStore>() is not { } store)
        {
            return null;
        }

        var type = write.Type;
        var grant = await authority
            .ResolveAsync(context.Caller, type.Name, method, write.Id, false, cancellationToken)
            .ConfigureAwait(false);

        if (!Matches(grant, access.Scope, type))
        {
            return null;
        }

        var acceptance = new Acceptance((context, request, channel), write, grant, (options, authority, store));

        if (!await acceptance
            .AdmitAsync(cancellationToken)
            .ConfigureAwait(false))
        {
            return null;
        }

        var location = acceptance.Access.ServiceBase.AbsoluteUri.TrimEnd('/')
            + "/AsyncResults/"
            + acceptance.Transaction;

        if (await acceptance
                .TryReadCompletedAsync(channel.Reception(), wait, cancellationToken)
                .ConfigureAwait(false) is { } completed)
        {
            return new ScimResourceOperationOutcome
            {
                Answer = ScimResourceOperationAnswer.Completed,
                Completed = Completion(completed, method, write.Alias is not null, write.MediaType),
            };
        }

        await acceptance
            .CheckSubjectReleaseAsync(cancellationToken)
            .ConfigureAwait(false);

        var resultLocation = write.Alias is not null || options.UseResourceLocation
            ? ScimProvisioningSelection.Location(acceptance.Access, type, acceptance.Subject)
            : location;

        return new ScimResourceOperationOutcome
        {
            Answer = ScimResourceOperationAnswer.Accepted,
            Accepted = new ScimAsyncAccepted(
                acceptance.Transaction,
                resultLocation,
                requested,
                requestedWait.HasValue
                    ? wait
                    : null),
        };
    }

    /// <summary>Decides how the completed result of an accepted write answers the request.</summary>
    private static ScimAsyncCompletion Completion(
        ScimAsyncResult result,
        string method,
        bool subjectAlias,
        string mediaType
    )
    {
        var location = (method == ScimHttpMethods.Post && result.Status == ScimHttpStatusCodes.Created)
            || (subjectAlias && result.Status != ScimHttpStatusCodes.NotFound)
                ? result.Location
                : null;

        if (method == ScimHttpMethods.Patch
            && result is { Status: ScimHttpStatusCodes.NoContent, Version: { } tag })
        {
            return new ScimAsyncCompletion(result, location, tag, null);
        }

        return new ScimAsyncCompletion(
            result,
            location,
            null,
            result is { Resource: { } resource, Version: { } version }
                ? ScimSelectedRepresentation.FromCommittedResult(version, resource, mediaType)
                : null);
    }

    internal static async Task<T> ReadResultAsync<T>(
        ScimOperationContext context,
        IScimAdmissionCoordinator admission,
        Func<CancellationToken, Task<T>> read,
        CancellationToken cancellationToken
    )
    {
        await using var lease = await ScimAdmissionGuard
            .EnterAsync(context, admission, cancellationToken)
            .ConfigureAwait(false);

        return await ScimOperationBudget
            .ReadAsync(context.Services, read, cancellationToken)
            .ConfigureAwait(false);
    }

    internal static async Task<T?> TryReadResultAsync<T>(
        IServiceProvider services,
        IScimAdmissionCoordinator admission,
        Func<CancellationToken, Task<T?>> read,
        CancellationToken cancellationToken
    )
        where T : class
    {
        await using var lease = await ScimAdmissionGuard
            .TryEnterAsync(services, admission, ScimAdmissionUse.Request, cancellationToken)
            .ConfigureAwait(false);

        return lease is null
            ? null
            : await ScimOperationBudget
                .ReadAsync(services, read, cancellationToken)
                .ConfigureAwait(false);
    }

    internal static TimeSpan WaitBudget(
        ScimAsyncOptions options,
        bool requested,
        TimeSpan? wait
    ) => wait switch
    {
        { } explicitWait => explicitWait < options.MaximumWait
            ? explicitWait
            : options.MaximumWait,
        null when requested => options.WaitWithoutPreference,
        null => options.LongThreshold,
    };

    internal static bool TryPreference(
        string[] lines,
        out TimeSpan? wait
    )
    {
        bool? respondAsync = null;
        wait = null;
        var seenWait = false;
        foreach (var value in lines)
        {
            if (!NameValueWithParametersHeaderValue.TryParse(value, out var preference))
            {
                continue;
            }

            if (preference.Name.Equals(ScimHttpPreferences.RespondAsync, StringComparison.OrdinalIgnoreCase))
            {
                respondAsync ??= preference.Value is null or "" or "\"\"";
            }

            if (!seenWait
                && preference.Name.Equals(ScimHttpPreferences.Wait, StringComparison.OrdinalIgnoreCase))
            {
                seenWait = true;
                var text = (preference.Value ?? string.Empty).Trim('"');
                if (text.Length > 0
                    && text.All(char.IsAsciiDigit))
                {
                    wait = uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
                        ? TimeSpan.FromSeconds(seconds)
                        : TimeSpan.MaxValue;
                }
            }
        }

        return respondAsync == true;
    }
}
