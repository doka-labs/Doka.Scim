using System.Text.Json;
using Doka.Scim.Protocol.Channels;
using Doka.Scim.Protocol.Provisioning;

namespace Doka.Scim.Protocol.Tests.Channels;

/// <summary>
///     Grants, ranks and field changes take two spellings of a type value for the same one exactly when the
///     <c>type</c> sub-attribute compares them as equal.
/// </summary>
public sealed class ScimChannelTypeValueTests
{
    private const string Schema = "urn:example:params:scim:schemas:Site";

    private static readonly ScimResourceTypeDefinition s_site = new(
        "Site",
        "/Sites",
        new ScimSchemaDefinition(Schema, "Site", [Rooms("folded", false), Rooms("exact", true)]));

    [Theory]
    [InlineData("folded", "Caf\u00e9", "Cafe\u0301", true)]
    [InlineData("folded", "Caf\u00e9", "CAFE\u0301", true)]
    [InlineData("folded", "Stra\u00dfe", "STRASSE", true)]
    [InlineData("folded", "Work", "wor\u212a", true)]
    [InlineData("folded", "Caf\u00e9", "Cafe", false)]
    [InlineData("exact", "Cafe", "Cafe", true)]
    [InlineData("exact", "Cafe", "CAFE", false)]
    [InlineData("exact", "Caf\u00e9", "Cafe\u0301", false)]
    public void Fields_AnotherSpellingOfAGrantedTypeValue_FollowsTheEqualityOfTheType(
        string attribute,
        string granted,
        string asked,
        bool same
    )
    {
        // Arrange
        var fields = Fields(Writer("hr", Path(attribute, granted), 7));

        // Act
        var rights = (fields.CanRead("hr", s_site, Schema, Path(attribute, asked)),
            fields.CanWrite("hr", s_site, Schema, Path(attribute, asked)),
            fields.Rank("hr", s_site, Schema, Path(attribute, asked)));

        var types = fields.ElementTypes("hr", s_site, Schema, attribute, true);

        // Assert
        Assert.Equal((same, same, same ? 7 : null), rights);
        Assert.Equal(same, types?.Contains(asked));
    }

    [Theory]
    [InlineData("folded", "Caf\u00e9", "Cafe\u0301", 1)]
    [InlineData("folded", "Cafe", "CAFE", 1)]
    [InlineData("exact", "Cafe", "CAFE", 0)]
    [InlineData("exact", "Caf\u00e9", "Cafe\u0301", 0)]
    public void Compile_TwoWritersOfTwoSpellingsWithoutRanks_ReportsOnlyOneTypeValue(
        string attribute,
        string first,
        string second,
        int reported
    )
    {
        // Act
        var errors = Errors(Writer("hr", Path(attribute, first)), Writer("file", Path(attribute, second)));

        // Assert
        Assert.Equal(reported, errors.Count);
    }

    [Theory]
    [InlineData("folded", "Caf\u00e9", "Cafe\u0301", 1)]
    [InlineData("folded", "Stra\u00dfe", "STRASSE", 1)]
    [InlineData("folded", "Cafe", "Bar", 2)]
    [InlineData("exact", "Cafe", "CAFE", 2)]
    [InlineData("exact", "Caf\u00e9", "Cafe\u0301", 2)]
    public void Read_AnotherSpellingOfTheTypeValue_ChangesOneFieldPerTypeValue(
        string attribute,
        string before,
        string after,
        int fields
    )
    {
        // Act
        var changes = ScimChannelFieldChanges.Read(s_site, Resource(attribute, before), Resource(attribute, after));

        // Assert
        Assert.Equal(fields, changes.Count);
    }

    // WHY: The stored path of a field is parsed again for its grants and serves as the selector of a removal, so the
    // path must lead back to itself. These values change more than their case when their key is formed.
    [Theory]
    [InlineData("\u0345")]
    [InlineData("\u1fc3")]
    [InlineData("\u0130")]
    [InlineData("\u00df")]
    [InlineData("\u1e9e\u0323\u0307")]
    [InlineData("say \"hi\"]")]
    [InlineData("")]
    public void FieldPath_KeyOfATypeValue_LeadsBackToTheSameField(
        string typeValue
    )
    {
        // Arrange
        Assert.True(s_site.BaseSchema.TryGetAttribute("folded", out var attribute));
        var path = ScimChannelElements.FieldPath(attribute, ScimChannelElements.Key(attribute, typeValue));
        var fields = Fields(Writer("hr", Path("folded", typeValue), 7));

        // Act
        var stored = JsonSerializer.Deserialize<string>(path["folded[type eq ".Length..^1]);

        // Assert
        Assert.Equal(path, ScimChannelElements.FieldPath(attribute, ScimChannelElements.Key(attribute, stored)));
        Assert.Equal(7, fields.Rank("hr", s_site, Schema, path));
    }

    private static ScimAttributeDefinition Rooms(
        string name,
        bool caseExact
    ) => new(
        name,
        ScimAttributeType.Complex,
        multiValued: true,
        subAttributes:
        [
            new ScimAttributeDefinition("type", ScimAttributeType.Text, caseExact: caseExact),
            new ScimAttributeDefinition("value", ScimAttributeType.Text),
        ]);

    private static string Path(
        string attribute,
        string typeValue
    ) => attribute + "[type eq " + JsonSerializer.Serialize(typeValue) + "]";

    private static JsonElement Resource(
        string attribute,
        string type
    ) => JsonSerializer.SerializeToElement(
        new Dictionary<string, object>(StringComparer.Ordinal)
        {
            [attribute] = new[]
            {
                new
                {
                    type,
                    value = "1",
                },
            },
        });

    private static ScimChannel Writer(
        string id,
        string path,
        int? rank = null
    )
    {
        Dictionary<string, int> ranks = new(StringComparer.Ordinal);
        if (rank is { } value)
        {
            ranks.Add(path, value);
        }

        return ScimChannelTesting.Channel(
            id,
            ScimChannelOperations.Read | ScimChannelOperations.Patch,
            new ScimChannelResourceGrant(s_site.Name, [path], [path], ranks));
    }

    private static List<string> Errors(
        params ScimChannel[] channels
    )
    {
        List<string> errors = [];
        _ = ScimChannelCompiler.Compile(Entries(channels), errors);

        return errors;
    }

    private static ScimChannelTenantFields Fields(
        ScimChannel channel
    )
    {
        List<string> errors = [];
        var entries = ScimChannelCompiler.Compile(Entries(channel), errors);
        Assert.Empty(errors);

        return new ScimChannelTenantFields(
            entries
                .Select(entry => new ScimChannelEntry(entry.Channel, entry.Policy))
                .ToList());
    }

    private static List<(ScimResourceCatalog Catalog, ScimChannel Channel)> Entries(
        params ScimChannel[] channels
    )
    {
        var catalog = new ScimResourceCatalog([s_site]);

        return channels
            .Select(channel => (catalog, channel))
            .ToList();
    }
}
