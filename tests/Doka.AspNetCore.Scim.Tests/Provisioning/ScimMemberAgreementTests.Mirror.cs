using System.IO;
using Doka.AspNetCore.Scim.Tests.Hosting;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimMemberAgreementTests
{
    private const string WorkWithMember = """
        ,"emails":[{"value":"ada@work.example","type":"work","ExternalMail":"ada@partner.example"}]
        """;

    [Fact]
    public async Task Put_EchoedTargetWithAChangedMember_IsRejectedWithoutMirroring()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            new AgreementAuthority(),
            new ScimProviderTestPolicy(),
            cancellationToken);

        var id = Id(await host.CreateUserAsync("ada", cancellationToken, WorkWithMember.Trim()));
        var read = await host.ReadAsync(HttpMethod.Get, "/Users/" + id, HttpStatusCode.OK, cancellationToken);

        // Act
        var (status, body) = await host.AnswerAsync(
            HttpMethod.Put,
            "/Users/" + id,
            cancellationToken,
            WithWorkMember(read, "ada@new.example"));

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("invalidValue", ScimType(body));
    }

    [Fact]
    public async Task Put_EchoedReadRepresentationWithAChangedMember_ChangesTheMemberWhenMirrored()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var mirror = await MirrorHost.StartAsync(cancellationToken);
        var id = Id(await mirror.Host.CreateUserAsync("ada", cancellationToken, WorkWithMember.Trim()));
        var read = await mirror.Host.ReadAsync(HttpMethod.Get, "/Users/" + id, HttpStatusCode.OK, cancellationToken);

        // Act
        await mirror.Host.ReadAsync(
            HttpMethod.Put,
            "/Users/" + id,
            HttpStatusCode.OK,
            cancellationToken,
            WithWorkMember(read, "ada@new.example"));

        var after = await mirror.Host.ReadAsync(HttpMethod.Get, "/Users/" + id, HttpStatusCode.OK, cancellationToken);

        // Assert
        Assert.Equal(
            """[{"type":"work","value":"ada@work.example","ExternalMail":"ada@new.example"}]""",
            Canonical(after.GetProperty("emails")));
    }

    // WHY: A host may switch its contexts to queries without tracking; the store must still record the new carriers.
    [Fact]
    public async Task Put_ChangedMirroredMemberInANoTrackingHost_ChangesTheMember()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var mirror = await MirrorHost.StartAsync(
            cancellationToken,
            new ScimProviderTestPolicy { QueryTracking = QueryTrackingBehavior.NoTracking });

        var id = Id(await mirror.Host.CreateUserAsync("ada", cancellationToken, WorkWithMember.Trim()));
        var read = await mirror.Host.ReadAsync(HttpMethod.Get, "/Users/" + id, HttpStatusCode.OK, cancellationToken);

        // Act
        var (status, _) = await mirror.Host.AnswerAsync(
            HttpMethod.Put,
            "/Users/" + id,
            cancellationToken,
            WithWorkMember(read, "ada@new.example"));

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        var after = await mirror.Host.ReadAsync(HttpMethod.Get, "/Users/" + id, HttpStatusCode.OK, cancellationToken);
        Assert.Equal(
            """[{"type":"work","value":"ada@work.example","ExternalMail":"ada@new.example"}]""",
            Canonical(after.GetProperty("emails")));
    }

    [Fact]
    public async Task Get_MirroringClient_SeesItsMemberWhereItSentIt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var mirror = await MirrorHost.StartAsync(cancellationToken);
        var id = Id(await mirror.Host.CreateUserAsync("ada", cancellationToken, WorkWithMember.Trim()));

        // Act
        var read = await mirror.Host.ReadAsync(HttpMethod.Get, "/Users/" + id, HttpStatusCode.OK, cancellationToken);

        // Assert
        Assert.Equal(
            """[{"type":"work","value":"ada@work.example","ExternalMail":"ada@partner.example"}]""",
            Canonical(read.GetProperty("emails")));
    }

    [Fact]
    public async Task Get_ClientWithoutTheAgreement_SeesTheStandardForm()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var mirror = await MirrorHost.StartAsync(cancellationToken);
        var id = Id(await mirror.Host.CreateUserAsync("ada", cancellationToken, WorkWithMember.Trim()));
        var mirrored = await mirror.Host.ReadAsync(
            HttpMethod.Get,
            "/Users/" + id,
            HttpStatusCode.OK,
            cancellationToken);

        mirror.Authority.Client = "other";

        // Act
        var read = await mirror.Host.ReadAsync(HttpMethod.Get, "/Users/" + id, HttpStatusCode.OK, cancellationToken);

        // Assert
        Assert.Equal([("work", "ada@work.example"), ("external", "ada@partner.example")], Emails(read));
        Assert.NotEqual(Version(mirrored), Version(read));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Put_UnchangedReadRepresentation_LeavesTheResourceAsItWas(
        bool carrierLost,
        bool otherValues
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var mirror = await MirrorHost.StartAsync(cancellationToken);
        var id = Id(await mirror.Host.CreateUserAsync("ada", cancellationToken, WorkWithMember.Trim()));
        if (carrierLost || otherValues)
        {
            mirror.Authority.Client = "other";
            await mirror.Host.ReadAsync(
                HttpMethod.Patch,
                "/Users/" + id,
                HttpStatusCode.OK,
                cancellationToken,
                carrierLost
                    ? Replace("emails[type eq \\\"work\\\"].value", "\"ada@office.example\"")
                    : Replace("emails[type eq \\\"external\\\"].display", "\"Partner\""));

            mirror.Authority.Client = "client";
        }

        var before = await mirror.Host.ReadAsync(HttpMethod.Get, "/Users/" + id, HttpStatusCode.OK, cancellationToken);

        // Act
        await mirror.Host.ReadAsync(
            HttpMethod.Put,
            "/Users/" + id,
            HttpStatusCode.OK,
            cancellationToken,
            WithoutMeta(before));

        var after = await mirror.Host.ReadAsync(HttpMethod.Get, "/Users/" + id, HttpStatusCode.OK, cancellationToken);
        mirror.Authority.Client = "other";
        var standard = await mirror.Host.ReadAsync(
            HttpMethod.Get,
            "/Users/" + id,
            HttpStatusCode.OK,
            cancellationToken);

        // Assert
        Assert.Equal(before.GetRawText(), after.GetRawText());
        Assert.Equal(
            otherValues
                ? "Partner"
                : null,
            standard
                .GetProperty("emails")
                .EnumerateArray()
                .Where(email => Text(email, "type") == "external")
                .Select(email => Text(email, "display"))
                .Single());
    }

    [Fact]
    public async Task Get_CarrierChangedByAnotherClient_ShowsTheMemberInAnElementOfItsOwn()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var mirror = await MirrorHost.StartAsync(cancellationToken);
        var id = Id(await mirror.Host.CreateUserAsync("ada", cancellationToken, WorkWithMember.Trim()));
        mirror.Authority.Client = "other";
        await mirror.Host.ReadAsync(
            HttpMethod.Patch,
            "/Users/" + id,
            HttpStatusCode.OK,
            cancellationToken,
            Replace("emails[type eq \\\"work\\\"].value", "\"ada@office.example\""));

        mirror.Authority.Client = "client";

        // Act
        var read = await mirror.Host.ReadAsync(HttpMethod.Get, "/Users/" + id, HttpStatusCode.OK, cancellationToken);

        // Assert
        Assert.Equal(
            """[{"type":"work","value":"ada@office.example"},{"ExternalMail":"ada@partner.example"}]""",
            Canonical(read.GetProperty("emails")));
    }

    [Fact]
    public async Task Patch_MemberAddedOnAContextWithoutTracking_StoresTheCarrier()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var mirror = await MirrorHost.StartAsync(
            cancellationToken,
            new ScimProviderTestPolicy { QueryTracking = QueryTrackingBehavior.NoTracking });

        var id = Id(await mirror.Host.CreateUserAsync("ada", cancellationToken, WorkWithMember.Trim()));
        await mirror.Host.ReadAsync(
            HttpMethod.Patch,
            "/Users/" + id,
            HttpStatusCode.OK,
            cancellationToken,
            Replace(
                "emails",
                """
                    [{"type":"home","value":"ada@home.example","ExternalMail":"ada@partner.example"}]
                    """.Trim()));

        // Act
        var read = await mirror.Host.ReadAsync(HttpMethod.Get, "/Users/" + id, HttpStatusCode.OK, cancellationToken);

        // Assert
        Assert.Equal(
            """[{"type":"home","value":"ada@home.example","ExternalMail":"ada@partner.example"}]""",
            Canonical(read.GetProperty("emails")));
    }

    [Theory]
    [InlineData(QueryTrackingBehavior.TrackAll)]
    [InlineData(QueryTrackingBehavior.NoTracking)]
    public async Task Put_MemberMovedToAnotherElement_ChangesTheVersionAndTheCarrier(
        QueryTrackingBehavior tracking
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var mirror = await MirrorHost.StartAsync(
            cancellationToken,
            new ScimProviderTestPolicy { QueryTracking = tracking });

        var id = Id(
            await mirror.Host.CreateUserAsync(
                "ada",
                cancellationToken,
                """
                    ,"emails":[{"value":"ada@work.example","type":"work","ExternalMail":"ada@partner.example"},
                    {"value":"ada@home.example","type":"home"}]
                    """.Trim()));

        var before = await mirror.Host.ReadAsync(HttpMethod.Get, "/Users/" + id, HttpStatusCode.OK, cancellationToken);

        // Act
        await mirror.Host.ReadAsync(
            HttpMethod.Put,
            "/Users/" + id,
            HttpStatusCode.OK,
            cancellationToken,
            $$"""
            {"schemas":["{{UserSchema}}"],"userName":"ada","emails":[{"value":"ada@work.example","type":"work"},
            {"value":"ada@home.example","type":"home","ExternalMail":"ada@partner.example"}]}
            """);

        var after = await mirror.Host.ReadAsync(HttpMethod.Get, "/Users/" + id, HttpStatusCode.OK, cancellationToken);

        // Assert
        Assert.NotEqual(Version(before), Version(after));
        Assert.Equal(
            """
                [{"type":"work","value":"ada@work.example"},
                {"type":"home","value":"ada@home.example","ExternalMail":"ada@partner.example"}]
                """.Replace("\n", string.Empty, StringComparison.Ordinal),
            Canonical(after.GetProperty("emails")));
    }

    [Fact]
    public async Task Put_PrimaryOnAVisibleElement_TakesItFromTheAgreedElement()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var mirror = await MirrorHost.StartAsync(cancellationToken);
        var id = Id(await mirror.Host.CreateUserAsync("ada", cancellationToken, WorkWithMember.Trim()));
        mirror.Authority.Client = "other";
        await mirror.Host.ReadAsync(
            HttpMethod.Patch,
            "/Users/" + id,
            HttpStatusCode.OK,
            cancellationToken,
            Replace("emails[type eq \\\"external\\\"].primary", "true"));

        mirror.Authority.Client = "client";

        // Act
        await mirror.Host.ReadAsync(
            HttpMethod.Put,
            "/Users/" + id,
            HttpStatusCode.OK,
            cancellationToken,
            $$"""
            {"schemas":["{{UserSchema}}"],"userName":"ada","emails":[{"value":"ada@work.example","type":"work",
            "primary":true,"ExternalMail":"ada@partner.example"}]}
            """);

        mirror.Authority.Client = "other";
        var standard = await mirror.Host.ReadAsync(
            HttpMethod.Get,
            "/Users/" + id,
            HttpStatusCode.OK,
            cancellationToken);

        // Assert
        Assert.Equal(
            ["work"],
            standard
                .GetProperty("emails")
                .EnumerateArray()
                .Where(email => email.TryGetProperty("primary", out var primary) && primary.GetBoolean())
                .Select(email => Text(email, "type"))
                .ToArray());
    }

    private static string WithWorkMember(
        JsonElement read,
        string member
    )
    {
        var body = Assert
            .IsType<JsonNode>(JsonNode.Parse(read.GetRawText()), exactMatch: false)
            .AsObject();

        body.Remove("meta");
        foreach (var email in Assert
            .IsType<JsonNode>(body["emails"], exactMatch: false)
            .AsArray())
        {
            if ((string?)Assert
                    .IsType<JsonNode>(email, exactMatch: false)["type"]
                == "work")
            {
                email["ExternalMail"] = member;
            }
        }

        return body.ToJsonString();
    }

    private static string WithoutMeta(
        JsonElement read
    )
    {
        var body = Assert
            .IsType<JsonNode>(JsonNode.Parse(read.GetRawText()), exactMatch: false)
            .AsObject();

        body.Remove("meta");

        return body.ToJsonString();
    }

    private static string Replace(
        string path,
        string value
    ) => $$"""{"schemas":["{{PatchSchema}}"],"Operations":[{"op":"replace","path":"{{path}}","value":{{value}} }]}""";

    private static string Canonical(
        JsonElement list
    ) => new JsonArray(
        list
            .EnumerateArray()
            .Select(item => (JsonNode)new JsonObject(
                item
                    .EnumerateObject()
                    .OrderBy(member => member.Name == "ExternalMail")
                    .ThenBy(member => member.Name, StringComparer.Ordinal)
                    .Select(member => KeyValuePair.Create(member.Name, JsonNode.Parse(member.Value.GetRawText())))))
            .ToArray()).ToJsonString();

    private static string? Version(
        JsonElement resource
    ) => resource
        .GetProperty("meta")
        .GetProperty("version")
        .GetString();

    private static ScimMemberAgreement MirrorAgreement() => new(
        ScimProviderTestPolicy.TenantId,
        ScimProviderTestPolicy.SourceId,
        "client",
        ScimIdentityResourceTypes.User,
        "mail-v1",
        new Dictionary<string, ScimMemberTarget>
        {
            ["emails.ExternalMail"] = ScimMemberTarget.Element(
                "emails",
                new Dictionary<string, string> { ["type"] = "external" }),
        }) { MirrorInResponses = true };

    private sealed class MirrorHost : IAsyncDisposable
    {
        private readonly DirectoryInfo _keys;
        private readonly ServiceProvider _protection;

        private MirrorHost(
            DirectoryInfo keys,
            ServiceProvider protection,
            AgreementAuthority authority,
            ScimProviderTestHost host
        )
        {
            _keys = keys;
            _protection = protection;
            Authority = authority;
            Host = host;
        }

        internal AgreementAuthority Authority { get; }
        internal ScimProviderTestHost Host { get; }

        public async ValueTask DisposeAsync()
        {
            await Host.DisposeAsync();
            await _protection.DisposeAsync();
            _keys.Delete(recursive: true);
        }

        // WHY: The carrier key is wrapped with Data Protection, which refuses an ephemeral provider.
        internal static async Task<MirrorHost> StartAsync(
            CancellationToken cancellationToken,
            ScimProviderTestPolicy? policy = null,
            params ScimMemberAgreement[] agreements
        )
        {
            var keys = Directory.CreateTempSubdirectory("scim-mirror-");
            var protection = new ServiceCollection()
                .AddDataProtection()
                .PersistKeysToFileSystem(keys)
                .Services
                .BuildServiceProvider();

            var authority = new AgreementAuthority();
            var mounted = policy ?? new ScimProviderTestPolicy();
            var effective = new ScimProviderTestPolicy
            {
                MountedTypes = mounted.MountedTypes,
                QueryTracking = mounted.QueryTracking,
                ConfigureServices = services =>
                {
                    services.AddSingleton<IScimClientAgreementAuthority>(authority);
                    services.AddSingleton(protection.GetRequiredService<IDataProtectionProvider>());
                    foreach (var agreement in agreements.Length == 0
                        ? [MirrorAgreement()]
                        : agreements)
                    {
                        services.AddSingleton(agreement);
                    }
                },
            };

            effective.ProvisionedTypes.UnionWith(mounted.ProvisionedTypes);

            return new MirrorHost(
                keys,
                protection,
                authority,
                await ScimProviderTestHost.StartAsync(effective, cancellationToken));
        }
    }
}
