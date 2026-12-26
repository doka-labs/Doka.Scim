using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Rest;

/// <summary>Starts the provider with a REST channel below <c>/scim/v2/hr</c> and sends records to it.</summary>
internal sealed class ScimRestTestHost : IAsyncDisposable
{
    /// <summary>The REST channel of the tenant, which every request of the REST client runs as.</summary>
    internal const string RestChannel = "hr-rest";

    private const string Prefix = "hr";

    /// <summary>The caller of the REST requests; SCIM requests run as another caller of the same tenant.</summary>
    private const string RestClient = "rest-client";

    private const string EnterpriseSchema = "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User";
    private readonly ScimProviderTestHost _host;

    private ScimRestTestHost(
        ScimProviderTestHost host
    )
    {
        _host = host;
    }

    internal ScimProviderTestHost Scim => _host;

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    /// <summary>Starts a host whose users are keyed by their personnel number in <c>externalId</c>.</summary>
    internal static async Task<ScimRestTestHost> StartAsync(
        CancellationToken cancellationToken,
        ScimProviderTestPolicy? policy = null,
        ScimRestChannelOptions? channel = null
    )
    {
        var options = channel ?? Channel();
        var host = await ScimProviderTestHost.StartAsync(
            WithRestChannel(policy ?? new ScimProviderTestPolicy()),
            cancellationToken,
            group => group.MapScimRest(options));

        return new ScimRestTestHost(host);
    }

    /// <summary>
    ///     Declares the REST channel of the tenant unless the policy declares it, and runs the REST client as that
    ///     channel; a REST request may only run as a REST channel.
    /// </summary>
    private static ScimProviderTestPolicy WithRestChannel(
        ScimProviderTestPolicy policy
    )
    {
        var extra = policy.ExtraChannels;
        policy.ExtraChannels = catalog =>
        {
            var channels = (extra?.Invoke(catalog) ?? []).ToList();
            if (channels.All(item => item.Id != RestChannel))
            {
                channels.Add(
                    new ScimChannel(
                        RestChannel,
                        ScimChannelKind.Rest,
                        ScimTestChannels.All,
                        [],
                        catalog
                            .ResourceTypes
                            .Select(ScimTestChannels.Full)
                            .ToList())
                    {
                        TenantId = ScimProviderTestPolicy.TenantId,
                    });
            }

            return channels;
        };

        var channelOf = policy.ChannelOf;
        policy.ChannelOf = caller => caller.Identity?.Name == RestClient
            ? RestChannel
            : channelOf?.Invoke(caller)
            ?? policy.ConnectionOf(caller)
                .TenantId;

        return policy;
    }

    /// <summary>The channel of the tests: users by personnel number, groups by code with member numbers.</summary>
    internal static ScimRestChannelOptions Channel(
        ScimFilterPath? userKey = null
    ) => new(
        Prefix,
        new ScimRestResource(
            new ScimImportMap(
                ScimIdentityResourceTypes.User,
                [
                    Field(["personnelNumber"], null, "externalId"),
                    Field(["login"], null, "userName"),
                    Field(["name", "first"], null, "name", "givenName"),
                    Field(["name", "last"], null, "name", "familyName"),
                    Field(["display"], null, "displayName"),
                    Field(["department"], EnterpriseSchema, "department"),
                ]),
            ["personnelNumber"],
            userKey ?? new ScimFilterPath(null, "externalId", null)),
        new ScimRestResource(
            new ScimImportMap(
                ScimIdentityResourceTypes.Group,
                [Field(["code"], null, "externalId"), Field(["title"], null, "displayName")]),
            ["code"],
            new ScimFilterPath(null, "externalId", null),
            ["members"]));

    private static ScimImportField Field(
        string[] source,
        string? schema,
        string attribute,
        string? child = null
    ) => new(source, new ScimFilterPath(schema, attribute, child));

    /// <summary>
    ///     Sends a request whose body is the given bytes, in no particular encoding, and returns its status.
    /// </summary>
    internal async Task<HttpStatusCode> SendBytesAsync(
        HttpMethod method,
        string path,
        byte[] body,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(
            method,
            new Uri(ScimProviderTestHost.BasePath + "/" + Prefix + path, UriKind.Relative));

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", RestClient);
        request.Content = new ByteArrayContent(body);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/merge-patch+json");
        using var response = await _host.Client.SendAsync(request, cancellationToken);

        return response.StatusCode;
    }

