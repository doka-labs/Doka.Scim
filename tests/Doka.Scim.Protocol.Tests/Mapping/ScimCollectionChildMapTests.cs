using System.Text.Json;
using System.Text.Json.Serialization;
using Doka.Scim.Protocol.Mapping;

namespace Doka.Scim.Protocol.Tests.Mapping;

public sealed partial class ScimCollectionChildMapTests
{
    private const string Extension = "urn:example:directory";
    private const string Labels = Extension + ":contacts.label";
    private const string Numbers = Extension + ":contacts.numbers";

    private const string InitialContacts =
        """[{"label":"one","secret":"private"},{"concealed":"hidden"},{"label":"two"},{"label":"one"}]""";

    private const string RevisedContacts = """[{"label":"one"},{"secret":"new"},{"label":"two"},{"label":"one"}]""";

    private static readonly ScimResourceTypeDefinition s_type = new(
        "User",
        "/Users",
        ScimIdentitySchemas.User,
        [
            new ScimSchemaExtension(
                new ScimSchemaDefinition(
                    Extension,
                    "Directory",
                    [
                        new ScimAttributeDefinition(
                            "contacts",
                            ScimAttributeType.Complex,
                            multiValued: true,
                            subAttributes:
                            [
                                new ScimAttributeDefinition("label", ScimAttributeType.Text),
                                new ScimAttributeDefinition(
                                    "numbers",
                                    ScimAttributeType.WholeNumber,
                                    multiValued: true),
                                new ScimAttributeDefinition(
                                    "secret",
                                    ScimAttributeType.Text,
                                    requiresProtectedStorage: true),
                                new ScimAttributeDefinition(
                                    "concealed",
                                    ScimAttributeType.Text,
                                    returned: ScimReturned.Never),
                            ]),
                    ]),
                false),
        ]);

    [Fact]
    public void RequiredAttributes_ChildValuesAssignment_NamesTheSchemaTheListAndTheChild()
    {
        // Arrange
        var labels = new JoinedLabels();

        // Act
        var required = labels.Mapping.RequiredAttributes("Profile");

        // Assert
        Assert.Equal([(Extension, ""), (Extension, "contacts"), (Extension, "contacts.label")], required);
    }

    [Fact]
    public void Apply_ChildValuesAcrossItems_AssignsThemInDocumentOrder()
    {
        // Arrange
        var labels = new JoinedLabels();
        var account = new Account();

        // Act
        labels.Mapping.Apply(account, default, Document(InitialContacts), _ => true);

        // Assert
        Assert.Equal("one|two|one", account.Profile);
    }

    [Fact]
    public void Apply_OnlyUnselectedChildValuesChanged_DoesNotRunTheConverterAgain()
    {
        // Arrange
        var labels = new JoinedLabels();
        var account = new Account();
        var initial = Document(InitialContacts);
        labels.Mapping.Apply(account, default, initial, _ => true);

        // Act
        labels.Mapping.Apply(account, initial, Document(RevisedContacts), _ => true);

        // Assert
        Assert.Equal(1, labels.Calls);
    }

    [Fact]
    public void Apply_SelectedChildValuesChangedForAFieldNotGranted_DoesNotRunTheConverter()
    {
        // Arrange
        var labels = new JoinedLabels();
        var account = new Account();
        var initial = Document(InitialContacts);
        var revised = Document(RevisedContacts);
        labels.Mapping.Apply(account, default, initial, _ => true);
        labels.Mapping.Apply(account, initial, revised, _ => true);

        // Act
        labels.Mapping.Apply(account, revised, Document("""[{"label":"two"}]"""), _ => false);

        // Assert
        Assert.Equal(1, labels.Calls);
    }

    [Fact]
    public void Apply_EverySelectedChildValueRemoved_ClearsTheTargetWithoutRunningTheConverter()
    {
        // Arrange
        var labels = new JoinedLabels();
        var account = new Account();
        var initial = Document(InitialContacts);
        var revised = Document(RevisedContacts);
        labels.Mapping.Apply(account, default, initial, _ => true);
        labels.Mapping.Apply(account, initial, revised, _ => true);
        labels.Mapping.Apply(account, revised, Document("""[{"label":"two"}]"""), _ => false);

        // Act
        labels.Mapping.Apply(account, revised, Document("""[{"secret":"private"},{"label":null}]"""), _ => true);

        // Assert
        Assert.Null(account.Profile);
        Assert.Equal(1, labels.Calls);
    }

