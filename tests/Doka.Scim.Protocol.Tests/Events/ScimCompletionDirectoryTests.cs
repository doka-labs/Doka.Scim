using System.Globalization;
using System.Text.Json;
using Doka.Scim.Protocol.Async;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed class ScimCompletionDirectoryTests
{
    private static readonly Uri s_directory = new("https://scim.example/results/batch");

    [Theory]
    [InlineData("{\"linkset\":[]}")]
    [InlineData("{\"linkset\":[{\"anchor\":\"https://scim.example/results/batch\",\"item\":[]}]}")]
    public void Read_EmptyOrPreviouslyIssuedEmptyDirectory_ReturnsNoLinks(
        string json
    )
    {
        // Arrange
        var wire = Parse(json);

        // Act
        var links = ScimCompletionDirectory.Read(wire, s_directory, "batch");

        // Assert
        Assert.Empty(links);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"linkset\":null}")]
    [InlineData("{\"linkset\":[],\"linkset\":[]}")]
    [InlineData("{\"linkset\":[],\"totalResults\":1}")]
    [InlineData("{\"linkset\":[{\"anchor\":\"https://scim.example/elsewhere\",\"item\":[]}]}")]
    public void Read_InvalidEnvelopeOrForeignContext_ThrowsFormatException(
        string json
    )
    {
        // Arrange
        var wire = Parse(json);

        // Act
        var error = Record.Exception(() => ScimCompletionDirectory.Read(wire, s_directory, "batch"));

        // Assert
        Assert.IsType<FormatException>(error);
    }

    [Fact]
    public void Read_LinkMediaTypeInAnotherAsciiCase_ReturnsTheLink()
    {
        // Arrange
        var wire = JsonSerializer.SerializeToElement(DirectoryWithLinkType("Application/SecEvent+JWT"));

        // Act
        var links = ScimCompletionDirectory.Read(wire, s_directory, "Batch");

        // Assert
        Assert.Equal(new Uri(s_directory.AbsoluteUri + "/0"), links[0]);
    }

    [Fact]
    public void Read_TransactionInAnotherCase_ThrowsFormatException()
    {
        // Arrange
        var wire = JsonSerializer.SerializeToElement(DirectoryWithLinkType("Application/SecEvent+JWT"));

        // Act
        var error = Record.Exception(() => ScimCompletionDirectory.Read(wire, s_directory, "batch"));

        // Assert
        Assert.IsType<FormatException>(error);
    }

    [Fact]
    public void Read_LinkOfAnotherMediaType_ThrowsFormatException()
    {
        // Arrange
        var wire = JsonSerializer.SerializeToElement(DirectoryWithLinkType("application/jwt"));

        // Act
        var error = Record.Exception(() => ScimCompletionDirectory.Read(wire, s_directory, "Batch"));

        // Assert
        Assert.IsType<FormatException>(error);
    }

    [Fact]
    public void Read_OpaqueTargetsInAnotherOrder_FollowsTheExplicitOperationBindings()
    {
        // Arrange
        var bindings = Bindings();
        var wire = JsonSerializer.SerializeToElement(DirectoryWithOpaqueTargets(bindings));

        // Act
        var links = ScimCompletionDirectory.Read(wire, s_directory, "batch", bindings);

        // Assert
        Assert.Equal(3, links.Count);
        Assert.Equal(bindings[0], links[0]);
        Assert.Equal(bindings[1], links[1]);
        Assert.Equal(bindings[2], links[2]);
    }

    [Fact]
    public void Read_OpaqueTargetsWithoutBindings_ThrowsFormatException()
    {
        // Arrange
        var wire = JsonSerializer.SerializeToElement(DirectoryWithOpaqueTargets(Bindings()));

        // Act
        var error = Record.Exception(() => ScimCompletionDirectory.Read(wire, s_directory, "batch"));

        // Assert
        Assert.IsType<FormatException>(error);
    }

    [Fact]
    public void Read_OpaqueTargetsUnderRestrictedVisibility_ReturnsOnlyTheListedOperations()
    {
        // Arrange
        var bindings = Bindings();
        var directory = DirectoryWithOpaqueTargets(bindings);
        Items(directory)
            .RemoveAt(1);

        var wire = JsonSerializer.SerializeToElement(directory);

        // Act
        var links = ScimCompletionDirectory.Read(wire, s_directory, "batch", bindings);

        // Assert
        Assert.False(links.ContainsKey(0));
        Assert.Equal(bindings[2], links[2]);
        Assert.Equal(bindings[1], links[1]);
    }

    [Fact]
    public void Read_TargetOfAnotherOperation_ThrowsFormatException()
    {
        // Arrange
        var bindings = Bindings();
        var directory = DirectoryWithOpaqueTargets(bindings);
        var items = Items(directory);
        items.RemoveAt(1);
        Assert
            .IsType<JsonNode>(items[0], exactMatch: false)["href"] = bindings[1].AbsoluteUri;

        var wire = JsonSerializer.SerializeToElement(directory);

        // Act
        var error = Record.Exception(() => ScimCompletionDirectory.Read(wire, s_directory, "batch", bindings));

        // Assert
        Assert.IsType<FormatException>(error);
    }

    [Fact]
    public void Read_TwoOperationsBoundToOneTarget_ThrowsArgumentException()
    {
        // Arrange
        var bindings = Bindings();
        var wire = JsonSerializer.SerializeToElement(DirectoryWithOpaqueTargets(bindings));
        bindings[0] = bindings[1];

        // Act
        var error = Record.Exception(() => ScimCompletionDirectory.Read(wire, s_directory, "batch", bindings));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [InlineData("href", "\"https://scim.example/unrelated\"")]
    [InlineData("type", "false")]
    [InlineData("scim-original-index", "[\"7\"]")]
    [InlineData("scim-transaction", "[\"other:0\"]")]
    public void Read_AmbiguousTargetMember_ThrowsFormatException(
        string name,
        string value
    )
    {
        // Arrange
        var encoded = ScimCompletionDirectory
            .Write(s_directory, "batch", [0])
            .ToJsonString();

        var key = JsonSerializer.Serialize(name) + ":";
        var wire = Parse(encoded.Replace(key, key + value + "," + key, StringComparison.Ordinal));

        // Act
        var error = Record.Exception(() => ScimCompletionDirectory.Read(wire, s_directory, "batch"));

        // Assert
        Assert.IsType<FormatException>(error);
    }

    private static JsonElement Parse(
        string json
    )
    {
        using var document = JsonDocument.Parse(json);

        return document.RootElement.Clone();
    }

    private static JsonObject DirectoryWithLinkType(
        string type
    )
    {
        var directory = ScimCompletionDirectory.Write(s_directory, "Batch", [0]);
        Assert
            .IsType<JsonNode>(
                Assert
                    .IsType<JsonNode>(
                        Assert
                            .IsType<JsonNode>(
                                Assert
                                    .IsType<JsonNode>(directory["linkset"], exactMatch: false)[0],
                                exactMatch: false)["item"],
                        exactMatch: false)[0],
                exactMatch: false)["type"] = type;

        return directory;
    }

    private static Dictionary<int, Uri> Bindings() => new()
    {
        [0] = new Uri("https://scim.example/results/result-a"),
        [1] = new Uri("https://scim.example/results/result-b"),
        [2] = new Uri("https://scim.example/results/result-c"),
    };

    private static JsonObject DirectoryWithOpaqueTargets(
        Dictionary<int, Uri> bindings
    )
    {
        var directory = ScimCompletionDirectory.Write(s_directory, "batch", [2, 0, 1]);
        foreach (var item in Items(directory))
        {
            var index = int.Parse(
                Assert
                    .IsType<JsonNode>(
                        Assert
                            .IsType<JsonNode>(
                                Assert
                                    .IsType<JsonNode>(item, exactMatch: false)["scim-original-index"],
                                exactMatch: false)[0],
                        exactMatch: false)
                    .GetValue<string>(),
                CultureInfo.InvariantCulture);

            item["href"] = bindings[index].AbsoluteUri;
        }

        return directory;
    }

    private static JsonArray Items(
        JsonObject directory
    ) => Assert
        .IsType<JsonNode>(
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(directory["linkset"], exactMatch: false)[0],
                    exactMatch: false)["item"],
            exactMatch: false)
        .AsArray();
}
