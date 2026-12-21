using Microsoft.IdentityModel.JsonWebTokens;

namespace Doka.AspNetCore.Scim.Tests.Scenarios;

public sealed partial class ScimCrossDomainJourneyTests
{
    [Fact]
    public async Task OnAccessAsync_AssertionForAnotherAudienceBeforeTheFirstAccess_IsRefusedWithoutCreatingAUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var target = await StartPeerAsync(cancellationToken);
        using var service = new RegionalService(target);

        // Act
        var accepted = await service.OnAccessAsync(service.Issue("another-service", "Rejected"), cancellationToken);
        var stored = await target.StoredUsersAsync(cancellationToken);

        // Assert
        Assert.False(accepted);
        Assert.Equal(0, stored);
    }

    [Fact]
    public async Task OnAccessAsync_FirstAssertionForTheService_CreatesTheUserWithTheAssertedName()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var target = await StartPeerAsync(cancellationToken);
        using var service = new RegionalService(target);

        // Act
        var accepted = await service.OnAccessAsync(
            service.Issue("regional-service", "First access"),
            cancellationToken);

        var first = await ReadJsonAsync(
            target,
            "owner",
            Assert.IsType<string>(service.LinkedPath, exactMatch: false),
            cancellationToken);

        // Assert
        Assert.True(accepted);
        Assert.Equal(HttpStatusCode.Created, service.LastWriteStatus);
        Assert.IsType<string>(service.LinkedPath);
        Assert.Equal(
            "First access",
            Assert
                .IsType<JsonNode>(first["displayName"], exactMatch: false)
                .GetValue<string>());
    }

    [Fact]
    public async Task OnAccessAsync_AssertionForAnotherAudienceAfterTheFirstAccess_IsRefusedAndKeepsTheStoredName()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var target = await StartPeerAsync(cancellationToken);
        using var service = new RegionalService(target);
        await service.OnAccessAsync(service.Issue("regional-service", "First access"), cancellationToken);

        // Act
        var accepted = await service.OnAccessAsync(
            service.Issue("another-service", "Rejected change"),
            cancellationToken);

        var preserved = await ReadJsonAsync(
            target,
            "owner",
            Assert.IsType<string>(service.LinkedPath, exactMatch: false),
            cancellationToken);

        // Assert
        Assert.False(accepted);
        Assert.Equal(
            "First access",
            Assert
                .IsType<JsonNode>(preserved["displayName"], exactMatch: false)
                .GetValue<string>());
    }

    [Fact]
    public async Task OnAccessAsync_LaterAssertionForTheService_UpdatesTheLinkedUserInsteadOfCreatingAnother()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var target = await StartPeerAsync(cancellationToken);
        using var service = new RegionalService(target);
        await service.OnAccessAsync(service.Issue("regional-service", "First access"), cancellationToken);
        await service.OnAccessAsync(service.Issue("another-service", "Rejected change"), cancellationToken);

        // Act
        var accepted = await service.OnAccessAsync(
            service.Issue("regional-service", "Later access"),
            cancellationToken);

        var current = await ReadJsonAsync(
            target,
            "owner",
            Assert.IsType<string>(service.LinkedPath, exactMatch: false),
            cancellationToken);

        var stored = await target.StoredUsersAsync(cancellationToken);

        // Assert
        Assert.True(accepted);
        Assert.Equal(HttpStatusCode.OK, service.LastWriteStatus);
        Assert.Equal(
            "Later access",
            Assert
                .IsType<JsonNode>(current["displayName"], exactMatch: false)
                .GetValue<string>());

        Assert.Equal(1, stored);
    }

    private sealed class RegionalService : IDisposable
    {
        private static readonly DateTime s_now = new(
            2024,
            5,
            1,
            12,
            0,
            0,
            DateTimeKind.Utc);

        private readonly JsonWebTokenHandler _handler = new();
        private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        private readonly ECDsaSecurityKey _signingKey;
        private readonly ScimRegionalPeer _target;
        private readonly TokenValidationParameters _validation;

        internal RegionalService(
            ScimRegionalPeer target
        )
        {
            _target = target;
            _signingKey = new ECDsaSecurityKey(_key);
            _validation = new TokenValidationParameters
            {
                ValidIssuer = "https://issuer.example.test",
                ValidAudience = "regional-service",
                IssuerSigningKey = _signingKey,
                ValidateIssuerSigningKey = true,
                ValidAlgorithms = [SecurityAlgorithms.EcdsaSha256],

                // WHY: The assertions carry fixed instants, so their lifetime is checked against the same fixed
                // instant instead of the system clock.
                LifetimeValidator = (notBefore, expires, _, _) => notBefore <= s_now && s_now < expires,
            };
        }

        internal string? LinkedPath { get; private set; }
        internal HttpStatusCode? LastWriteStatus { get; private set; }

        public void Dispose() => _key.Dispose();

        internal string Issue(
            string audience,
            string name
        ) => _handler.CreateToken(
            new SecurityTokenDescriptor
            {
                Issuer = _validation.ValidIssuer,
                Audience = audience,
                Subject = new ClaimsIdentity([new Claim("sub", "regional-identity"), new Claim("display", name)]),
                IssuedAt = s_now,
                NotBefore = s_now,
                Expires = s_now.AddMinutes(5),
                SigningCredentials = new SigningCredentials(_signingKey, SecurityAlgorithms.EcdsaSha256),
            });

        internal async Task<bool> OnAccessAsync(
            string assertion,
            CancellationToken cancellationToken
        )
        {
            var authentication = await _handler.ValidateTokenAsync(assertion, _validation);
            if (!authentication.IsValid)
            {
                return false;
            }

            var identity = authentication.ClaimsIdentity;
            var display = Assert.IsType<Claim>(identity.FindFirst("display"), exactMatch: false)
                .Value;

            if (LinkedPath is null)
            {
                var body = new JsonObject
                {
                    ["schemas"] = new JsonArray(ScimIdentitySchemas.User.Id),
                    ["userName"] = Assert.IsType<Claim>(identity.FindFirst("sub"), exactMatch: false)
                        .Value,
                    ["displayName"] = display,
                };

                using var created = await PostUserAsync(_target, body, cancellationToken);
                LastWriteStatus = created.StatusCode;
                LinkedPath = PathOf(await BodyAsync(created, cancellationToken));
            }
            else
            {
                using var changed = await PatchNameAsync(_target, LinkedPath, display, cancellationToken);
                LastWriteStatus = changed.StatusCode;
            }

            return true;
        }
    }
}
