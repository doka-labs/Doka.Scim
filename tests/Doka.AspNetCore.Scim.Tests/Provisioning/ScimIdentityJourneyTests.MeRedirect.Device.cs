namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string AliasUserBody = """{"schemas":"""
        + """["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alias-one"}""";

    [Theory]
    [InlineData("GET")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task SendToMe_DeviceGrantWithoutThisMethod_Returns404WithoutRedirect(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var device = await DelegatedDevice.CreateAsync(this, cancellationToken);
        using var request = new HttpRequestMessage(new HttpMethod(method), "Me");

        // Act
        using var result = await device.Client.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, result.StatusCode);
        Assert.Null(result.Headers.Location);
    }

    [Fact]
    public async Task PatchMe_DeviceGrantForPatchOnly_RedirectsToTheDeviceWithoutDemandingRead()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var device = await DelegatedDevice.CreateAsync(this, cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Patch, "Me");

        // Act
        using var result = await device.Client.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.PermanentRedirect, result.StatusCode);
        Assert.EndsWith(
            "/Devices/" + device.Id,
            Assert.IsType<Uri>(result.Headers.Location, exactMatch: false)
                .AbsoluteUri,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task DeleteMe_DeviceGrantForDelete_RedirectsToTheDevice()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var device = await DelegatedDevice.CreateAsync(this, cancellationToken);
        await device.GrantAsync(ScimDeviceDelegatedOperations.Delete, cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Delete, "Me");

        // Act
        using var result = await device.Client.SendAsync(request, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.PermanentRedirect, result.StatusCode);
        Assert.EndsWith("/Devices/" + device.Id, result.Headers.Location?.AbsoluteUri, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PatchMe_DeviceGrantWithoutRedirect_AnswersAtTheDeviceLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var device = await DelegatedDevice.CreateAsync(this, cancellationToken);
        device.Binding.Redirect = false;
        using var malformed = new StringContent("{", Encoding.UTF8, "application/scim+json");

        // Act
        using var allowed = await device.Client.PatchAsync("Me", malformed, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, allowed.StatusCode);
        Assert.EndsWith(
            "/Devices/" + device.Id,
            Assert.IsType<Uri>(allowed.Headers.Location, exactMatch: false)
                .AbsoluteUri,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task PatchMe_DeviceGrantWithdrawn_AnswersWithoutTheDeviceLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var device = await DelegatedDevice.CreateAsync(this, cancellationToken);
        await device.WithdrawAsync(cancellationToken);
        device.Binding.Redirect = false;
        using var malformed = new StringContent("{", Encoding.UTF8, "application/scim+json");

        // Act
        using var refused = await device.Client.PatchAsync("Me", malformed, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Null(refused.Headers.Location);
    }

    [Fact]
    public async Task PatchMe_DeviceGrantWithdrawnWhileRedirecting_Returns404WithoutRedirect()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var device = await DelegatedDevice.CreateAsync(this, cancellationToken);
        await device.WithdrawAsync(cancellationToken);

        // Act
        using var revoked = await device.Client.PatchAsync("Me", null, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, revoked.StatusCode);
        Assert.Null(revoked.Headers.Location);
    }

    [Fact]
    public async Task PostMe_BoundSubjectThatRedirects_Returns404WithoutLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await CreateRedirectingAliasClientAsync(cancellationToken);

        // Act
        using var boundPost = await client.PostAsync(
            "Me",
            new StringContent(AliasUserBody, Encoding.UTF8, "application/scim+json"),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, boundPost.StatusCode);
        Assert.Null(boundPost.Headers.Location);
    }

    [Fact]
    public async Task GetMe_TargetUnboundDuringResolution_Returns404WithoutLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await CreateRedirectingAliasClientAsync(cancellationToken);
        var binding = App.Services.GetRequiredService<SubjectBinding>();
        binding.AfterResolve = () => binding.Id = null;

        // Act
        using var rebound = await client.GetAsync("Me", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, rebound.StatusCode);
        Assert.Null(rebound.Headers.Location);
    }

    [Fact]
    public async Task PostMe_SubjectUnboundAfterResolution_Returns404WithoutInventingADestination()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await CreateRedirectingAliasClientAsync(cancellationToken);
        var binding = App.Services.GetRequiredService<SubjectBinding>();
        binding.AfterResolve = () => binding.Id = null;
        using var rebound = await client.GetAsync("Me", cancellationToken);

        // Act
        using var unbound = await client.PostAsync(
            "Me",
            new StringContent(AliasUserBody, Encoding.UTF8, "application/scim+json"),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, unbound.StatusCode);
        Assert.Null(unbound.Headers.Location);
    }

    private async Task<HttpClient> CreateRedirectingAliasClientAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(HttpMethod.Post, "Users", "source-a", AliasUserBody, cancellationToken);
        using var resource = await ReadAsync(created, cancellationToken);
        var binding = App.Services.GetRequiredService<SubjectBinding>();
        binding.Id = resource
            .RootElement
            .GetProperty("id")
            .GetString();

        binding.Redirect = true;
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };

        client.BaseAddress = Client.BaseAddress;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "source-a");

        return client;
    }

    // WHY: The device grants the caller only the delegated PATCH operation, so the alias may redirect PATCH while
    // every other method must fail without disclosing the device location.
    private sealed class DelegatedDevice : IAsyncDisposable
    {
        private readonly ScimDeviceAdministration<HostContext> _administration;
        private readonly AsyncServiceScope _lifetime;
        private readonly ScimProvisioningScope _owner = new("a", "a", "creator");
        private readonly ServiceProvider _permissions;
        private long _revision;

        private DelegatedDevice(
            ScimIdentityJourneyTests journey,
            AsyncServiceScope lifetime
        )
        {
            _lifetime = lifetime;
            _permissions = new ServiceCollection()
                .AddSingleton<IScimDeviceGrantAuthority, RedirectGrantAuthority>()
                .BuildServiceProvider();

            _administration = new ScimDeviceAdministration<HostContext>(
                lifetime.ServiceProvider.GetRequiredService<EfScimStore<HostContext>>(),
                _permissions);

            Binding = journey.App.Services.GetRequiredService<SubjectBinding>();
            Client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
            {
                Timeout = Timeout.InfiniteTimeSpan,
            };

            Client.BaseAddress = new Uri(journey.App.Urls.Single() + "/cache-proof/");
            Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "source-a");
        }

        internal SubjectBinding Binding { get; }
        internal HttpClient Client { get; }
        internal string Id { get; private set; } = "";

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _permissions.DisposeAsync();
            await _lifetime.DisposeAsync();
        }

        internal static async Task<DelegatedDevice> CreateAsync(
            ScimIdentityJourneyTests journey,
            CancellationToken cancellationToken
        )
        {
            var device = new DelegatedDevice(journey, journey.App.Services.CreateAsyncScope());
            var type = ScimDeviceResourceTypes.Device;
            var input = ScimResourceInputValidator.Parse(
                JsonSerializer.SerializeToUtf8Bytes(
                    new
                    {
                        schemas = new[] { type.BaseSchema.Id },
                        active = true,
                    }),
                type);

            var created = await device
                ._lifetime
                .ServiceProvider
                .GetRequiredService<EfScimStore<HostContext>>()
                .CreateAsync(device._owner, type, input, cancellationToken);

            device.Id = Assert.IsType<string>(
                created
                    .Resource
                    .GetProperty("id")
                    .GetString(),
                exactMatch: false);

            device.Binding.Id = device.Id;
            device.Binding.Type = type;
            device.Binding.Redirect = true;
            device._revision = await device._administration.ChangeAsync(
                device._owner,
                type,
                device.Id,
                "source-a",
                ScimDeviceDelegatedOperations.Patch,
                false,
                0,
                "test",
                "1",
                cancellationToken);

            return device;
        }

        internal Task<long> WithdrawAsync(
            CancellationToken cancellationToken
        ) => _administration.ChangeAsync(
            _owner,
            ScimDeviceResourceTypes.Device,
            Id,
            "source-a",
            ScimDeviceDelegatedOperations.None,
            false,
            _revision,
            "withdrawn",
            "1",
            cancellationToken);

        /// <summary>Replaces the caller's delegated rights with the given ones.</summary>
        internal async Task GrantAsync(
            ScimDeviceDelegatedOperations rights,
            CancellationToken cancellationToken
        ) => _revision = await _administration.ChangeAsync(
            _owner,
            ScimDeviceResourceTypes.Device,
            Id,
            "source-a",
            rights,
            false,
            _revision,
            "granted",
            "1",
            cancellationToken);
    }
}
