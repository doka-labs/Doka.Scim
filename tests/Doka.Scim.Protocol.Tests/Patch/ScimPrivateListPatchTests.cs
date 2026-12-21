using System.Text;
using System.Text.Json;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Patch;

namespace Doka.Scim.Protocol.Tests.Patch;

public sealed class ScimPrivateListPatchTests
{
    private const string AddPrivateContact =
        """{"op":"add","path":"privateContacts","value":[{"value":"west","note":"one"}]}""";

    private const string ReplacePrivateContactNote =
        """{"op":"replace","path":"privateContacts[value eq \"west\"].note","value":"two"}""";

    private const string VisibleContacts =
        """{"schemas":["urn:example:badge"],"contacts":[{"value":"old"},{"value":"keep"}]}""";

    private const string DropOldContact = """{"op":"remove","path":"contacts[value eq \"old\"]"}""";

    private const string EditBySecret =
        """{"op":"replace","path":"contacts[secret eq \"fixture\"].note","value":"first"}""";

    private const string ProfileWithoutCodes = """{"schemas":["urn:example:badge"],"profile":{"label":"keep"}}""";

    private const string RemoveWestCode = """{"op":"remove","path":"profile.codes[value eq \"west\"]"}""";

    private static readonly string[] s_codes = ["west", "east"];

