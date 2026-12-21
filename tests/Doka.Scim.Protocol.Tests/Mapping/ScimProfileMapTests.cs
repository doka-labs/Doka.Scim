using System.Text.Json;
using System.Text.Json.Serialization;
using Doka.Scim.Protocol.Mapping;
using JetBrains.Annotations;

namespace Doka.Scim.Protocol.Tests.Mapping;

public sealed partial class ScimProfileMapTests
{
    private static readonly JsonElement s_addressWire = JsonSerializer.SerializeToElement(
        new
        {
            emails = new[] { new { value = "permitted" } },
            password = "excluded",
        });

    private static readonly ScimProfileFieldEffect s_restoreFirstName = new(
        "FirstName",
        ScimProfileFieldAction.RestoreLocal,
        true,
        null,
        false,
        null,
        2,
        4,
        [],
        []);

    [Fact]
    public void Apply_TypedSourceSelectors_ReadTheWireNamesIntoTheTargets()
    {
        // Arrange
        var compiled = TypedSourceMap()
            .Compile();

        var account = new Account();
        var source = JsonSerializer.SerializeToElement(
            new
            {
                userName = "alice",
                name = new { givenName = "A" },
            });

        // Act
        compiled.Apply(account, default, source, _ => true);

        // Assert
        Assert.Equal("alice", account.Login);
        Assert.Equal("A", account.FirstName);
    }

    [Fact]
    public void Apply_ConverterReturningNullForARequiredProperty_ThrowsValueFreeInvalidValueAndKeepsTheProperty()
    {
        // Arrange
        var projection = NullForRequiredNameProjection();
        var account = new Account();
        var source = JsonSerializer.SerializeToElement(new { title = "private-value" });

        // Act
        var error = Record.Exception(() => projection.Apply(account, default, source, _ => true));

        // Assert
        var direct = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("invalidValue", direct.ScimType);
        Assert.DoesNotContain("private-value", direct.Message, StringComparison.Ordinal);
        Assert.Equal("local", account.RequiredName);
    }

    [Fact]
    public void Apply_ConverterReturningNullForAnOptionalProperty_ClearsTheProperty()
    {
        // Arrange
        var projection = new ScimProfileMap<Account>(ScimIdentityResourceTypes.User, "hr-profile", "v4")
            .Convert<string?>("title", account => account.Department, _ => null)
            .Compile();

        var account = new Account { Department = "local" };
        var source = JsonSerializer.SerializeToElement(new { title = "private-value" });

        // Act
        projection.Apply(account, default, source, _ => true);

        // Assert
        Assert.Null(account.Department);
    }

    [Fact]
    public void Compute_ConverterReturningNullForARequiredProperty_ThrowsInvalidValue()
    {
        // Arrange
        var projection = NullForRequiredNameProjection();
        var source = JsonSerializer.SerializeToElement(new { title = "private-value" });

        // Act
        var error = Record.Exception(() => projection.Compute(nameof(Account.RequiredName), source));

        // Assert
        var durable = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("invalidValue", durable.ScimType);
    }

    [Fact]
    public void Apply_OnlyOneFieldGranted_AssignsItAndKeepsOverriddenAndUnmanagedValues()
    {
        // Arrange
        var mapping = new ScimProfileMap<Account>(ScimIdentityResourceTypes.User, "profile", "v1")
            .Text("userName", account => account.Login)
            .Text("name.givenName", account => account.FirstName)
            .Compile();

        var target = new Account
        {
            FirstName = "local override",
            Department = "local department",
        };

        var user = JsonSerializer.SerializeToElement(
            new
            {
                userName = "alice",
                name = new { givenName = "Alice" },
            });

        // Act
        mapping.Apply(target, default, user, field => field == nameof(Account.Login));

        // Assert
        Assert.Equal("alice", target.Login);
        Assert.Equal("local override", target.FirstName);
        Assert.Equal("local department", target.Department);
    }

    [Fact]
    public void ApplyEffect_RestoreLocalUnderALiveOverride_AssignsTheOverrideInsteadOfTheBaseline()
    {
        // Arrange
        var mapping = OverridableFirstNameProjection();
        var target = new Account
        {
            FirstName = "prior",
            Department = "override",
        };

        // Act
        mapping.ApplyEffect(target, s_restoreFirstName, (row, _) => row.FirstName = "baseline");

        // Assert
        Assert.Null(target.FirstName);
    }

