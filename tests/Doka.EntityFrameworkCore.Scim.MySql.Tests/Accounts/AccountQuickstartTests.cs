using System.Text.Json.Nodes;

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests.Accounts;

public sealed partial class AccountQuickstartTests
{
    private readonly MySqlServer _server;

    public AccountQuickstartTests(
        MySqlServer server
    )
    {
        _server = server;
    }

    private static ScimResourceInput Input(
        ScimResourceTypeDefinition type,
        JsonObject fields
    )
    {
        fields["schemas"] = new JsonArray(type.BaseSchema.Id);
        return ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(fields), type);
    }

    private static string IdOf(
        ScimResourceSnapshot snapshot
    ) => snapshot
            .Resource
            .GetProperty("id")
            .GetString()
        ?? throw new InvalidOperationException("The resource has no id.");
}
