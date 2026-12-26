using Microsoft.AspNetCore.DataProtection;

namespace Doka.EntityFrameworkCore.Scim.Tests.Journal;

public sealed class ScimJournalProtectionTests
{
    private static readonly ScimProvisioningScope s_scope = new("tenant", "source", "actor");

    [Fact]
    public void SealText_EphemeralKeyRing_ThrowsInvalidOperationException()
    {
        // Arrange
        var protection = new ScimJournalProtection(new EphemeralDataProtectionProvider());

        // Act
        var error = Record.Exception(() => protection.SealText(
            ScimDeviceSchemas.Device.Id,
            s_scope,
            "device",
            1,
            ScimJournalProtection.Values,
            "{}"));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }
}