    /// <summary>Sends a request without a body whose method token reaches the channel exactly as given.</summary>
    internal Task<(HttpStatusCode Status, JsonElement Body)> SendRawAsync(
        string method,
        string path,
        CancellationToken cancellationToken
    ) => ScimRawExchange.SendAsync(
        _host.Address,
        method,
        ScimProviderTestHost.BasePath + "/" + Prefix + path,
        RestClient,
        cancellationToken);

    /// <summary>Sends a request to the REST channel and returns its status, headers and body.</summary>
    internal async Task<ScimRestAnswer> SendAsync(
        HttpMethod method,
        string path,
        CancellationToken cancellationToken,
        string? json = null,
        string? contentType = null,
        string? idempotencyKey = null,
        bool authenticated = true,
        string? ifMatch = null,
        string? ifNoneMatch = null,
        IReadOnlyDictionary<string, string>? headers = null
    )
    {
        using var request = new HttpRequestMessage(
            method,
            new Uri(ScimProviderTestHost.BasePath + "/" + Prefix + path, UriKind.Relative));

        if (authenticated)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", RestClient);
        }

        if (idempotencyKey is not null)
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
        }

        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        if (ifNoneMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-None-Match", ifNoneMatch);
        }

        if (json is not null)
        {
            request.Content = new StringContent(json, Encoding.UTF8);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue(
                contentType
                ?? (method == HttpMethod.Patch
                    ? "application/merge-patch+json"
                    : "application/json"));
        }

        foreach (var (name, value) in headers ?? new Dictionary<string, string>())
        {
            if (!request.Headers.TryAddWithoutValidation(name, value))
            {
                request.Content?.Headers.TryAddWithoutValidation(name, value);
            }
        }

        using var response = await _host.Client.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var fields = response
            .Headers
            .Concat(response.Content.Headers)
            .ToDictionary(
                header => header.Key,
                header => string.Join(", ", header.Value),
                StringComparer.OrdinalIgnoreCase);

        return new ScimRestAnswer(
            response.StatusCode,
            response.Content.Headers.ContentType?.MediaType,
            response.Headers.Location?.OriginalString,
            response.Headers.ETag?.ToString(),
            fields,
            body.Length == 0
                ? default
                : JsonDocument
                    .Parse(body)
                    .RootElement
                    .Clone(),
            body);
    }

    /// <summary>Creates a SCIM user with the enterprise extension through SCIM and returns its id.</summary>
    internal async Task<string> CreateScimUserAsync(
        string userName,
        CancellationToken cancellationToken,
        string additionalMembers = ""
    )
    {
        var user = await _host.ReadAsync(
            HttpMethod.Post,
            "/Users",
            HttpStatusCode.Created,
            cancellationToken,
            $$"""
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User","{{EnterpriseSchema}}"],
            "userName":"{{userName}}"{{additionalMembers}}}
            """);

        return user
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The user has no id.");
    }

    /// <summary>Counts the SCIM users through a SCIM search.</summary>
    internal async Task<int> CountScimUsersAsync(
        CancellationToken cancellationToken
    )
    {
        var page = await _host.ReadAsync(HttpMethod.Get, "/Users", HttpStatusCode.OK, cancellationToken);

        return page
            .GetProperty("totalResults")
            .GetInt32();
    }

    /// <summary>Reads a SCIM resource through the SCIM endpoint.</summary>
    internal Task<JsonElement> ReadScimAsync(
        string path,
        CancellationToken cancellationToken
    ) => _host.ReadAsync(HttpMethod.Get, path, HttpStatusCode.OK, cancellationToken);
}

/// <summary>The status, media type, location, header fields and body of a REST answer.</summary>
internal sealed record ScimRestAnswer(
    HttpStatusCode Status,
    string? MediaType,
    string? Location,
    string? EntityTag,
    IReadOnlyDictionary<string, string> Headers,
    JsonElement Body,
    string Text
);