    [Fact]
    public void ApplyEffect_RestoreLocalAfterTheOverrideEnded_AssignsTheBaseline()
    {
        // Arrange
        var mapping = OverridableFirstNameProjection();
        var target = new Account
        {
            FirstName = "prior",
            Department = "override",
        };

        mapping.ApplyEffect(target, s_restoreFirstName, (row, _) => row.FirstName = "baseline");
        target.Department = null;

        // Act
        mapping.ApplyEffect(target, s_restoreFirstName, (row, _) => row.FirstName = "baseline");

        // Assert
        Assert.Equal("baseline", target.FirstName);
    }

    [Fact]
    public void Apply_SourceValuesRemoved_ClearsTheOptionalTargetAndKeepsTheTargetKeptOnRemoval()
    {
        // Arrange
        var mapping = new ScimProfileMap<Account>(ScimIdentityResourceTypes.User, "profile", "v1")
            .Text("name.givenName", account => account.FirstName)
            .Text("nickName", account => account.Login, keepOnRemoval: true)
            .Compile();

        var prior = JsonSerializer.SerializeToElement(
            new
            {
                name = new { givenName = "Alice" },
                nickName = "A",
            });

        var next = JsonSerializer.SerializeToElement(new { active = false });
        var target = new Account
        {
            FirstName = "Alice",
            Login = "A",
        };

        // Act
        mapping.Apply(target, prior, next, _ => true);

        // Assert
        Assert.Null(target.FirstName);
        Assert.Equal("A", target.Login);
    }

    [Fact]
    public void Compute_ConverterOverAComplexAttribute_ExcludesTheUnselectedAttributes()
    {
        // Arrange
        var mapping = AddressProjection();

        // Act
        var computed = mapping.Compute("Address", s_addressWire);

        // Assert
        Assert.DoesNotContain("excluded", computed.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public void RequiredAttributes_ConverterOverAComplexAttribute_NamesItsSubAttributeButNoOtherAttribute()
    {
        // Arrange
        var mapping = AddressProjection();

        // Act
        (string Schema, string Path)[] required = [.. mapping.RequiredAttributes("Address")];

        // Assert
        Assert.Contains((ScimIdentitySchemas.User.Id, "emails.value"), required);
        Assert.DoesNotContain((ScimIdentitySchemas.User.Id, "password"), required);
    }

    [Fact]
    public void ApplyComputed_ValidatedComputedValue_AssignsTheTypedValue()
    {
        // Arrange
        var mapping = AddressProjection();
        var computed = mapping.Compute("Address", s_addressWire);
        var result = new Account();

        // Act
        mapping.ValidateComputed("Address", computed);
        mapping.ApplyComputed(result, "Address", computed);

        // Assert
        Assert.Equal(new Address("permitted"), result.Address);
    }

    private static ScimProfileMap<Account> TypedSourceMap()
        => new ScimProfileMap<Account>(ScimIdentityResourceTypes.User, "profile", "v2")
            .Text<WireUser>(user => user.Login, target => target.Login)
            .Text<WireUser>(user => user.Name.GivenName, target => target.FirstName);

    private static ScimProfileProjection<Account> NullForRequiredNameProjection()
        => new ScimProfileMap<Account>(ScimIdentityResourceTypes.User, "hr-profile", "v4")
            .Convert<string?>("title", account => account.RequiredName, _ => null)
            .Compile();

    private static ScimProfileProjection<Account> OverridableFirstNameProjection()
        => new ScimProfileMap<Account>(ScimIdentityResourceTypes.User, "profile", "v2")
            .Text(
                "displayName",
                row => row.FirstName,
                keepOnRemoval: true,
                localOverride: row => row.Department == "override"
                    ? new ScimLocalOverride<string?>(true, null)
                    : default)
            .Compile();

    private static ScimProfileProjection<Account> AddressProjection()
        => new ScimProfileMap<Account>(ScimIdentityResourceTypes.User, "profile", "v2")
            .Convert(
                "emails",
                row => row.Address,
                emails => new Address(
                    Assert.IsType<string>(
                        emails[0]
                            .GetProperty("value")
                            .GetString(),
                        exactMatch: false)))
            .Compile();

    private sealed record WireUser(
        [property: JsonPropertyName("userName")]
        string Login,
        WireName Name
    );

    private sealed record WireName(string GivenName);

    // WHY: The value takes part in the record equality the mapping result is compared with; no case reads it.
    // ReSharper disable once NotAccessedPositionalProperty.Local
    private sealed record Address(string Value);

    // WHY: The profile map assigns the members through the expressions the cases register.
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class Account
    {
        public string RequiredName { get; set; } = "local";
        public Address? Address { get; set; }
        public string? Login { get; init; }
        public string? FirstName { get; set; }
        public string? Department { get; set; }
    }
}
