using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

/// <summary>
///     A client without the agreement keeps the RFC behavior for the requests the agreement changes: its PUT replaces
///     the agreed element, its PATCH of a missing element answers <c>noTarget</c>, and the member stays an undefined
///     path for it.
/// </summary>
public sealed partial class ScimMemberAgreementTests
{
    [Fact]
    public async Task Put_ClientWithoutTheAgreement_ReplacesTheHiddenElement()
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
        await mirror.Host.ReadAsync(
            HttpMethod.Patch,
            "/Users/" + id,
            HttpStatusCode.OK,
            cancellationToken,
            Replace("emails[type eq \\\"external\\\"].display", "\"Partner\""));

        // Act
        await mirror.Host.ReadAsync(
            HttpMethod.Put,
            "/Users/" + id,
            HttpStatusCode.OK,
            cancellationToken,
            WithoutMeta(mirrored));

        var after = await mirror.Host.ReadAsync(HttpMethod.Get, "/Users/" + id, HttpStatusCode.OK, cancellationToken);

        // Assert
        Assert.Equal("""[{"type":"work","value":"ada@work.example"}]""", Canonical(after.GetProperty("emails")));
    }

    [Fact]
    public async Task Patch_ClientWithoutTheAgreementOnAUserWithoutTheElement_Returns400NoTarget()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var authority = new AgreementAuthority();
        await using var host = await StartAsync(authority, new ScimProviderTestPolicy(), cancellationToken);
        var id = Id(
            await host.CreateUserAsync(
                "ada",
                cancellationToken,
                ""","emails":[{"value":"ada@work.example","type":"work"}]"""));

        authority.Client = "other";

        // Act
        var (status, body) = await host.AnswerAsync(
            HttpMethod.Patch,
            "/Users/" + id,
            cancellationToken,
            Replace("emails[type eq \\\"external\\\"].value", "\"ada@partner.example\""));

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("noTarget", ScimType(body));
        Assert.Equal(
            [("work", "ada@work.example")],
            Emails(await host.ReadAsync(HttpMethod.Get, "/Users/" + id, HttpStatusCode.OK, cancellationToken)));
    }

    [Fact]
    public async Task Patch_ClientWithoutTheAgreementThroughTheMember_Returns400InvalidPathAndCreatesNoElement()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var authority = new AgreementAuthority();
        await using var host = await StartAsync(authority, new ScimProviderTestPolicy(), cancellationToken);
        var id = Id(
            await host.CreateUserAsync(
                "ada",
                cancellationToken,
                ""","emails":[{"value":"ada@work.example","type":"work"}]"""));

        authority.Client = "other";

        // Act
        var (status, body) = await host.AnswerAsync(
            HttpMethod.Patch,
            "/Users/" + id,
            cancellationToken,
            Replace("emails[type eq \\\"work\\\"].ExternalMail", "\"ada@partner.example\""));

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("invalidPath", ScimType(body));
        Assert.Equal(
            [("work", "ada@work.example")],
            Emails(await host.ReadAsync(HttpMethod.Get, "/Users/" + id, HttpStatusCode.OK, cancellationToken)));
    }
}
