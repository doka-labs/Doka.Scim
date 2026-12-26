using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    private const string PersonnelSchema = "urn:example:scim:schemas:extension:personnel:2.0:User";

    [Theory]
    [InlineData(false, "52")]
    [InlineData(true, "[52,53]")]
    public async Task Publish_OutboundIdentifierInItsDeclaredValueShape_PublishesTheValue(
        bool multiValued,
        string json
    )
    {
        // Arrange
        const string identifier = "urn:example:personnel:number";
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var agreement = ArrangeDeclaredIdentifier(host, identifier, multiValued, json);

        // Act
        var jti = await PublishPersonnelAsync(host, "/Personnel/52", cancellationToken);
        var original = await host.Feeds.RecoverAsync(host.Actor, "combined", false, jti, cancellationToken);
        var claims = Claims(original, host.Key, agreement);

        // Assert
        Assert.IsType<string>(original);
        Assert.Equal(
            json,
            claims
                .GetProperty("sub_id")
                .GetProperty(identifier)
                .GetRawText());
    }

    [Theory]
    [InlineData(false, "\"52\"")]
    [InlineData(false, "[52]")]
    [InlineData(true, "[]")]
    [InlineData(true, "[52,\"53\"]")]
    [InlineData(true, "52")]
    public async Task Publish_OutboundIdentifierOutsideItsDeclaredValueShape_ThrowsInvalidOperation(
        bool multiValued,
        string json
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        ArrangeDeclaredIdentifier(host, "urn:example:personnel:number", multiValued, json);

        // Act
        var error = await Record.ExceptionAsync(() => PublishPersonnelAsync(host, "/Personnel/52", cancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Theory]
    [InlineData("/Personnel/52")]
    [InlineData("/%50ersonnel/52")]
    [InlineData("/v2/%50ersonnel/52")]
    public async Task Publish_SubjectIdentifierWithoutDeclaredUniqueness_ThrowsInvalidOperation(
        string subject
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        ArrangeRegisteredIdentifier(host, ScimUniqueness.None, subject, false);

        // Act
        var error = await Record.ExceptionAsync(() => PublishPersonnelAsync(host, subject, cancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Theory]
    [InlineData(ScimUniqueness.Server, "/Personnel/52", false)]
    [InlineData(ScimUniqueness.Global, "/Personnel/52", false)]
    [InlineData(ScimUniqueness.Server, "/%50ersonnel/52", false)]
    [InlineData(ScimUniqueness.Server, "/v2/%50ersonnel/52", false)]
    [InlineData(ScimUniqueness.Server, "/Personnel/52", true)]
    public async Task Publish_UniqueSubjectIdentifierAgreedWithTheReceiver_PublishesTheIdentifier(
        ScimUniqueness uniqueness,
        string subject,
        bool alternateSpelling
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var (identifier, receiver) = ArrangeRegisteredIdentifier(host, uniqueness, subject, alternateSpelling);

        // Act
        var jti = await PublishPersonnelAsync(host, subject, cancellationToken);
        var original = await host.Feeds.RecoverAsync(host.Actor, "combined", false, jti, cancellationToken);
        var claims = Claims(original, host.Key, receiver);

        // Assert
        Assert.IsType<string>(original);
        Assert.Equal(
            52,
            claims
                .GetProperty("sub_id")
                .GetProperty(identifier)
                .GetInt32());
    }

    [Theory]
    [InlineData(ScimUniqueness.Server, "/Personnel/52", false)]
    [InlineData(ScimUniqueness.Global, "/Personnel/52", false)]
    [InlineData(ScimUniqueness.Server, "/%50ersonnel/52", false)]
    [InlineData(ScimUniqueness.Server, "/v2/%50ersonnel/52", false)]
    [InlineData(ScimUniqueness.Server, "/Personnel/52", true)]
    public async Task Verify_SubjectIdentifierWithoutReceiverAgreement_Throws400(
        ScimUniqueness uniqueness,
        string subject,
        bool alternateSpelling
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        ArrangeRegisteredIdentifier(host, uniqueness, subject, alternateSpelling);
        var jti = await PublishPersonnelAsync(host, subject, cancellationToken);
        var original = await host.OriginalAsync("combined", jti, cancellationToken);
        var key = host.Key;

        // Act
        var unagreed = Record.Exception(() => ScimSetCodec.Verify(original, "issuer", "audience", key));

        // Assert
        Assert.Equal(
            400,
            Assert.IsType<ScimProtocolException>(unagreed)
                .Status);
    }

    [Theory]
    [InlineData(ScimUniqueness.Server, "/Personnel/52", false, false)]
    [InlineData(ScimUniqueness.Global, "/Personnel/52", false, false)]
    [InlineData(ScimUniqueness.Server, "/%50ersonnel/52", false, false)]
    [InlineData(ScimUniqueness.Server, "/v2/%50ersonnel/52", false, false)]
    [InlineData(ScimUniqueness.Server, "/Personnel/52", true, false)]
    [InlineData(ScimUniqueness.Server, "/Personnel/52", true, true)]
    public async Task Publish_PreSignedOriginalWithAnIdentifierTheRecipientMayNotRead_Throws403(
        ScimUniqueness uniqueness,
        string subject,
        bool alternateSpelling,
        bool denyParent
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        ArrangeRegisteredIdentifier(host, uniqueness, subject, alternateSpelling);
        var jti = await PublishPersonnelAsync(host, subject, cancellationToken);
        var original = await host.OriginalAsync("combined", jti, cancellationToken);
        await ArrangeRefusalAsync(
            () => Task.FromResult(ScimSetCodec.Verify(original, "issuer", "audience", host.Key)),
            400);

        DenyIdentifierRead(host, alternateSpelling, denyParent);

        // Act
        var rejected = await Record.ExceptionAsync(() => host.Feeds.PublishAsync(
            host.Actor,
            "combined",
            original,
            cancellationToken));

        // Assert
        Assert.Equal(
            403,
            Assert.IsType<ScimProtocolException>(rejected)
                .Status);
    }

    [Theory]
    [InlineData(ScimUniqueness.Server, "/Personnel/52", false, false)]
    [InlineData(ScimUniqueness.Global, "/Personnel/52", false, false)]
    [InlineData(ScimUniqueness.Server, "/%50ersonnel/52", false, false)]
    [InlineData(ScimUniqueness.Server, "/v2/%50ersonnel/52", false, false)]
    [InlineData(ScimUniqueness.Server, "/Personnel/52", true, false)]
    [InlineData(ScimUniqueness.Server, "/Personnel/52", true, true)]
    public async Task Publish_SubjectIdentifierTheRecipientMayNotRead_PublishesOnlyTheUri(
        ScimUniqueness uniqueness,
        string subject,
        bool alternateSpelling,
        bool denyParent
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var (identifier, _) = ArrangeRegisteredIdentifier(host, uniqueness, subject, alternateSpelling);
        var jti = await PublishPersonnelAsync(host, subject, cancellationToken);
        var original = await host.OriginalAsync("combined", jti, cancellationToken);
        await ArrangeRefusalAsync(
            () => Task.FromResult(ScimSetCodec.Verify(original, "issuer", "audience", host.Key)),
            400);

        DenyIdentifierRead(host, alternateSpelling, denyParent);
        await ArrangeRefusalAsync(
            () => host.Feeds.PublishAsync(host.Actor, "combined", original, cancellationToken),
            403);

        // Act
        var limited = await PublishPersonnelAsync(host, subject, cancellationToken);
        var withheld = await host.Feeds.RecoverAsync(host.Actor, "combined", false, limited, cancellationToken);
        var limitedClaims = Claims(withheld, host.Key);

        // Assert
        Assert.IsType<string>(withheld);
        Assert.False(
            limitedClaims
                .GetProperty("sub_id")
                .TryGetProperty(identifier, out _));

        Assert.Equal(subject, SubjectUri(limitedClaims));
    }

    private static ScimSetEventPolicy ArrangeDeclaredIdentifier(
        SetHost host,
        string identifier,
        bool multiValued,
        string json
    )
    {
        const string schema = "urn:example:personnel";
        var extension = new ScimSchemaDefinition(
            schema,
            "PersonnelKey",
            [
                new ScimAttributeDefinition(
                    "number",
                    ScimAttributeType.WholeNumber,
                    multiValued: multiValued,
                    uniqueness: ScimUniqueness.Server),
            ]);

        host.Authority.SubjectTypes =
        [
            new ScimResourceTypeDefinition(
                "User",
                "/Personnel",
                ScimIdentitySchemas.User,
                [new ScimSchemaExtension(extension, false)]),
        ];

        var agreement = new ScimSetEventPolicy
        {
            AllowsSubjectIdentifier = (name, _) => name == identifier,
            SelectOutboundIdentifiers = _ => new JsonObject { [identifier] = JsonNode.Parse(json) },
        };

        host.Authority.CombinedSubjects = agreement;

        return agreement;
    }

    private static (string Identifier, ScimSetEventPolicy Receiver) ArrangeRegisteredIdentifier(
        SetHost host,
        ScimUniqueness uniqueness,
        string subject,
        bool alternateSpelling
    )
    {
        host.Authority.SubjectServiceBase = new Uri("https://sender.example/scim/v2/");
        var identifier = alternateSpelling
            ? PersonnelSchema.ToUpperInvariant() + ":EMPLOYEE.NUMBER"
            : PersonnelSchema + ":employeeNumber";

        var extension = new ScimSchemaDefinition(
            PersonnelSchema,
            "PersonnelKey",
            [
                new ScimAttributeDefinition("employeeNumber", ScimAttributeType.WholeNumber, uniqueness: uniqueness),
                new ScimAttributeDefinition(
                    "employee",
                    ScimAttributeType.Complex,
                    subAttributes:
                    [new ScimAttributeDefinition("number", ScimAttributeType.WholeNumber, uniqueness: uniqueness)]),
            ]);

        host.Authority.SubjectTypes =
        [
            new ScimResourceTypeDefinition(
                "User",
                "/Personnel",
                ScimIdentitySchemas.User,
                [new ScimSchemaExtension(extension, false)]),
        ];

        var receiver = new ScimSetEventPolicy
        {
            AllowsSubjectIdentifier = (name, value) => name == identifier && value.GetInt32() == 52,
        };

        host.Authority.CombinedSubjects = new ScimSetEventPolicy
        {
            AllowsSubjectIdentifier = receiver.AllowsSubjectIdentifier,
            SelectOutboundIdentifiers = uri => uri == subject
                ? new JsonObject { [identifier] = 52 }
                : null,
        };

        return (identifier, receiver);
    }

    private static void DenyIdentifierRead(
        SetHost host,
        bool alternateSpelling,
        bool denyParent
    )
    {
        var deniedField = denyParent
            ? "employee"
            : alternateSpelling
                ? "employee.number"
                : "employeeNumber";

        host.Authority.RecipientRead = (owner, field) => owner != PersonnelSchema || field != deniedField;
    }

    private static Task<string> PublishPersonnelAsync(
        SetHost host,
        string subject,
        CancellationToken cancellationToken
    ) => host.Feeds.PublishAsync(
        host.Actor,
        "combined",
        "update",
        subject,
        ScimSecurityEvents.Transition(ScimEventUris.FeedAdd),
        host.Clock.GetUtcNow(),
        cancellationToken);
}