    [Fact]
    public void Reconcile_TargetClearedBefore_AssignsTheSelectedChildValuesAgain()
    {
        // Arrange
        var labels = new JoinedLabels();
        var account = new Account();
        var initial = Document(InitialContacts);
        var revised = Document(RevisedContacts);
        labels.Mapping.Apply(account, default, initial, _ => true);
        labels.Mapping.Apply(account, initial, revised, _ => true);
        labels.Mapping.Apply(account, revised, Document("""[{"label":"two"}]"""), _ => false);
        labels.Mapping.Apply(account, revised, Document("""[{"secret":"private"},{"label":null}]"""), _ => true);

        // Act
        labels.Mapping.Reconcile(account, "Profile", initial, _ => true);

        // Assert
        Assert.Equal("one|two|one", account.Profile);
    }

    [Fact]
    public void Compute_MultiValuedChildAcrossItems_KeepsItemBoundariesAndSkipsEmptyItems()
    {
        // Arrange
        var map = NumberGroupsKeptOnRemoval();
        var body = Document("""[{"numbers":[2,1]},{"numbers":[]},{"numbers":[3]}]""");

        // Act
        var computed = map.Compute("Profile", body);

        // Assert
        Assert.Equal("2,1|3", computed.GetString());
    }

    [Fact]
    public void Apply_SourceListEmptiedUnderKeepOnRemoval_KeepsTheAssignedValue()
    {
        // Arrange
        var map = NumberGroupsKeptOnRemoval();
        var body = Document("""[{"numbers":[2,1]},{"numbers":[]},{"numbers":[3]}]""");
        var account = new Account();
        map.ApplyComputed(account, "Profile", map.Compute("Profile", body));

        // Act
        map.Apply(account, body, Document("[]"), _ => true);

        // Assert
        Assert.Equal("2,1|3", account.Profile);
    }

    [Fact]
    public void Compute_EmptySourceList_ReturnsUndefined()
    {
        // Arrange
        var map = NumberGroupsKeptOnRemoval();

        // Act
        var computed = map.Compute("Profile", Document("[]"));

        // Assert
        Assert.Equal(JsonValueKind.Undefined, computed.ValueKind);
    }

    [Fact]
    public void Apply_ChildValueInAnInvalidFormat_ThrowsValueFreeInvalidValueAndKeepsTheTarget()
    {
        // Arrange
        var projection = Map()
            .ConvertValues<Guid, string?>(
                Labels,
                row => row.Profile,
                ids => ids[0]
                    .ToString())
            .Compile();

        var row = new Account { Profile = "original" };

        // Act
        var error = Record.Exception(() => projection.Apply(
            row,
            default,
            Document("""[{"label":"sensitive-input"}]"""),
            _ => true));

        // Assert
        var protocolError = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal((400, "invalidValue"), (protocolError.Status, protocolError.ScimType));
        Assert.DoesNotContain("sensitive-input", protocolError.ToString(), StringComparison.Ordinal);
        Assert.Equal("original", row.Profile);
    }

    private static JsonElement Document(
        string body
    ) => JsonSerializer.SerializeToElement(
        new Dictionary<string, object>
        {
            [Extension] = new { contacts = JsonSerializer.Deserialize<JsonElement>(body) },
        });

    private static ScimProfileMap<Account> Map() => new(s_type, "custom-profile", "v2");

    private static ScimProfileProjection<Account> NumberGroupsKeptOnRemoval() => Map()
        .ConvertValues<int[], string?>(
            Numbers,
            row => row.Profile,
            numbers => string.Join("|", numbers.Select(group => string.Join(",", group))),
            keepOnRemoval: true)
        .Compile();

    /// <summary>Joins the labels of all contacts and counts how often the converter ran.</summary>
    private sealed class JoinedLabels
    {
        internal JoinedLabels()
        {
            Mapping = Map()
                .ConvertValues<string, string?>(
                    Labels,
                    row => row.Profile,
                    labels =>
                    {
                        Calls++;
                        return string.Join("|", labels);
                    })
                .Compile();
        }

        internal int Calls { get; private set; }

        internal ScimProfileProjection<Account> Mapping { get; }
    }

    [JsonConverter(typeof(LabelConverter))]
    private sealed record Label(string Text);

    private sealed class LabelConverter : JsonConverter<Label>
    {
        public override Label Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options
        ) => new(Assert.IsType<string>(reader.GetString(), exactMatch: false));

        public override void Write(
            Utf8JsonWriter writer,
            Label value,
            JsonSerializerOptions options
        ) => writer.WriteStringValue(value.Text);
    }

    private sealed class Account
    {
        public string? Profile { get; init; }
    }
}
