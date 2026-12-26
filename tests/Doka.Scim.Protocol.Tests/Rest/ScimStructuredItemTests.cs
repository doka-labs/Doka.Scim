using Doka.Scim.Protocol.Rest;

namespace Doka.Scim.Protocol.Tests.Rest;

public sealed class ScimStructuredItemTests
{
    private const string Key = "\"k-1\"";

    public static TheoryData<string> SupportedSizes =>
    [
        Key
        + string.Concat(
            Enumerable
                .Range(0, 256)
                .Select(index => ";" + ParameterKey(index) + "=1")),
        Key + ";t=a" + new string('b', 511),
        Key + ";b=:" + Convert.ToBase64String(new byte[16384]) + ":",
        Key + ";d=@-62135596800;e=@253402214400",
        Key + ";i=-999999999999999;j=999999999999999;k=-999999999999.999",
    ];

    [Theory]
    [MemberData(nameof(SupportedSizes))]
    public void Parse_ItemWithTheSizesParsersMustSupport_ReturnsTheKey(
        string field
    )
    {
        // Act
        var key = ScimRestIdempotency.Parse([field]);

        // Assert
        Assert.Equal("k-1", key);
    }

    [Fact]
    public void Parse_StringOf1024Characters_Throws400UnacceptableNotMalformed()
    {
        // Act
        var error = Record.Exception(() => ScimRestIdempotency.Parse(["\"" + new string('k', 1024) + "\""]));

        // Assert
        var problem = Assert.IsType<ScimRestProblemException>(error);
        Assert.Equal(ScimHttpStatusCodes.BadRequest, problem.Status);
        Assert.Equal(ScimRestProblemCodes.IdempotencyKeyUnacceptable, problem.Code);
    }

    [Theory]
    [InlineData(";a")]
    [InlineData(";a=1;a=2")]
    [InlineData(";b=:QQ:")]
    [InlineData(";b=:QR==:")]
    [InlineData(";b=::")]
    [InlineData(";c=?1")]
    [InlineData(";a_-.*1=1;*k")]
    [InlineData(";t=*a1!#$%&'*+-.^_`|~:/Z")]
    [InlineData("; a; b=1")]
    public void Parse_ParametersThatParseUnderTheAlgorithm_ReturnsTheKey(
        string parameters
    )
    {
        // Act
        var key = ScimRestIdempotency.Parse([Key + parameters]);

        // Assert
        Assert.Equal("k-1", key);
    }

    [Theory]
    [InlineData(";b=:a:")]
    [InlineData(";b=:a=bc:")]
    [InlineData(";b=:QQ==QQ==:")]
    [InlineData(";b=:Q-Q=:")]
    [InlineData(";b=:QQ==")]
    [InlineData(";i=1234567890123456")]
    [InlineData(";i=-")]
    [InlineData(";i=1234567890123.1")]
    [InlineData(";i=1.")]
    [InlineData(";c=?2")]
    [InlineData(";d=@")]
    [InlineData(";x=!")]
    [InlineData(";s=\"a\\b\"")]
    [InlineData(";1a=1")]
    [InlineData(";h=%a")]
    [InlineData(";h=%\"a")]
    [InlineData(";h=%\"%c\"")]
    [InlineData(";h=%\"a\tb\"")]
    [InlineData(" ;a")]
    [InlineData(";aB=1")]
    [InlineData(";A=1")]
    [InlineData(";i=-.5")]
    [InlineData(";i=-a")]
    [InlineData(";t=a,b")]
    [InlineData(";s=\"a\tb\"")]
    [InlineData(";s=\"a\u007fb\"")]
    [InlineData(";s=\"a\\")]
    [InlineData(";b=:Q Q=:")]
    [InlineData(";b=:QQ==\t:")]
    [InlineData(";b=:QQ==\n:")]
    public void Parse_ParameterThatFailsTheAlgorithm_Throws400Malformed(
        string parameters
    )
    {
        // Act
        var error = Record.Exception(() => ScimRestIdempotency.Parse([Key + parameters]));

        // Assert
        var problem = Assert.IsType<ScimRestProblemException>(error);
        Assert.Equal(ScimHttpStatusCodes.BadRequest, problem.Status);
        Assert.Equal(ScimRestProblemCodes.IdempotencyKeyMalformed, problem.Code);
    }

    private static string ParameterKey(
        int index
    ) => "p"
        + index
            .ToString(CultureInfo.InvariantCulture)
            .PadLeft(63, '0');
}
