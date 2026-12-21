namespace Doka.EntityFrameworkCore.Scim.SqlServer.Tests;

public sealed class ScimSqlServerDigestTests
{
    [Fact]
    public void ToQueryString_Sha256AsciiDigest_HashesFullLengthAsciiAndReturnsLowerHex()
    {
        // Arrange
        var options =
            new DbContextOptionsBuilder().UseScimSqlServer(
                "Server=127.0.0.1,1;Database=design;Integrated Security=true");

        using var db = new DbContext(options.Options);
        var query = db
            .Database
            .SqlQuery<string>($"SELECT 'abc' AS Value")
            .Where(value => ScimRelationalHash.Sha256Ascii(value) == "digest");

        // Act
        var sql = query.ToQueryString();

        // Assert
        Assert.Contains("LOWER(CONVERT(varchar(64), HASHBYTES(", sql, StringComparison.Ordinal);
        Assert.Contains("SHA2_256'", sql, StringComparison.Ordinal);
        Assert.Contains("CONVERT(varchar(max),", sql, StringComparison.Ordinal);
        Assert.Contains(", 2))", sql, StringComparison.Ordinal);
    }
}
