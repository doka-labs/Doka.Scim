using Doka.Scim.Protocol.Patch;

namespace Doka.Scim.Accounts.Integrations;

public static partial class DirectoryExamples
{
    private const string RoomExtension = "urn:example:params:scim:schemas:extension:room:2.0:Room";

    /// <summary>
    ///     Creates a custom resource, patches its registered extension and searches the typed SCIM store directly.
    /// </summary>
    public static async Task CustomAsync(
        DemoEngine engine,
        string database,
        CancellationToken cancellationToken
    )
    {
        var type = CreateRoomType();
        await using var host = Store(engine, database)
            .BuildServiceProvider(
                new ServiceProviderOptions
                {
                    ValidateScopes = true,
                    ValidateOnBuild = true,
                });

        await using (var setup = host.CreateAsyncScope())
        {
            await IntegrationModels
                .CreateTablesAsync(setup.ServiceProvider.GetRequiredService<DemoStore>(), true, cancellationToken)
                .ConfigureAwait(false);
        }

        string id;
        await using (var create = host.CreateAsyncScope())
        {
            var room = await create
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .CreateAsync(IntegrationModels.Subject(), type, CreateRoomInput(type), cancellationToken)
                .ConfigureAwait(false);

            id = room
                    .Resource
                    .GetProperty("id")
                    .GetString()
                ?? throw new InvalidOperationException("The created room has no id.");
        }

        const string path = RoomExtension + ":capacity";
        await using (var update = host.CreateAsyncScope())
        {
            await update
                .ServiceProvider
                .GetRequiredService<IScimResourceService>()
                .PatchAsync(
                    IntegrationModels.Subject(),
                    type,
                    id,
                    ScimPatchParser.ParseElement(CreateCapacityPatch(path), type),
                    null,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        await using var read = host.CreateAsyncScope();
        if (!ScimFilterParser.TryParse(path + " ge 10", out var filter, out _))
        {
            throw new InvalidOperationException("The registered room query is invalid.");
        }

        var page = await read
            .ServiceProvider
            .GetRequiredService<IScimIdentitySearch>()
            .SearchAsync(CreateRoomQuery(type, filter, path), cancellationToken)
            .ConfigureAwait(false);

        if (!IsExpectedRoom(page, id))
        {
            throw new InvalidOperationException("The typed room query returned an unexpected resource.");
        }
    }

    private static ScimResourceTypeDefinition CreateRoomType() => new(
        "Room",
        "/Rooms",
        new ScimSchemaDefinition(
            "urn:example:params:scim:schemas:core:2.0:Room",
            "Room",
            [new ScimAttributeDefinition("label", ScimAttributeType.Text, required: true)]),
        [
            new ScimSchemaExtension(
                new ScimSchemaDefinition(
                    RoomExtension,
                    "Capacity",
                    [new ScimAttributeDefinition("capacity", ScimAttributeType.WholeNumber)]),
                false),
        ]);

    private static ScimResourceInput CreateRoomInput(
        ScimResourceTypeDefinition type
    )
    {
        var body = new JsonObject
        {
            ["schemas"] = new JsonArray(type.BaseSchema.Id, RoomExtension),
            ["label"] = "Workshop",
            [RoomExtension] = new JsonObject { ["capacity"] = 4 },
        };

        return ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(body), type);
    }

    private static JsonElement CreateCapacityPatch(
        string path
    ) => JsonSerializer.SerializeToElement(
        new
        {
            schemas = new[] { ScimMessageUris.PatchOp },
            Operations = new[]
            {
                new
                {
                    op = "replace",
                    path,
                    value = 12,
                },
            },
        });

    private static ScimIdentitySearchRequest CreateRoomQuery(
        ScimResourceTypeDefinition type,
        ScimFilter filter,
        string path
    ) => new(
        IntegrationModels.Subject(),
        type,
        filter,
        path,
        false,
        1,
        10,
        true,
        null,
        (_, _) => true,
        null,
        CanReadSchema: _ => true);

    private static bool IsExpectedRoom(
        ScimIdentityPage page,
        string id
    ) => page.TotalResults == 1
        && page.Resources.Single()
            .Id
        == id
        && page.Snapshots is [var snapshot]
        && snapshot
            .Resource
            .GetProperty(RoomExtension)
            .GetProperty("capacity")
            .GetInt32()
        == 12;
}
