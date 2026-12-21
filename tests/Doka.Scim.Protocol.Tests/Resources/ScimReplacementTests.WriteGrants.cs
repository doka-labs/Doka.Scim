using System.Text.Json;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Resources;

namespace Doka.Scim.Protocol.Tests.Resources;

/// <summary>
/// A replacement under field grants: an omitted field the caller may write is removed, as RFC 7644 section 3.5.1
/// replaces the resource; only what the caller cannot write keeps its stored value.
/// </summary>
public sealed partial class ScimReplacementTests
{
    private static readonly JsonElement s_groupWithMember = JsonSerializer.SerializeToElement(
        new
        {
            displayName = "Readers",
            members = new[]
            {
                new
                {
                    value = "user-1",
                    type = "User",
                },
            },
        });

    [Fact]
    public void BuildDraft_OmittedMembersUnderAGrantOfMembersValue_RemovesTheMembers()
    {
        // Act
        var desired = DraftGroup((_, path) => path is "displayName" or "members.value");

        // Assert
        Assert.False(desired.TryGetProperty("members", out _));
    }

    [Fact]
    public void BuildDraft_OmittedMembersWithoutAnyMembersGrant_KeepsTheMembers()
    {
        // Act
        var desired = DraftGroup((_, path) => path == "displayName");

        // Assert
        Assert.Equal(
            "user-1",
            desired
                .GetProperty("members")[0]
                .GetProperty("value")
                .GetString());
    }

    [Fact]
    public void BuildDraft_OmittedNameUnderAGrantOfOneSubAttribute_KeepsOnlyTheUnwritableSubAttribute()
    {
        // Arrange
        var type = ScimIdentityResourceTypes.User;
        var old = JsonSerializer.SerializeToElement(
            new
            {
                userName = "casey",
                name = new
                {
                    givenName = "Casey",
                    familyName = "Kept",
                },
            });

        var input = ScimResourceInputValidator.Parse(
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"casey"}"""u8.ToArray(),
            type);

        // Act
        var desired = ScimReplacement.BuildDraft(
                old,
                type,
                input,
                new ScimFilterEvaluator(),
                null,
                null,
                null,
                (_, path) => path is "userName" or "name.givenName")
            .WritableAttributes;

        // Assert
        var name = desired.GetProperty("name");
        Assert.Equal(
            ("Kept", false),
            (name
                .GetProperty("familyName")
                .GetString(), name.TryGetProperty("givenName", out _)));
    }

    private static JsonElement DraftGroup(
        Func<string, string, bool> canWrite
    )
    {
        var type = ScimIdentityResourceTypes.Group;
        var input = ScimResourceInputValidator.Parse(
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],"displayName":"Readers"}"""u8.ToArray(),
            type);

        return ScimReplacement.BuildDraft(
                s_groupWithMember,
                type,
                input,
                new ScimFilterEvaluator(),
                null,
                null,
                null,
                canWrite)
            .WritableAttributes;
    }
}
