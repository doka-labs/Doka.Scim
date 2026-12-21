using Doka.AspNetCore.Scim.Tests.Hosting;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimWriteConfirmationHttpTests
{
    private static ScimProviderTestPolicy Policy(
        ScimLogicalWriteIdentity? identity,
        IDataProtectionProvider? keys = null,
        bool clock = true
    ) => new()
    {
        LogicalWrite = identity,
        RepresentationLastModified = clock
            ? (resource, _) => s_created.AddHours(resource.Revision - 1)
            : null,
        DeliveryProfile = new ScimDeliveryProfile(
            ScimProviderTestPolicy.TenantId,
            ScimProviderTestPolicy.SourceId,
            "downstream",
            "identity",
            1,
            ScimIdentityResourceTypes.User,
            [new ScimFilterPath(null, "userName", null), new ScimFilterPath(null, "displayName", null)]),
        ConfigureServices = keys is null
            ? null
            : services => services.AddSingleton(keys),
    };

    private static ScimLogicalWriteIdentity? Identity(
        string kind = "bound"
    ) => kind switch
    {
        "absent" => null,
        "bound" => new ScimLogicalWriteIdentity("operation", "incarnation", "revision"),
        "other-operation" => new ScimLogicalWriteIdentity("other", "incarnation", "revision"),
        "blank-operation" => new ScimLogicalWriteIdentity(" ", "incarnation", "revision"),
        "blank-incarnation" => new ScimLogicalWriteIdentity("operation", "", "revision"),
        "blank-revision" => new ScimLogicalWriteIdentity("operation", "incarnation", "\t"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static (string Name, string Value) Condition(
        string header,
        string version
    ) => header == IfMatch
        ? (IfMatch, version)
        : (IfUnmodifiedSince, CreatedAt);

    private static async Task<(string Id, string Version)> CreateAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    )
    {
        var user = await host.CreateUserAsync("subject", cancellationToken);
        return (Assert.IsType<string>(Text(user, "id"), exactMatch: false), Version(user));
    }

    private static async Task ArrangeCommitAsync(
        ScimProviderTestHost host,
        string method,
        string id,
        (string Name, string Value) condition,
        CancellationToken cancellationToken
    )
    {
        using var response = await SendAsync(host, method, id, condition, cancellationToken);
        if (response.StatusCode != HttpStatusCode.OK)
        {
            throw new InvalidOperationException("The arranged " + method + " returned " + response.StatusCode + ".");
        }
    }

    private static async Task<(int Journal, int Outbox)> CountsAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    ) => (await host.CountAsync<ScimJournalEntry>(cancellationToken),
        await host.CountAsync<ScimDeliveryMessage>(cancellationToken));

    private static async Task<HttpResponseMessage> SendAsync(
        ScimProviderTestHost host,
        string method,
        string id,
        (string Name, string Value) condition,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(
            new HttpMethod(method),
            new Uri(ScimProviderTestHost.BasePath + "/Users/" + id, UriKind.Relative));

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "client");
        request.Headers.TryAddWithoutValidation(condition.Name, condition.Value);
        if (method != "DELETE")
        {
            request.Content = new StringContent(
                method == "PUT"
                    ? Replacement
                    : Patch,
                Encoding.UTF8,
                "application/scim+json");
        }

        return await host.Client.SendAsync(request, cancellationToken);
    }

    private static void AssertError(
        JsonElement error,
        string status,
        string detail
    )
    {
        Assert.Equal(
            ScimProviderTestHost.ErrorSchema,
            Assert
                .Single(
                    error
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal(status, Text(error, "status"));
        Assert.False(error.TryGetProperty("scimType", out _));
        Assert.Equal(detail, Text(error, "detail"));
    }

    private static string Version(
        JsonElement resource
    ) => Assert.IsType<string>(Text(resource.GetProperty("meta"), "version"), exactMatch: false);

    private static string? Text(
        JsonElement element,
        string name
    ) => element.TryGetProperty(name, out var value)
        ? value.GetString()
        : null;
}
