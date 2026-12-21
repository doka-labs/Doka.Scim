using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Importing;
using Doka.Scim.Protocol.Rest;

namespace Doka.Scim.Protocol.Tests.Rest;

public sealed class ScimRestProblemTests
{
    private const string GuideUrl = "https://github.com/doka-labs/Doka.Scim/blob/main/docs/guides/rest-channel.md";

    [Theory]
    [InlineData(ScimHttpStatusCodes.BadRequest, "Bad Request")]
    [InlineData(ScimHttpStatusCodes.Unauthorized, "Unauthorized")]
    [InlineData(ScimHttpStatusCodes.Forbidden, "Forbidden")]
    [InlineData(ScimHttpStatusCodes.NotFound, "Not Found")]
    [InlineData(ScimHttpStatusCodes.MethodNotAllowed, "Method Not Allowed")]
    [InlineData(ScimHttpStatusCodes.RequestTimeout, "Request Timeout")]
    [InlineData(ScimHttpStatusCodes.Conflict, "Conflict")]
    [InlineData(ScimHttpStatusCodes.Gone, "Gone")]
    [InlineData(ScimHttpStatusCodes.PreconditionFailed, "Precondition Failed")]
    [InlineData(ScimHttpStatusCodes.ContentTooLarge, "Content Too Large")]
    [InlineData(ScimHttpStatusCodes.UriTooLong, "URI Too Long")]
    [InlineData(ScimHttpStatusCodes.UnsupportedMediaType, "Unsupported Media Type")]
    [InlineData(ScimHttpStatusCodes.UnprocessableContent, "Unprocessable Content")]
    [InlineData(ScimHttpStatusCodes.FailedDependency, "Failed Dependency")]
    [InlineData(ScimHttpStatusCodes.PreconditionRequired, "Precondition Required")]
    [InlineData(ScimHttpStatusCodes.TooManyRequests, "Too Many Requests")]
    [InlineData(ScimHttpStatusCodes.InternalServerError, "Internal Server Error")]
    [InlineData(ScimHttpStatusCodes.NotImplemented, "Not Implemented")]
    [InlineData(ScimHttpStatusCodes.BadGateway, "Bad Gateway")]
    [InlineData(ScimHttpStatusCodes.ServiceUnavailable, "Service Unavailable")]
    public void Create_Status_AnswersAboutBlankWithTheReasonPhraseAndTheSameStatus(
        int status,
        string phrase
    )
    {
        // Act
        var outcome = ScimRestProblem.Create(status, "detail");

        // Assert
        using var problem = JsonDocument.Parse(outcome.Body ?? []);
        var root = problem.RootElement;
        Assert.Equal(status, outcome.Status);
        Assert.Equal("application/problem+json", outcome.ContentType);
        Assert.Equal(
            "about:blank",
            root
                .GetProperty("type")
                .GetString());

        Assert.Equal(
            phrase,
            root
                .GetProperty("title")
                .GetString());

        Assert.Equal(
            status,
            root
                .GetProperty("status")
                .GetInt32());
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("malformed")]
    [InlineData("unacceptable")]
    [InlineData("reused")]
    [InlineData("outstanding")]
    public void Guide_IdempotencyProblem_DocumentsItsTypeTitleAndStatus(
        string name
    )
    {
        // Arrange
        var guide = Guide();
        var problem = Problem(name);

        // Act
        var row = $"| {problem.Status} | `{problem.Type}` | {problem.Title} |";

        // Assert
        Assert.Contains(row, guide, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("malformed")]
    [InlineData("unacceptable")]
    [InlineData("reused")]
    [InlineData("outstanding")]
    public void Type_IdempotencyProblem_ResolvesToAHeadingOfTheGuide(
        string name
    )
    {
        // Arrange
        var anchors = GuideText()
            .Split('\n')
            .Where(line => line.StartsWith('#'))
            .Select(line => Regex
                .Replace(
                    line
                        .TrimStart('#')
                        .Trim()
                        .ToLowerInvariant(),
                    "[^a-z0-9 -]",
                    "")
                .Replace(' ', '-'))
            .ToArray();

        // Act
        var type = Problem(name)
            .Type;

        // Assert
        Assert.StartsWith(GuideUrl + "#", type, StringComparison.Ordinal);
        Assert.Contains(type[(GuideUrl.Length + 1)..], anchors);
    }

    [Fact]
    public void Guide_IdempotencyPolicy_PublishesTheKeyFormatExpiryAndFingerprint()
    {
        // Arrange
        var channel = new ScimRestChannelOptions(
            "hr",
            new ScimRestResource(
                new ScimImportMap(
                    ScimIdentityResourceTypes.User,
                    [new ScimImportField(["number"], new ScimFilterPath(null, "externalId", null))]),
                ["number"],
                new ScimFilterPath(null, "externalId", null)),
            null);

        // Act
        var guide = Guide();

        // Assert
        Assert.Equal(TimeSpan.FromHours(24), channel.IdempotencyRetention);
        Assert.Contains("The default is 24 hours.", guide, StringComparison.Ordinal);
        Assert.Contains("The key has 1 to 255 characters.", guide, StringComparison.Ordinal);
        Assert.Contains(
            "The fingerprint covers the resource type, the key of the route and the body.",
            guide,
            StringComparison.Ordinal);
    }

    private static ScimRestIdempotencyProblem Problem(
        string name
    ) => name switch
    {
        "missing" => ScimRestIdempotencyProblem.Missing(),
        "malformed" => ScimRestIdempotencyProblem.Malformed("detail"),
        "unacceptable" => ScimRestIdempotencyProblem.Unacceptable("detail"),
        "reused" => ScimRestIdempotencyProblem.Reused(),
        _ => ScimRestIdempotencyProblem.Outstanding(),
    };

    private static string Guide() => Regex.Replace(GuideText(), @"\s+", " ");

    private static string GuideText()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
            directory is not null;
            directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Doka.Scim.slnx")))
            {
                return File.ReadAllText(Path.Combine(directory.FullName, "docs", "guides", "rest-channel.md"));
            }
        }

        throw new DirectoryNotFoundException("The repository root with Doka.Scim.slnx was not found.");
    }
}
