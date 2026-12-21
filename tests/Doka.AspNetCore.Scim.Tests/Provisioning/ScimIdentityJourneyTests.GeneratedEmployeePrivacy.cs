using Doka.Scim.Protocol.Credentials;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string PrivateCode = "fixture-hidden-employee-code";
    private const string PrivateStamp = "fixture-hidden-employee-stamp";
    private bool _generatePrivateEmployeeFields;

    private sealed class EmployeeFieldJournalPolicy : ScimJournalPolicy
    {
        public override bool CaptureValue(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string schemaId,
            string path
        ) => true;
    }

    private sealed class PrivateEmployeeGenerator : IScimReadOnlyAttributeGenerator<HostContext>
    {
        private int _calls;
        internal int Calls => Volatile.Read(ref _calls);

        public Task<IReadOnlyDictionary<string, JsonElement>> GenerateAsync(
            HostContext context,
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string resourceId,
            JsonElement submitted,
            CancellationToken cancellationToken
        )
        {
            Interlocked.Increment(ref _calls);
            IReadOnlyDictionary<string, JsonElement> generated = new Dictionary<string, JsonElement>
            {
                ["/" + EmployeeSchema + "/privateCode"] = JsonSerializer.SerializeToElement(PrivateCode),
                ["/" + EmployeeSchema + "/profile"] = JsonSerializer.SerializeToElement(
                    new
                    {
                        label = "PublicLabel",
                        stamp = PrivateStamp,
                    }),
            };

            return Task.FromResult(generated);
        }
    }

    public sealed partial class GeneratedEmployeeKeyTests
    {
        private const string ForgedPrivateEmployee = """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User","urn:example:employee-keys"],"userName":"mira",
             "urn:example:employee-keys":{"privateCode":"forged","profile":{"label":"forged","stamp":"forged"}}}
            """;

        private static readonly string s_privateSelector = "?attributes="
            + Uri.EscapeDataString(EmployeeSchema + ":profile," + EmployeeSchema + ":privateCode");

        [Fact]
        public async Task PostUser_GeneratedPrivateFields_ReturnsOnlyThePublicProfile()
        {
            // Arrange
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = new ScimIdentityJourneyTests
            {
                _generateEmployeeKey = true,
                _generatePrivateEmployeeFields = true,
            };

            await host.InitializeAsync();

            // Act
            using var create = await host.SendAsync(
                HttpMethod.Post,
                EmployeeUsers,
                EmployeeActor,
                ForgedPrivateEmployee,
                cancellationToken);

            // Assert
            Assert.Equal(HttpStatusCode.Created, create.StatusCode);
            using var created = await ReadAsync(create, cancellationToken);
            AssertPublicEmployee(created.RootElement);
        }

        [Fact]
        public async Task GetUser_GeneratedPrivateFieldsSelected_ReturnsOnlyThePublicProfile()
        {
            // Arrange
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = new ScimIdentityJourneyTests
            {
                _generateEmployeeKey = true,
                _generatePrivateEmployeeFields = true,
            };

            await host.InitializeAsync();
            var id = await CreatePrivateEmployeeAsync(host, cancellationToken);

            // Act
            using var get = await host.SendAsync(
                HttpMethod.Get,
                EmployeeUsers + "/" + id + s_privateSelector,
                EmployeeActor,
                cancellationToken);

            // Assert
            Assert.Equal(HttpStatusCode.OK, get.StatusCode);
            using var read = await ReadAsync(get, cancellationToken);
            AssertPublicEmployee(read.RootElement);
        }

        [Fact]
        public async Task GetUsers_GeneratedPrivateFieldsSelected_ReturnsOnlyThePublicProfile()
        {
            // Arrange
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = new ScimIdentityJourneyTests
            {
                _generateEmployeeKey = true,
                _generatePrivateEmployeeFields = true,
            };

            await host.InitializeAsync();
            await CreatePrivateEmployeeAsync(host, cancellationToken);

            // Act
            using var query = await host.SendAsync(
                HttpMethod.Get,
                EmployeeUsers + s_privateSelector + "&startIndex=1",
                EmployeeActor,
                cancellationToken);

            // Assert
            Assert.Equal(HttpStatusCode.OK, query.StatusCode);
            using var page = await ReadAsync(query, cancellationToken);
            AssertPublicEmployee(
                Assert.Single(
                    page
                        .RootElement
                        .GetProperty("Resources")
                        .EnumerateArray()));
        }

        [Fact]
        public async Task PostUser_GeneratedPrivateFields_PersistsThemOnlyInTheProtectedEnvelope()
        {
            // Arrange
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = new ScimIdentityJourneyTests
            {
                _generateEmployeeKey = true,
                _generatePrivateEmployeeFields = true,
            };

            await host.InitializeAsync();

            // Act
            using var create = await host.SendAsync(
                HttpMethod.Post,
                EmployeeUsers,
                EmployeeActor,
                ForgedPrivateEmployee,
                cancellationToken);

            // Assert
            Assert.Equal(HttpStatusCode.Created, create.StatusCode);
            using var created = await ReadAsync(create, cancellationToken);
            var id = Assert.IsType<string>(
                created
                    .RootElement
                    .GetProperty("id")
                    .GetString(),
                exactMatch: false);

            await using var scope = host.App.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<HostContext>();
            var envelope = await db
                .Set<ScimPrivateAttributeRecord>()
                .AsNoTracking()
                .SingleAsync(cancellationToken);

            using var document = JsonDocument.Parse(
                scope
                    .ServiceProvider
                    .GetRequiredService<IScimCustomAttributeProtection>()
                    .Unprotect(
                        new ScimCustomAttributeBinding("a", "a", id, ScimIdentitySchemas.User.Id),
                        envelope.Envelope));

            Assert.Equal(
                PrivateCode,
                document
                    .RootElement
                    .GetProperty("/" + EmployeeSchema + "/privateCode")
                    .GetString());

            Assert.Equal(
                PrivateStamp,
                document
                    .RootElement
                    .GetProperty("/" + EmployeeSchema + "/profile/stamp")
                    .GetString());

            var rows = db
                .Set<ScimAttributeRecord>()
                .Where(row => row.SchemaId == EmployeeSchema);

            Assert.False(
                await rows.AnyAsync(
                    row => row.AttributePath == "privateCode"
                        || row.AttributePath == "profile.stamp"
                        || row.TextValue == PrivateCode
                        || row.TextValue == PrivateStamp,
                    cancellationToken));

            Assert.True(
                await rows.AnyAsync(
                    row => row.AttributePath == "profile.label" && row.TextValue == "PublicLabel",
                    cancellationToken));

            var journal = await db
                .Set<ScimJournalEntry>()
                .Select(row => EF.Property<string?>(row, "ReleasedValues"))
                .SingleAsync(cancellationToken);

            Assert.NotNull(journal);
            Assert.Contains("PublicLabel", journal, StringComparison.Ordinal);
            Assert.DoesNotContain(PrivateCode, journal, StringComparison.Ordinal);
            Assert.DoesNotContain(PrivateStamp, journal, StringComparison.Ordinal);
        }

        [Fact]
        public async Task PostUser_GeneratedPrivateFields_CallsTheGeneratorOnce()
        {
            // Arrange
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = new ScimIdentityJourneyTests
            {
                _generateEmployeeKey = true,
                _generatePrivateEmployeeFields = true,
            };

            await host.InitializeAsync();

            // Act
            using var create = await host.SendAsync(
                HttpMethod.Post,
                EmployeeUsers,
                EmployeeActor,
                ForgedPrivateEmployee,
                cancellationToken);

            // Assert
            Assert.Equal(HttpStatusCode.Created, create.StatusCode);
            Assert.Equal(
                1,
                PrivateEmployeeGeneratorOf(host)
                    .Calls);
        }

        [Theory]
        [InlineData("PUT")]
        [InlineData("PATCH")]
        public async Task UpdateUser_GeneratedPrivateFields_KeepsTheEnvelopeWithoutRegenerating(
            string method
        )
        {
            // Arrange
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var host = new ScimIdentityJourneyTests
            {
                _generateEmployeeKey = true,
                _generatePrivateEmployeeFields = true,
            };

            await host.InitializeAsync();
            var id = await CreatePrivateEmployeeAsync(host, cancellationToken);
            var envelope = await ReadPrivateEnvelopeAsync(host, cancellationToken);
            var body = method == "PUT"
                ? ForgedUser.Replace("mira", "eva", StringComparison.Ordinal)
                : """
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace",
                "path":"displayName","value":"Eva"}]}
                """;

            // Act
            using var updated = await host.SendAsync(
                new HttpMethod(method),
                EmployeeUsers + "/" + id,
                EmployeeActor,
                body,
                cancellationToken);

            // Assert
            Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
            using var result = await ReadAsync(updated, cancellationToken);
            AssertPublicEmployee(result.RootElement);
            Assert.Equal(envelope, await ReadPrivateEnvelopeAsync(host, cancellationToken));
            Assert.Equal(
                1,
                PrivateEmployeeGeneratorOf(host)
                    .Calls);
        }

        private static async Task<string> CreatePrivateEmployeeAsync(
            ScimIdentityJourneyTests host,
            CancellationToken cancellationToken
        )
        {
            using var create = await host.SendAsync(
                HttpMethod.Post,
                EmployeeUsers,
                EmployeeActor,
                ForgedPrivateEmployee,
                cancellationToken);

            RequireOutcome(HttpStatusCode.Created, create.StatusCode);
            using var created = await ReadAsync(create, cancellationToken);

            return Assert.IsType<string>(
                created
                    .RootElement
                    .GetProperty("id")
                    .GetString(),
                exactMatch: false);
        }

        private static async Task<byte[]> ReadPrivateEnvelopeAsync(
            ScimIdentityJourneyTests host,
            CancellationToken cancellationToken
        )
        {
            await using var scope = host.App.Services.CreateAsyncScope();
            var stored = await scope
                .ServiceProvider
                .GetRequiredService<HostContext>()
                .Set<ScimPrivateAttributeRecord>()
                .AsNoTracking()
                .SingleAsync(cancellationToken);

            return stored.Envelope;
        }

        private static PrivateEmployeeGenerator PrivateEmployeeGeneratorOf(
            ScimIdentityJourneyTests host
        ) => host
            .App
            .Services
            .GetServices<IScimReadOnlyAttributeGenerator<HostContext>>()
            .OfType<PrivateEmployeeGenerator>()
            .Single();

        private static void AssertPublicEmployee(
            JsonElement resource
        )
        {
            var fields = resource.GetProperty(EmployeeSchema);
            if (fields.TryGetProperty("privateCode", out _))
            {
                throw new InvalidOperationException("An arranged precondition does not hold.");
            }

            var profile = fields.GetProperty("profile");
            RequireOutcome(
                "PublicLabel",
                profile
                    .GetProperty("label")
                    .GetString());

            if (profile.TryGetProperty("stamp", out _))
            {
                throw new InvalidOperationException("An arranged precondition does not hold.");
            }
        }
    }
}
