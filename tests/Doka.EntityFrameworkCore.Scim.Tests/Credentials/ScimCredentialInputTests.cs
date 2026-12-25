using System.Collections.Immutable;

namespace Doka.EntityFrameworkCore.Scim.Tests.Credentials;

/// <summary>Which submitted private members and candidates the processor accepts.</summary>
public sealed class ScimCredentialInputTests
{
    private const string Password = "violet anchors drift past noon";
    private const string VaultSchema = "urn:example:params:scim:schemas:vault";
    private static readonly ScimResourceTypeDefinition s_user = ScimIdentityResourceTypes.User;
    private static readonly ScimProvisioningScope s_scope = new("tenant", "source", "actor");

    private static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;

    [Fact]
    public async Task PrepareAsync_PasswordOfAnotherResourceType_Returns501WithoutDerivation()
    {
        // Arrange
        var vault = new ScimResourceTypeDefinition("Vault", "/Vaults", Vault("password"));

        // Act
        var (error, derivations) = await RefuseAsync(vault, Inputs(vault, ("password", Password)));

        // Assert
        AssertStatus(501, error);
        Assert.Equal(0, derivations);
    }

    [Fact]
    public async Task PrepareAsync_PrivateMemberOfAUserExtension_Returns501WithoutDerivation()
    {
        // Arrange
        var user = new ScimResourceTypeDefinition(
            "User",
            "/Users",
            s_user.BaseSchema,
            [new ScimSchemaExtension(Vault("secret"), false)]);

        var inputs = Inputs(
            user,
            ("userName", "login"),
            (VaultSchema, new Dictionary<string, object> { ["secret"] = Password }));

        // Act
        var (error, derivations) = await RefuseAsync(user, inputs);

        // Assert
        AssertStatus(501, error);
        Assert.Equal(0, derivations);
    }

    [Fact]
    public async Task ConfirmAsync_MoreInputsThanPrepared_Returns503WithoutAnotherDerivation()
    {
        // Arrange
        using var capacity = new ScimKdfCapacity();
        var cryptography = new ScimRecordingCryptography();
        var processor = Processor(capacity, cryptography);
        var inputs = Inputs(s_user, ("userName", "login"), ("password", Password));
        var prepared = await processor.PrepareAsync(s_scope, s_user, inputs, TestCancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => processor.ConfirmAsync(
            s_scope,
            s_user,
            [.. inputs, .. inputs],
            default,
            prepared,
            TestCancellationToken));

        // Assert
        AssertStatus(503, error);
        Assert.Single(cryptography.Inputs);
    }

    [Theory]
    [InlineData("")]
    [InlineData("violet\u0007anchors")]
    public async Task VerifyAsync_CandidateOutsideTheOpaqueStringProfile_ReturnsFalseWithoutDerivation(
        string candidate
    )
    {
        // Arrange
        using var capacity = new ScimKdfCapacity();
        var cryptography = new ScimRecordingCryptography();
        var processor = Processor(capacity, cryptography);
        var prepared = await processor.PrepareAsync(
            s_scope,
            s_user,
            Inputs(s_user, ("userName", "login"), ("password", Password)),
            TestCancellationToken);

        // Act
        var verified = await processor.VerifyAsync(
            s_scope,
            Assert.IsType<ScimPasswordVerifier>(prepared?.Verifier),
            candidate.AsMemory(),
            TestCancellationToken);

        // Assert
        Assert.False(verified);
        Assert.Single(cryptography.Inputs);
    }

    private static ScimCredentialProcessor Processor(
        ScimKdfCapacity capacity,
        ScimRecordingCryptography cryptography
    ) => new(new ScimPasswordPreparation(), new ScimRecordingPolicy(), cryptography, capacity);

    private static async Task<(Exception? Error, int Derivations)> RefuseAsync(
        ScimResourceTypeDefinition type,
        ImmutableArray<ScimWriteOnlyInput> inputs
    )
    {
        using var capacity = new ScimKdfCapacity();
        var cryptography = new ScimRecordingCryptography();
        var processor = Processor(capacity, cryptography);
        var error = await Record.ExceptionAsync(() => processor.PrepareAsync(
            s_scope,
            type,
            inputs,
            TestCancellationToken));

        return (error, cryptography.Inputs.Count);
    }

    private static ScimSchemaDefinition Vault(
        string field
    ) => new(
        VaultSchema,
        "Vault",
        [
            new ScimAttributeDefinition(
                field,
                ScimAttributeType.Text,
                mutability: ScimMutability.WriteOnly,
                returned: ScimReturned.Never),
        ]);

    private static ImmutableArray<ScimWriteOnlyInput> Inputs(
        ScimResourceTypeDefinition type,
        params (string Name, object Value)[] members
    )
    {
        var body = members.ToDictionary(member => member.Name, member => member.Value);
        body["schemas"] = type
            .Extensions
            .Select(extension => extension.Schema.Id)
            .Prepend(type.BaseSchema.Id)
            .ToArray();

        return ScimResourceInputValidator
            .Parse(JsonSerializer.SerializeToUtf8Bytes(body), type)
            .GetWriteOnlyValues();
    }

    private static void AssertStatus(
        int expected,
        Exception? error
    ) => Assert.Equal(
        expected,
        Assert.IsType<ScimProtocolException>(error)
            .Status);
}
