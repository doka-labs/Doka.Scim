using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Importing;
using Doka.Scim.Protocol.Rest;

namespace Doka.Scim.Protocol.Tests.Rest;

public sealed partial class ScimRestProblemTests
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
            .Select(line => NonAnchorCharacters()
                .Replace(
                    line
                        .TrimStart('#')
                        .Trim()
                        .ToLowerInvariant(),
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
    public void From_ProblemCode_CarriesTheCodeAndTheTypeOfTheCode()
    {
        // Act
        var outcome = ScimRestProblem.From(ScimRestProblemException.MissingMember(), Channel());

        // Assert
        using var problem = JsonDocument.Parse(outcome.Body ?? []);
        var root = problem.RootElement;
        Assert.Equal(ScimHttpStatusCodes.UnprocessableContent, outcome.Status);
        Assert.Equal("missing-member", Text(root, "code"));
        Assert.Equal(GuideUrl + "#missing-member", Text(root, "type"));
        Assert.Equal("A member does not exist", Text(root, "title"));
        Assert.Equal("invalidValue", Text(root, "scimType"));
    }

    [Theory]
    [InlineData("https://docs.example.test/problems/", "https://docs.example.test/problems/uniqueness")]
    [InlineData("https://docs.example.test/p#", "https://docs.example.test/p#uniqueness")]
    [InlineData("urn:example:problem:", "urn:example:problem:uniqueness")]
    public void From_ConfiguredProblemTypeBase_PutsTheCodeBehindIt(
        string problemTypeBase,
        string expected
    )
    {
        // Arrange
        var error = new ScimProtocolException(ScimHttpStatusCodes.Conflict, ScimErrorKeywords.Uniqueness, "detail");

        // Act
        var outcome = ScimRestProblem.From(error, Channel(new Uri(problemTypeBase)));

        // Assert
        using var problem = JsonDocument.Parse(outcome.Body ?? []);
        Assert.Equal(expected, Text(problem.RootElement, "type"));
    }

    [Theory]
    [InlineData("invalidFilter", "invalid-filter")]
    [InlineData("tooMany", "too-many")]
    [InlineData("uniqueness", "uniqueness")]
    [InlineData("mutability", "mutability")]
    [InlineData("invalidSyntax", "invalid-syntax")]
    [InlineData("invalidPath", "invalid-path")]
    [InlineData("noTarget", "no-target")]
    [InlineData("invalidValue", "invalid-value")]
    [InlineData("sensitive", "sensitive")]
    [InlineData("invalidCursor", "invalid-cursor")]
    [InlineData("expiredCursor", "expired-cursor")]
    [InlineData("invalidCount", "invalid-count")]
    [InlineData("hostKeyword", "scim-error")]
    public void From_ScimErrorKeyword_HasATypeOfItsOwnInsteadOfAboutBlank(
        string scimType,
        string code
    )
    {
        // Act
        var outcome = ScimRestProblem.From(
            new ScimProtocolException(ScimHttpStatusCodes.BadRequest, scimType, "detail"),
            Channel());

        // Assert
        using var problem = JsonDocument.Parse(outcome.Body ?? []);
        var root = problem.RootElement;
        Assert.Equal((code, scimType), (Text(root, "code"), Text(root, "scimType")));
        Assert.Equal(GuideUrl + "#" + code, Text(root, "type"));
    }

    [Fact]
    public void From_FailureThatSaysNoMoreThanItsStatus_HasNoCode()
    {
        // Act
        var outcome = ScimRestProblem.From(
            new ScimProtocolException(ScimHttpStatusCodes.NotFound, null, "Record not found."),
            Channel());

        // Assert
        using var problem = JsonDocument.Parse(outcome.Body ?? []);
        Assert.Equal("about:blank", Text(problem.RootElement, "type"));
        Assert.False(problem.RootElement.TryGetProperty("code", out _));
    }

    [Fact]
    public void ProblemTypeBase_RelativeUri_IsRefused()
    {
        // Act
        var error = Record.Exception(() => Channel(new Uri("/problems/", UriKind.Relative)));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Fact]
    public void Guide_IdempotencyPolicy_PublishesTheKeyFormatExpiryAndFingerprint()
    {
        // Arrange
        var channel = Channel();

        // Act
        var guide = Guide();

        // Assert
        Assert.Equal(TimeSpan.FromHours(24), channel.IdempotencyRetention);
        Assert.Contains("The default is 24 hours.", guide, StringComparison.Ordinal);
        Assert.Contains("The key has 1 to 255 characters.", guide, StringComparison.Ordinal);
        Assert.Contains(
            "The fingerprint covers the method, the resource type, the key of the route and the body.",
            guide,
            StringComparison.Ordinal);
    }

    private static (int Status, string Type, string Title) Problem(
        string name
    )
    {
        var error = name switch
        {
            "missing" => ScimRestProblemException.IdempotencyKeyMissing(),
            "malformed" => ScimRestProblemException.IdempotencyKeyMalformed("detail"),
            "unacceptable" => ScimRestProblemException.IdempotencyKeyUnacceptable("detail"),
            "reused" => ScimRestProblemException.IdempotencyKeyReused(),
            _ => ScimRestProblemException.IdempotencyKeyOutstanding(),
        };

        using var problem = JsonDocument.Parse(
            ScimRestProblem.From(error, Channel())
                .Body
            ?? []);

        var root = problem.RootElement;

        return (root
                .GetProperty("status")
                .GetInt32(), root
                .GetProperty("type")
                .GetString()
            ?? string.Empty, root
                .GetProperty("title")
                .GetString()
            ?? string.Empty);
    }

    private static ScimRestChannelOptions Channel(
        Uri? problemTypeBase = null
    )
    {
        var users = new ScimRestResource(
            new ScimImportMap(
                ScimIdentityResourceTypes.User,
                [new ScimImportField(["number"], new ScimFilterPath(null, "externalId", null))]),
            ["number"],
            new ScimFilterPath(null, "externalId", null));

        return problemTypeBase is null
            ? new ScimRestChannelOptions("hr", users, null)
            : new ScimRestChannelOptions("hr", users, null) { ProblemTypeBase = problemTypeBase };
    }

    private static string? Text(
        JsonElement problem,
        string member
    ) => problem
        .GetProperty(member)
        .GetString();

    private static string Guide() => WhiteSpace()
        .Replace(GuideText(), " ");

    [GeneratedRegex("[^a-z0-9 -]")]
    private static partial Regex NonAnchorCharacters();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhiteSpace();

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
