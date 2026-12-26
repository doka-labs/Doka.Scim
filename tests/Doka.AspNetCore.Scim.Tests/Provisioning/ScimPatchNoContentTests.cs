using Doka.AspNetCore.Scim.Tests.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed class ScimPatchNoContentTests
{
    private const int LargeGroup = 300;

    [Theory]
    [InlineData(HttpProtocols.Http1)]
    [InlineData(HttpProtocols.Http2)]
    public async Task PatchUser_HostPrefersNoContent_Answers204WithoutBodyLengthOrTrailers(
        HttpProtocols protocol
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            PreferNoContentForPatch = true,
            Protocols = protocol,
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var path = "/Users/" + (await host.CreateUserAsync("subject", cancellationToken)).Id();

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Patch,
            path,
            cancellationToken,
            Replace("displayName", "\"Changed\""));

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(cancellationToken));
        Assert.False(response.Content.Headers.NonValidated.Contains("Content-Length"));
        Assert.Empty(response.TrailingHeaders);
        using var read = await host.SendAsync(HttpMethod.Get, path, cancellationToken);
        Assert.NotNull(response.Headers.ETag);
        Assert.Equal(read.Headers.ETag, response.Headers.ETag);
    }

    [Fact]
    public async Task PatchGroup_ManyMembersUnderADeliveryProfile_Answers204WithTheTagOfTheStoredGroup()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            PreferNoContentForPatch = true,

            // WHY: The case checks the tag of a large answer. On a busy machine the write may need longer than the
            // default operation time.
            ConfigureServices =
                services => services.AddSingleton(new ScimOperationBudgetOptions { Write = TimeSpan.FromMinutes(5) }),
            DeliveryProfile = new ScimDeliveryProfile(
                ScimProviderTestPolicy.TenantId,
                ScimProviderTestPolicy.SourceId,
                "directory",
                "groups",
                1,
                ScimIdentityResourceTypes.Group,
                [new ScimFilterPath(null, "displayName", null)]),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var members = new List<string>();
        for (var index = 0; index < LargeGroup; index++)
        {
            var user = await host.CreateUserAsync(
                "member" + index.ToString("D3", CultureInfo.InvariantCulture),
                cancellationToken);

            members.Add($$"""{"value":"{{user.Id()}}"}""");
        }

        var group = await host.ReadAsync(
            HttpMethod.Post,
            "/Groups",
            HttpStatusCode.Created,
            cancellationToken,
            $$"""{"schemas":["{{ScimTestExchange.GroupSchema}}"],"displayName":"team"}""");

        var path = "/Groups/" + group.Id();

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Patch,
            path,
            cancellationToken,
            Replace("members", "[" + string.Join(',', members) + "]"));

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(cancellationToken));
        using var read = await host.SendAsync(HttpMethod.Get, path, cancellationToken);
        var stored = await read.ReadJsonAsync(cancellationToken);
        Assert.Equal(
            LargeGroup,
            stored
                .GetProperty("members")
                .GetArrayLength());

        Assert.NotNull(response.Headers.ETag);
        Assert.Equal(read.Headers.ETag, response.Headers.ETag);
    }

    [Fact]
    public async Task PatchUser_ChangeCommittedBeforeTheAnswerIsWritten_Answers204WithItsOwnTag()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var commit = new CommitHook();
        var policy = new ScimProviderTestPolicy
        {
            PreferNoContentForPatch = true,
            Interceptors = [commit],
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var path = "/Users/" + (await host.CreateUserAsync("subject", cancellationToken)).Id();
        string? own = null;
        string? later = null;
        commit.AfterNextCommit = async () =>
        {
            // ReSharper disable once AccessToDisposedClosure
            using var read = await host.SendAsync(HttpMethod.Get, path, cancellationToken);
            own = read.Headers.ETag?.ToString();

            // ReSharper disable once AccessToDisposedClosure
            using var change = await host.SendAsync(
                HttpMethod.Patch,
                path,
                cancellationToken,
                Replace("title", "\"Later\""));

            later = change.Headers.ETag?.ToString();
        };

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Patch,
            path,
            cancellationToken,
            Replace("displayName", "\"Changed\""));

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.NotNull(own);
        Assert.Equal(own, response.Headers.ETag?.ToString());
        Assert.NotEqual(later, own);
    }

    private static string Replace(
        string path,
        string value
    ) => $$"""{"schemas":["{{ScimTestExchange.PatchSchema}}"],"Operations":["""
        + $$"""{"op":"replace","path":"{{path}}","value":{{value}}}]}""";

    private sealed class CommitHook : DbTransactionInterceptor
    {
        internal Func<Task>? AfterNextCommit { get; set; }

        public override async Task TransactionCommittedAsync(
            DbTransaction transaction,
            TransactionEndEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            var action = AfterNextCommit;
            AfterNextCommit = null;
            if (action is not null)
            {
                await action();
            }
        }
    }
}
