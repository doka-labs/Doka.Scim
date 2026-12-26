using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

/// <summary>A device the caller holds no grant for, created by another client of the same inventory.</summary>
public sealed class ScimHiddenResourceTests
{
    private const string Device = """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:Device"],"active":true}""";

    private const string Patch = $$"""{"schemas":["{{ScimTestExchange.PatchSchema}}"],"Operations":["""
        + """{"op":"replace","path":"active","value":false}]}""";

    [Theory]
    [InlineData("GET", "none")]
    [InlineData("PUT", "none")]
    [InlineData("PUT", "current")]
    [InlineData("PUT", "stale")]
    [InlineData("PATCH", "none")]
    [InlineData("PATCH", "current")]
    [InlineData("PATCH", "stale")]
    [InlineData("DELETE", "none")]
    [InlineData("DELETE", "current")]
    [InlineData("DELETE", "stale")]
    public async Task Send_HiddenDevice_AnswersLikeAnUnknownId(
        string method,
        string condition
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await Lab.StartAsync(false, cancellationToken);

        // Act
        var hidden = await lab.SendAsync(method, lab.HiddenPath, condition, cancellationToken);
        var unknown = await lab.SendAsync(method, "/Devices/unknown", condition, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, hidden.Status);
        Assert.Equal(unknown, hidden);
        Assert.Equal(lab.Before, await lab.ReadAsOwnerAsync(cancellationToken));
    }

    [Theory]
    [InlineData("GET", "none")]
    [InlineData("PUT", "none")]
    [InlineData("PUT", "stale")]
    [InlineData("PATCH", "none")]
    [InlineData("PATCH", "stale")]
    [InlineData("DELETE", "none")]
    [InlineData("DELETE", "stale")]
    public async Task Send_HiddenDeviceUnderDisclosedDenial_Returns403WithoutScimTypeOrEffect(
        string method,
        string condition
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await Lab.StartAsync(true, cancellationToken);

        // Act
        var hidden = await lab.SendAsync(method, lab.HiddenPath, condition, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, hidden.Status);
        using var error = JsonDocument.Parse(hidden.Body);
        ScimTestExchange.AssertError(error.RootElement, "403", null, "Resource access denied.");
        Assert.DoesNotContain("ETag", hidden.Headers, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(lab.Before, await lab.ReadAsOwnerAsync(cancellationToken));
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task Send_UnknownDeviceUnderDisclosedDenial_Returns404(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var lab = await Lab.StartAsync(true, cancellationToken);

        // Act
        var unknown = await lab.SendAsync(method, "/Devices/unknown", "none", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, unknown.Status);
    }

    private sealed record Answer(
        HttpStatusCode Status,
        string Headers,
        string Body
    );

    private sealed class Lab : IAsyncDisposable
    {
        private readonly Caller _caller;
        private readonly string _etag;
        private readonly ScimProviderTestHost _host;

        private Lab(
            ScimProviderTestHost host,
            Caller caller,
            string path,
            string etag,
            string before
        )
        {
            _host = host;
            _caller = caller;
            HiddenPath = path;
            _etag = etag;
            Before = before;
        }

        internal string Before { get; }

        internal string HiddenPath { get; }

        public ValueTask DisposeAsync() => _host.DisposeAsync();

        internal static async Task<Lab> StartAsync(
            bool disclose,
            CancellationToken cancellationToken
        )
        {
            var caller = new Caller { Name = "owner" };
            var policy = new ScimProviderTestPolicy
            {
                MountedTypes = [ScimDeviceResourceTypes.Device],
                DiscloseObjectDenial = disclose,
                Connection = _ => (ScimProviderTestPolicy.TenantId, ScimProviderTestPolicy.SourceId, caller.Name),
            };

            policy.ProvisionedTypes.Add("Device");
            var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
            var created = await host.ReadAsync(
                HttpMethod.Post,
                "/Devices",
                HttpStatusCode.Created,
                cancellationToken,
                Device);

            caller.Name = "peer";

            return new Lab(host, caller, "/Devices/" + created.Id(), created.Version(), created.GetRawText());
        }

        internal async Task<Answer> SendAsync(
            string method,
            string path,
            string condition,
            CancellationToken cancellationToken
        )
        {
            using var response = await _host.ExchangeAsync(
                new HttpMethod(method),
                path,
                cancellationToken,
                method switch
                {
                    "PUT" => Device,
                    "PATCH" => Patch,
                    _ => null,
                },
                ifMatch: condition switch
                {
                    "current" => _etag,
                    "stale" => "\"stale\"",
                    _ => null,
                });

            var headers = response
                .Headers
                .Concat(response.Content.Headers)
                .Where(header => header.Key != "Date")
                .Select(header => header.Key + ": " + string.Join(", ", header.Value))
                .Order(StringComparer.Ordinal)
                .ToArray();

            return new Answer(
                response.StatusCode,
                string.Join('\n', headers),
                await response.Content.ReadAsStringAsync(cancellationToken));
        }

        internal async Task<string> ReadAsOwnerAsync(
            CancellationToken cancellationToken
        )
        {
            _caller.Name = "owner";

            return (await _host.ReadAsync(HttpMethod.Get, HiddenPath, HttpStatusCode.OK, cancellationToken))
                .GetRawText();
        }
    }

    private sealed class Caller
    {
        internal required string Name { get; set; }
    }
}