    private static readonly ScimResourceTypeDefinition s_type = new(
        "Badge",
        "/Badges",
        new ScimSchemaDefinition(
            "urn:example:badge",
            "Badge",
            [
                new ScimAttributeDefinition(
                    "privateContacts",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    returned: ScimReturned.Never,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("value", ScimAttributeType.Text),
                        new ScimAttributeDefinition("note", ScimAttributeType.Text),
                    ]),
                new ScimAttributeDefinition(
                    "profile",
                    ScimAttributeType.Complex,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("label", ScimAttributeType.Text),
                        new ScimAttributeDefinition(
                            "codes",
                            ScimAttributeType.Text,
                            multiValued: true,
                            returned: ScimReturned.Never),
                    ]),
                new ScimAttributeDefinition(
                    "contacts",
                    ScimAttributeType.Complex,
                    multiValued: true,
                    subAttributes:
                    [
                        new ScimAttributeDefinition("value", ScimAttributeType.Text),
                        new ScimAttributeDefinition("note", ScimAttributeType.Text),
                        new ScimAttributeDefinition("secret", ScimAttributeType.Text, returned: ScimReturned.Never),
                    ]),
            ]));

    [Fact]
    public void ApplyWithProtectedValues_ReplacementOfASelectedPrivateRecord_DropsOnlyTheMatchedOwnersOmittedValues()
    {
        // Arrange
        const string replace =
            """{"op":"replace","path":"privateContacts[value eq \"west\"]","value":{"value":"west"}}""";

        var prior = Element("""[{"value":"west","note":"removed"},{"value":"east","note":"retained"}]""");

        // Act
        var result = Apply(replace, _ => prior, (_, path) => path is "privateContacts" or "privateContacts.value");

        // Assert
        Assert.False(result.Resource.TryGetProperty("privateContacts", out _));
        var payload = Assert
            .Single(result.GetWriteOnlyValues())
            .GetValue();

        Assert.False(
            payload[0]
                .TryGetProperty("note", out _));

        Assert.Equal(
            "retained",
            payload[1]
                .GetProperty("note")
                .GetString());
    }

    [Fact]
    public void ApplyWithProtectedValues_WholeAddToAPrivateList_AppendsWithoutReadingTheStoredValue()
    {
        // Arrange
        var stored = RetainedEastContact();

        // Act
        var first = Apply(AddPrivateContact, stored.Read);

        // Assert
        Assert.True(
            Assert.Single(first.GetWriteOnlyValues())
                .AppendsElements);

        Assert.Empty(stored.Pointers);
    }

    [Fact]
    public void ApplyWithProtectedValues_PrivateSelectorAfterAddWithoutAgreement_ThrowsForbiddenWithoutReading()
    {
        // Arrange
        var stored = RetainedEastContact();

        // Act
        var error = Record.Exception(() => Apply(AddPrivateContact + "," + ReplacePrivateContactNote, stored.Read));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(403, rejection.Status);
        Assert.Empty(stored.Pointers);
    }

    [Fact]
    public void ApplyWithProtectedValues_PrivateSelectorAfterAddWithAgreement_ReadsTheStoredValueOnce()
    {
        // Arrange
        var stored = RetainedEastContact();

        // Act
        var result = Apply(
            AddPrivateContact + "," + ReplacePrivateContactNote,
            stored.Read,
            (_, path) => path is "privateContacts" or "privateContacts.value");

        // Assert
        Assert.Equal("/privateContacts", Assert.Single(stored.Pointers));
        var merged = result
            .GetWriteOnlyValues()[1]
            .GetValue();

        Assert.Equal(
            "retained",
            merged[0]
                .GetProperty("note")
                .GetString());

        Assert.Equal(
            "two",
            merged[1]
                .GetProperty("note")
                .GetString());

        Assert.False(result.Resource.TryGetProperty("privateContacts", out _));
    }

    [Fact]
    public void ApplyWithProtectedValues_PrivateSelectorOfVisibleListWithoutAgreement_ThrowsForbiddenWithoutReading()
    {
        // Arrange
        var stored = new StoredValue(JsonSerializer.SerializeToElement("fixture"));

        // Act
        var error = Record.Exception(() => Apply(
            DropOldContact + "," + EditBySecret,
            stored.Read,
            null,
            VisibleContacts));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(403, rejection.Status);
        Assert.Empty(stored.Pointers);
    }

    [Fact]
    public void ApplyWithProtectedValues_PrivateSelectorsOfVisibleListWithAgreement_TrackSurvivingOwnerAndNewSecret()
    {
        // Arrange
        const string update = """{"op":"replace","path":"contacts[value eq \"keep\"].secret","value":"renewed"}""";
        const string again = """{"op":"replace","path":"contacts[secret eq \"renewed\"].note","value":"final"}""";
        var stored = new StoredValue(JsonSerializer.SerializeToElement("fixture"));

        // Act
        var result = Apply(
            string.Join(',', DropOldContact, EditBySecret, update, again),
            stored.Read,
            (_, _) => true,
            VisibleContacts);

        // Assert
        Assert.Equal("/contacts/1/secret", Assert.Single(stored.Pointers));
        var surviving = Assert.Single(
            result
                .Resource
                .GetProperty("contacts")
                .EnumerateArray());

        Assert.Equal(
            "final",
            surviving
                .GetProperty("note")
                .GetString());

        Assert.False(surviving.TryGetProperty("secret", out _));
        Assert.Equal(
            "/contacts/0/secret",
            Assert.Single(result.GetWriteOnlyValues())
                .Path);
    }

    [Fact]
    public void ApplyWithProtectedValues_PrivatePrimitiveChildListWithoutAgreement_ThrowsForbiddenWithoutReading()
    {
        // Arrange
        var stored = new StoredValue(JsonSerializer.SerializeToElement(s_codes));

        // Act
        var error = Record.Exception(() => Apply(
            RemoveWestCode,
            stored.Read,
            (_, path) => path != "profile.codes",
            ProfileWithoutCodes));

        // Assert
        var rejection = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(403, rejection.Status);
        Assert.Empty(stored.Pointers);
    }

    [Fact]
    public void ApplyWithProtectedValues_PrivatePrimitiveChildListWithAgreement_RewritesTheListAtItsOwnPointer()
    {
        // Arrange
        var stored = new StoredValue(JsonSerializer.SerializeToElement(s_codes));

        // Act
        var changed = Apply(RemoveWestCode, stored.Read, (_, _) => true, ProfileWithoutCodes);

        // Assert
        Assert.Equal("/profile/codes", Assert.Single(stored.Pointers));
        var assignment = Assert.Single(changed.GetWriteOnlyValues());
        Assert.Equal("/profile/codes", assignment.Path);
        Assert.Equal(
            "east",
            Assert
                .Single(
                    assignment
                        .GetValue()
                        .EnumerateArray())
                .GetString());

        Assert.False(
            changed
                .Resource
                .GetProperty("profile")
                .TryGetProperty("codes", out _));
    }

    private static StoredValue RetainedEastContact() => new(
        JsonSerializer.SerializeToElement(
            new[]
            {
                new
                {
                    value = "east",
                    note = "retained",
                },
            }));

    private static JsonElement Element(
        string json
    )
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static ScimPatchResult Apply(
        string ops,
        Func<string, JsonElement?> read,
        Func<string, string, bool>? canCompare = null,
        string current = """{"schemas":["urn:example:badge"]}"""
    )
    {
        using var resource = JsonDocument.Parse(current);
        var request = """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[""" + ops + "]}";

        return ScimPatchApplicator.ApplyWithProtectedValues(
            resource.RootElement,
            s_type,
            ScimPatchParser.Parse(Encoding.UTF8.GetBytes(request), s_type),
            new ScimFilterEvaluator(),
            read,
            canReadSelectorField: canCompare);
    }

    private sealed class StoredValue
    {
        private readonly JsonElement _value;

        public StoredValue(
            JsonElement value
        )
        {
            _value = value;
        }

        public List<string> Pointers { get; } = [];

        public JsonElement? Read(
            string pointer
        )
        {
            Pointers.Add(pointer);
            return _value;
        }
    }
}
