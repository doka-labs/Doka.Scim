using System.Text.Json;
using Doka.Scim.Protocol.Mapping;

namespace Doka.Scim.Protocol.Tests.Mapping;

public sealed class ScimProfileOverrideTests
{
    private static readonly JsonElement s_current = JsonSerializer.SerializeToElement(new { displayName = "current" });

    [Fact]
    public void Apply_ExplicitNullOverride_AssignsNullInsteadOfTheSourceValue()
    {
        // Arrange
        var mapping = Mapping();
        var account = new Account
        {
            Label = "old",
            Override = new ScimLocalOverride<string?>(true, null),
        };

        // Act
        mapping.Apply(account, default, s_current, _ => true);

        // Assert
        Assert.Null(account.Label);
    }

    [Fact]
    public void Reconcile_OverrideClearedAfterItWasApplied_AssignsTheCurrentSourceValue()
    {
        // Arrange
        var mapping = Mapping();
        var account = new Account
        {
            Label = "old",
            Override = new ScimLocalOverride<string?>(true, null),
        };

        mapping.Apply(account, default, s_current, _ => true);
        account.Override = new ScimLocalOverride<string?>(false, null);

        // Act
        mapping.Reconcile(account, nameof(Account.Label), s_current, _ => true);

        // Assert
        Assert.Equal("current", account.Label);
    }

    [Fact]
    public void Reconcile_FieldNotGranted_KeepsTheHostValue()
    {
        // Arrange
        var mapping = Mapping();
        var account = new Account
        {
            Label = "host",
            Override = new ScimLocalOverride<string?>(false, null),
        };

        // Act
        mapping.Reconcile(account, nameof(Account.Label), s_current, _ => false);

        // Assert
        Assert.Equal("host", account.Label);
    }

    private static ScimProfileProjection<Account> Mapping()
        => new ScimProfileMap<Account>(ScimIdentityResourceTypes.User, "profile", "v2")
            .Text("displayName", account => account.Label, localOverride: account => account.Override)
            .Compile();

    private sealed class Account
    {
        public string? Label { get; init; }
        public ScimLocalOverride<string?> Override { get; set; }
    }
}
