using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.Scim.Protocol.Admission;

namespace Doka.AspNetCore.Scim.Tests.Admission;

public sealed partial class ScimSharedBudgetHttpTests
{
    private static ScimServiceCapabilities Capabilities() => new(
        [new ScimAuthenticationScheme("oauthbearertoken", "Bearer", "Test bearer token.")]);

    private static Action<IServiceCollection> Capacity(
        int capacity,
        Subject? subject = null
    ) => services =>
    {
        services.AddSingleton(new ScimAdmissionOptions { Capacity = capacity });
        if (subject is not null)
        {
            services.AddSingleton<IScimMeResolver>(subject);
        }
    };

    private static async Task<string> CreateAsync(
        ScimProviderTestHost host,
        string userName,
        CancellationToken cancellationToken
    ) => Assert.IsType<string>(
        (await host.CreateUserAsync(userName, cancellationToken))
        .GetProperty("id")
        .GetString(),
        exactMatch: false);

    /// <summary>One request of a class, with the authorization the provider repeats under its permit.</summary>
    private static Exchange Describe(
        string request,
        string id,
        string name
    ) => request switch
    {
        "GET /Users/{id}" => new Exchange(HttpMethod.Get, "/Users/" + id, null, ScimProvisioningOperation.Read, 2),
        "GET /Users" => new Exchange(HttpMethod.Get, "/Users", null, ScimProvisioningOperation.Search, 2),
        "POST /Users/.search" => new Exchange(
            HttpMethod.Post,
            "/Users/.search",
            $$"""{"schemas":["{{SearchSchema}}"],"filter":"userName pr"}""",
            ScimProvisioningOperation.Search,
            2),
        "POST /Users" => new Exchange(
            HttpMethod.Post,
            "/Users",
            User(name),
            ScimProvisioningOperation.Create,
            2,
            HttpStatusCode.Created),
        "PUT /Users/{id}" => new Exchange(
            HttpMethod.Put,
            "/Users/" + id,
            User(name),
            ScimProvisioningOperation.Replace,
            2),
        "PATCH /Users/{id}" => new Exchange(
            HttpMethod.Patch,
            "/Users/" + id,
            $$"""{"schemas":["{{PatchSchema}}"],"Operations":["""
            + $$"""{"op":"replace","path":"displayName","value":"{{name}}"}]}""",
            ScimProvisioningOperation.Patch,
            2),
        "DELETE /Users/{id}" => new Exchange(
            HttpMethod.Delete,
            "/Users/" + id,
            null,
            ScimProvisioningOperation.Delete,
            2,
            HttpStatusCode.NoContent),
        "POST /Bulk" => new Exchange(HttpMethod.Post, "/Bulk", Bulk(name), ScimProvisioningOperation.Create, 1),
        "GET /Me" => new Exchange(HttpMethod.Get, "/Me", null, ScimProvisioningOperation.Read, 2),
        "PATCH /Me" => new Exchange(
            HttpMethod.Patch,
            "/Me",
            $$"""{"schemas":["{{PatchSchema}}"],"Operations":[{"op":"replace","path":"title","value":"{{name}}"}]}""",
            ScimProvisioningOperation.Patch,
            2),
        "GET /Schemas" => Discovery("/Schemas", ScimDiscoveryEndpoint.Schemas),
        "GET /Schemas/{id}" => Discovery("/Schemas/" + UserSchema, ScimDiscoveryEndpoint.Schemas),
        "GET /ResourceTypes" => Discovery("/ResourceTypes", ScimDiscoveryEndpoint.ResourceTypes),
        "GET /ResourceTypes/{id}" => Discovery("/ResourceTypes/User", ScimDiscoveryEndpoint.ResourceTypes),
        "GET /ServiceProviderConfig" => Discovery(
            "/ServiceProviderConfig",
            ScimDiscoveryEndpoint.ServiceProviderConfig),
        _ => throw new ArgumentOutOfRangeException(nameof(request), request, null),
    };

    private static Exchange Discovery(
        string path,
        ScimDiscoveryEndpoint endpoint
    ) => new(HttpMethod.Get, path, null, ScimProvisioningOperation.Read, 0) { Endpoint = endpoint };

    private static string User(
        string userName,
        string additionalMembers = ""
    ) => $$"""{"schemas":["{{UserSchema}}"],"userName":"{{userName}}"{{additionalMembers}}}""";

    private static string Bulk(
        string userName,
        string additionalMembers = ""
    ) => $$$"""
        {"schemas":["{{{BulkSchema}}}"]{{{additionalMembers}}},"Operations":[{"method":"POST","path":"/Users",
        "bulkId":"one","data":{{{User(userName)}}}}]}
        """;

    private static async Task<HttpResponseMessage> SendAsync(
        ScimProviderTestHost host,
        Exchange exchange,
        CancellationToken cancellationToken,
        string basePath = ScimProviderTestHost.BasePath,
        string client = "client",
        Action<HttpRequestMessage>? decorate = null
    )
    {
        using var request = new HttpRequestMessage(
            exchange.Method,
            new Uri(basePath + exchange.Path, UriKind.Relative));

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", client);
        if (exchange.Body is not null)
        {
            request.Content = new StringContent(exchange.Body, Encoding.UTF8, "application/scim+json");
        }

        decorate?.Invoke(request);

        return await host.Client.SendAsync(request, cancellationToken);
    }

