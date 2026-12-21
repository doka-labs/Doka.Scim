namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string EmployeeSchema = "urn:example:employee-keys";
    private const string EmployeeField = "EmployeeKey";
    private const string EmployeeActor = "employee-key";
    private const string EmployeeUsers = "/employee-keys/Users";

    private static readonly ScimResourceTypeDefinition s_employeeKeyUser = new(
        "User",
        "/Users",
        ScimIdentitySchemas.User,
        [
            new ScimSchemaExtension(
                new ScimSchemaDefinition(
                    EmployeeSchema,
                    "Staff",
                    [
                        new ScimAttributeDefinition(
                            EmployeeField,
                            ScimAttributeType.Text,
                            required: true,
                            mutability: ScimMutability.ReadOnly,
                            returned: ScimReturned.Always),
                        new ScimAttributeDefinition(
                            "privateCode",
                            ScimAttributeType.Text,
                            mutability: ScimMutability.ReadOnly,
                            returned: ScimReturned.Never),
                        new ScimAttributeDefinition(
                            "profile",
                            ScimAttributeType.Complex,
                            mutability: ScimMutability.ReadOnly,
                            subAttributes:
                            [
                                new ScimAttributeDefinition("label", ScimAttributeType.Text),
                                new ScimAttributeDefinition(
                                    "stamp",
                                    ScimAttributeType.Text,
                                    returned: ScimReturned.Never),
                            ]),
                    ]),
                true),
        ]);

    private bool _generateEmployeeKey;

    private sealed class EmployeeKeyGenerator : IScimReadOnlyAttributeGenerator<HostContext>
    {
        public Task<IReadOnlyDictionary<string, JsonElement>> GenerateAsync(
            HostContext context,
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string resourceId,
            JsonElement submitted,
            CancellationToken cancellationToken
        )
        {
            if (!ReferenceEquals(s_employeeKeyUser, type))
            {
                throw new InvalidOperationException("The arranged step used another instance.");
            }

            if (submitted.TryGetProperty(EmployeeSchema, out var fields)
                && fields.TryGetProperty(EmployeeField, out _))
            {
                throw new InvalidOperationException("An arranged precondition does not hold.");
            }

            IReadOnlyDictionary<string, JsonElement> generated = new Dictionary<string, JsonElement>
            {
                ["/" + EmployeeSchema + "/" + EmployeeField] =
                    JsonSerializer.SerializeToElement("staff-" + resourceId),
            };

            return Task.FromResult(generated);
        }
    }

    public sealed partial class GeneratedEmployeeKeyTests
    {
        private const string ForgedUser = """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User","urn:example:employee-keys"],
             "userName":"mira","urn:example:employee-keys":{"EmployeeKey":"forged"}}
            """;

        [Fact]
        public async Task PostUser_ForgedGeneratedKey_StoresTheGeneratedKey()
        {
            // Arrange
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = new ScimIdentityJourneyTests { _generateEmployeeKey = true };
            await host.InitializeAsync();

            // Act
            using var create = await host.SendAsync(
                HttpMethod.Post,
                EmployeeUsers,
                EmployeeActor,
                ForgedUser,
                cancellationToken);

            // Assert
            Assert.Equal(HttpStatusCode.Created, create.StatusCode);
            using var result = await ReadAsync(create, cancellationToken);
            AssertEmployeeKey(
                result.RootElement,
                "staff-"
                + result
                    .RootElement
                    .GetProperty("id")
                    .GetString());
        }

        [Fact]
        public async Task PutUser_ForgedGeneratedKey_ReplacesTheUserAndKeepsTheGeneratedKey()
        {
            // Arrange
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = new ScimIdentityJourneyTests { _generateEmployeeKey = true };
            await host.InitializeAsync();
            var (path, expected) = await CreateEmployeeAsync(host, cancellationToken);

            // Act
            using var put = await host.SendAsync(
                HttpMethod.Put,
                path,
                EmployeeActor,
                ForgedUser.Replace("mira", "eva", StringComparison.Ordinal),
                cancellationToken);

            // Assert
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
            using var replaced = await ReadAsync(put, cancellationToken);
            Assert.Equal(
                "eva",
                replaced
                    .RootElement
                    .GetProperty("userName")
                    .GetString());

            AssertEmployeeKey(replaced.RootElement, expected);
        }

        [Fact]
        public async Task PatchUser_OtherAttribute_KeepsTheGeneratedKey()
        {
            // Arrange
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = new ScimIdentityJourneyTests { _generateEmployeeKey = true };
            await host.InitializeAsync();
            var (path, expected) = await CreateEmployeeAsync(host, cancellationToken);

            // Act
            using var patch = await host.SendAsync(
                HttpMethod.Patch,
                path,
                EmployeeActor,
                """
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace",
                "path":"displayName","value":"Eva"}]}
                """,
                cancellationToken);

            // Assert
            Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
            using var modified = await ReadAsync(patch, cancellationToken);
            AssertEmployeeKey(modified.RootElement, expected);
        }

        [Fact]
        public async Task PatchUser_GeneratedKey_Returns400Mutability()
        {
            // Arrange
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = new ScimIdentityJourneyTests { _generateEmployeeKey = true };
            await host.InitializeAsync();
            var (path, _) = await CreateEmployeeAsync(host, cancellationToken);

            // Act
            using var immutable = await host.SendAsync(
                HttpMethod.Patch,
                path,
                EmployeeActor,
                """
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace",
                "path":"urn:example:employee-keys:EmployeeKey","value":"forged"}]}
                """,
                cancellationToken);

            // Assert
            Assert.Equal(HttpStatusCode.BadRequest, immutable.StatusCode);
            using var error = await ReadAsync(immutable, cancellationToken);
            Assert.Equal(
                "mutability",
                error
                    .RootElement
                    .GetProperty("scimType")
                    .GetString());
        }

        [Fact]
        public async Task GetUser_OnlyIdSelected_StillReturnsTheAlwaysReturnedKey()
        {
            // Arrange
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = new ScimIdentityJourneyTests { _generateEmployeeKey = true };
            await host.InitializeAsync();
            var (path, expected) = await CreateEmployeeAsync(host, cancellationToken);

            // Act
            using var get = await host.SendAsync(
                HttpMethod.Get,
                path + "?attributes=id",
                EmployeeActor,
                cancellationToken);

            // Assert
            Assert.Equal(HttpStatusCode.OK, get.StatusCode);
            using var stored = await ReadAsync(get, cancellationToken);
            AssertEmployeeKey(stored.RootElement, expected);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task GetUsers_EmployeeKeyFilter_FindsOnlyTheGeneratedValue(
            bool generatedValue
        )
        {
            // Arrange
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = new ScimIdentityJourneyTests { _generateEmployeeKey = true };
            await host.InitializeAsync();
            var (_, expected) = await CreateEmployeeAsync(host, cancellationToken);
            var filterValue = generatedValue
                ? expected
                : "forged";

            var filter = Uri.EscapeDataString(EmployeeSchema + ":" + EmployeeField + " eq \"" + filterValue + "\"");

            // Act
            using var search = await host.SendAsync(
                HttpMethod.Get,
                EmployeeUsers + "?startIndex=1&filter=" + filter,
                EmployeeActor,
                cancellationToken);

            // Assert
            Assert.Equal(HttpStatusCode.OK, search.StatusCode);
            using var page = await ReadAsync(search, cancellationToken);
            Assert.Equal(
                generatedValue
                    ? 1
                    : 0,
                page
                    .RootElement
                    .GetProperty("totalResults")
                    .GetInt32());

            Assert.All(
                page
                    .RootElement
                    .GetProperty("Resources")
                    .EnumerateArray(),
                resource => AssertEmployeeKey(resource, expected));
        }

        [Fact]
        public async Task GetUser_KeyHiddenFromTheCaller_OmitsTheGeneratedKey()
        {
            // Arrange
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = new ScimIdentityJourneyTests { _generateEmployeeKey = true };
            await host.InitializeAsync();
            var (path, _) = await CreateEmployeeAsync(host, cancellationToken);
            host.App.Services.GetRequiredService<Access>()
                .HiddenResponseField = EmployeeField;

            // Act
            using var denied = await host.SendAsync(HttpMethod.Get, path, EmployeeActor, cancellationToken);

            // Assert
            Assert.Equal(HttpStatusCode.OK, denied.StatusCode);
            using var restricted = await ReadAsync(denied, cancellationToken);
            Assert.False(
                restricted.RootElement.TryGetProperty(EmployeeSchema, out var fields)
                && fields.TryGetProperty(EmployeeField, out _));
        }

        [Fact]
        public async Task PostUser_RequiredKeyWithoutGenerator_Returns503WithoutPersistentRows()
        {
            // Arrange
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = new ScimIdentityJourneyTests();
            await host.InitializeAsync();

            // Act
            using var create = await host.SendAsync(
                HttpMethod.Post,
                EmployeeUsers,
                EmployeeActor,
                ForgedUser,
                cancellationToken);

            // Assert
            Assert.Equal(HttpStatusCode.ServiceUnavailable, create.StatusCode);
            using var error = await ReadAsync(create, cancellationToken);
            Assert.Equal(
                "503",
                error
                    .RootElement
                    .GetProperty("status")
                    .GetString());

            await using var scope = host.App.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<HostContext>();
            Assert.False(
                await db
                    .Set<ScimUser>()
                    .AnyAsync(cancellationToken));

            Assert.False(
                await db
                    .Set<ScimResourceRecord>()
                    .AnyAsync(cancellationToken));

            Assert.False(
                await db
                    .Set<ScimAttributeRecord>()
                    .AnyAsync(cancellationToken));

            Assert.False(
                await db
                    .Set<ScimAttributeClaim>()
                    .AnyAsync(cancellationToken));

            Assert.False(
                await db
                    .Set<ScimJournalEntry>()
                    .AnyAsync(cancellationToken));

            Assert.False(
                await db
                    .Set<ScimDeliveryMessage>()
                    .AnyAsync(cancellationToken));
        }

        private static async Task<(string Path, string Expected)> CreateEmployeeAsync(
            ScimIdentityJourneyTests host,
            CancellationToken cancellationToken
        )
        {
            using var create = await host.SendAsync(
                HttpMethod.Post,
                EmployeeUsers,
                EmployeeActor,
                ForgedUser,
                cancellationToken);

            RequireOutcome(HttpStatusCode.Created, create.StatusCode);
            using var result = await ReadAsync(create, cancellationToken);
            var id = result
                .RootElement
                .GetProperty("id")
                .GetString();

            return (EmployeeUsers + "/" + id, "staff-" + id);
        }

        private static void AssertEmployeeKey(
            JsonElement resource,
            string expected
        ) => Assert.Equal(
            expected,
            resource
                .GetProperty(EmployeeSchema)
                .GetProperty(EmployeeField)
                .GetString());
    }
}