    /// <summary>Sends a request and returns once it waits at the authorization it repeats under its permit.</summary>
    private static async Task<InFlight> HoldAsync(
        ScimProviderTestHost host,
        ScimProviderTestPolicy policy,
        Exchange exchange,
        CancellationToken cancellationToken,
        string basePath = ScimProviderTestHost.BasePath
    )
    {
        var proceed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var earlier = policy.BeforeResolve;
        var earlierDiscovery = policy.BeforeDiscovery;
        var authorizations = 0;
        policy.BeforeDiscovery = async (endpoint, callbackCancellationToken) =>
        {
            if (earlierDiscovery is not null)
            {
                await earlierDiscovery(endpoint, callbackCancellationToken);
            }

            // WHY: A discovery request asks its resolver first under its permit; a Bulk request arriving later
            // asks the same resolver and has to pass.
            if (endpoint == exchange.Endpoint
                && Interlocked.Increment(ref authorizations) == 1)
            {
                reached.SetResult();
                await proceed.Task.WaitAsync(callbackCancellationToken);
            }
        };

        policy.BeforeResolve = async (operation, callbackCancellationToken) =>
        {
            if (earlier is not null)
            {
                await earlier(operation, callbackCancellationToken);
            }

            if (exchange.Endpoint is null
                && operation == exchange.Operation
                && Interlocked.Increment(ref authorizations) == exchange.AdmittedAuthorization)
            {
                reached.SetResult();
                await proceed.Task.WaitAsync(callbackCancellationToken);
            }
        };

        var sending = SendAsync(host, exchange, cancellationToken, basePath);
        await ScimAdmissionProbe.ReachedAsync(reached.Task.WaitAsync(cancellationToken), sending);

        return new InFlight(proceed, sending);
    }

    private static async Task<(HttpStatusCode Status, string Text)> ReadAsync(
        Task<HttpResponseMessage> sending,
        CancellationToken cancellationToken
    )
    {
        using var response = await sending;
        return (response.StatusCode, await response.Content.ReadAsStringAsync(cancellationToken));
    }

    private static async Task<Rejection> RejectionAsync(
        Task<HttpResponseMessage> sending,
        CancellationToken cancellationToken
    )
    {
        using var response = await sending;

        return new Rejection(
            response.StatusCode,
            response.Headers.Contains("Retry-After"),
            await response.Content.ReadAsStringAsync(cancellationToken));
    }

    private static void AssertOccupied(
        Rejection rejection
    )
    {
        Assert.True(
            rejection.Status == HttpStatusCode.ServiceUnavailable,
            $"Expected HTTP 503, received {(int)rejection.Status}: {rejection.Text}");

        Assert.False(rejection.RetryAfter);
        using var error = JsonDocument.Parse(rejection.Text);
        Assert.Equal(
            ScimProviderTestHost.ErrorSchema,
            Assert
                .Single(
                    error
                        .RootElement
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal(
            "503",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            Occupied,
            error
                .RootElement
                .GetProperty("detail")
                .GetString());

        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
    }

    private sealed record Exchange(
        HttpMethod Method,
        string Path,
        string? Body,
        ScimProvisioningOperation Operation,
        int AdmittedAuthorization,
        HttpStatusCode Success = HttpStatusCode.OK
    )
    {
        /// <summary>The endpoint of a discovery request, which no provisioning authorization precedes.</summary>
        internal ScimDiscoveryEndpoint? Endpoint { get; init; }
    }

    private sealed record Rejection(
        HttpStatusCode Status,
        bool RetryAfter,
        string Text
    );

    /// <summary>A request that holds its permit until the test lets it finish.</summary>
    private sealed record InFlight(
        TaskCompletionSource Proceed,
        Task<HttpResponseMessage> Sending
    )
    {
        internal async Task<(HttpStatusCode Status, string Text)> FinishAsync(
            CancellationToken cancellationToken
        )
        {
            Proceed.TrySetResult();
            return await ReadAsync(Sending, cancellationToken);
        }
    }

    /// <summary>Counts the database commands that read or write the stored users.</summary>
    private sealed class ResourceCommands : DbCommandInterceptor
    {
        private int _count;

        internal int Count => Volatile.Read(ref _count);

        internal void Reset() => Volatile.Write(ref _count, 0);

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            Observe(command);
            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            Observe(command);
            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<object> result,
            CancellationToken cancellationToken = default
        )
        {
            Observe(command);
            return ValueTask.FromResult(result);
        }

        private void Observe(
            DbCommand command
        )
        {
            if (command.CommandText.Contains("\"Host_ScimUsers\"", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref _count);
            }
        }
    }

    private sealed class Subject : IScimMeResolver
    {
        internal string? ResourceId { get; set; }

        public ValueTask<ScimMeBinding?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimProvisioningOperation operation,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimMeBinding?>(
            new ScimMeBinding(
                ScimProviderTestPolicy.TenantId,
                ScimProviderTestPolicy.SourceId,
                ScimIdentityResourceTypes.User,
                ResourceId));
    }
}
