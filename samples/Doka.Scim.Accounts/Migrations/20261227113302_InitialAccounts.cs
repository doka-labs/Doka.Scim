using Doka.EntityFrameworkCore.MySql;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Doka.Scim.Accounts.Migrations
{
    /// <inheritdoc />
    public partial class InitialAccounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Accounts",
                columns: table => new
                {
                    Id = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Incarnation = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ScimId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Name = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Locale = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ProfileLinked = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    NameOwnedLocally = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    AdministrativeActive = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    SecurityLocked = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    EffectiveActive = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    LocalReader = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ScimReader = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Accounts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "MyApp_ScimAccounts",
                columns: table => new
                {
                    Id = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    TargetScopeKey = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Tenant = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Target = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Account = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Incarnation = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    StatusManaged = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Desired = table.Column<bool>(type: "tinyint(1)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    DesiredOrigin = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    DesiredSourceRevision = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    DesiredGeneration = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    StatusOverride = table.Column<bool>(type: "tinyint(1)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    OverrideExpires = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    OverrideSource = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    OverrideTenant = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ProviderRights = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Generation = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    PolicyFingerprint = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Revision = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimAccounts", x => x.Id);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimAdmissionState",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Revision = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    State = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimAdmissionState", x => x.Id);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimAsyncOperations",
                columns: table => new
                {
                    TransactionId = table.Column<string>(type: "varchar(48)", unicode: false, maxLength: 48, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Tenant = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Source = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Actor = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ResourceType = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    CollectionKey = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    SubjectId = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Method = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Request = table.Column<byte[]>(type: "longblob", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    TraceParent = table.Column<string>(type: "varchar(55)", unicode: false, maxLength: 55, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    SensitiveBody = table.Column<byte[]>(type: "longblob", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    SensitiveDeadline = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Result = table.Column<byte[]>(type: "longblob", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    DirectoryUri = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Directory = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    OriginalIndex = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ExecutionOrder = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Started = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Status = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ResourceRevision = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Reason = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Failed = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Accepted = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Attempts = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    NextAttempt = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Completed = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Revision = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimAsyncOperations", x => x.TransactionId);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimCoordinationLocks",
                columns: table => new
                {
                    Key = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimCoordinationLocks", x => x.Key);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimCursorReferences",
                columns: table => new
                {
                    StorageKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ExpiresUtcTicks = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ProtectedState = table.Column<byte[]>(type: "longblob", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimCursorReferences", x => x.StorageKey);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimDeliveryDependencies",
                columns: table => new
                {
                    Id = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Message = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Requires = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    MinimumRevision = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    RequireLive = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimDeliveryDependencies", x => x.Id);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimDeliveryMessages",
                columns: table => new
                {
                    Id = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Destination = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Pipeline = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Stream = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Tenant = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Source = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Target = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    CollectionKey = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ResourceType = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ResourceId = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ResourceRevision = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    PreviousRevision = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Change = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ChangedFields = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Mapping = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Generation = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ManagementMarker = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    AccountProjection = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ContributionBaseSource = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    OperationId = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Deleted = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Fields = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Payload = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    PayloadState = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    State = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Created = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Impact = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    RecoveryId = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Due = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    FirstAttempt = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Attempts = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Claim = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Version = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Finished = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Uncertain = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    EvidenceId = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    TraceParent = table.Column<string>(type: "varchar(55)", unicode: false, maxLength: 55, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    OutcomeReason = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimDeliveryMessages", x => x.Id);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimDeliveryNotices",
                columns: table => new
                {
                    Id = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Pipeline = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Recovery = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Incident = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Event = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Policy = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Reason = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Number = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Impact = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Stage = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    FirstDetected = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Scheduled = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Issued = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Due = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Accepted = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Attempts = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Version = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Claim = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimDeliveryNotices", x => x.Id);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimDeliveryPolicies",
                columns: table => new
                {
                    Id = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Revision = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Generation = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Fingerprint = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ChangedBy = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ChangedAt = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimDeliveryPolicies", x => x.Id);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimDeliveryRecoveries",
                columns: table => new
                {
                    Id = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Stream = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Pipeline = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    First = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Last = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ImpactMessage = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    PolicyRevision = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Impact = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    FirstDetected = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    IncidentId = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    LastNotifiedSequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    NoticeRevision = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    NextEscalation = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Escalated = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    RequestedBy = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    RequestedPolicy = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    RequestedAt = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ManualGrant = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Pending = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Due = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Claim = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Attempts = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    FirstAttempt = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Finished = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Cleared = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Evidence = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    LastObstacle = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Incarnation = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Method = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Version = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimDeliveryRecoveries", x => x.Id);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimDeliveryStreams",
                columns: table => new
                {
                    Id = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    LastSequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ConfirmedSequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ConfirmedRevision = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Tombstoned = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    RecoveryId = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimDeliveryStreams", x => x.Id);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimDeliveryTransitions",
                columns: table => new
                {
                    Id = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Message = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Number = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    State = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Attempts = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Reason = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Uncertain = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Occurred = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimDeliveryTransitions", x => x.Id);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimDeviceCreatorHolds",
                columns: table => new
                {
                    ActorKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Incarnation = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Revision = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Paused = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Evidence = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    PolicyGeneration = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    DecidedBy = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    UtcTicks = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimDeviceCreatorHolds", x => x.ActorKey);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimDeviceGrantChanges",
                columns: table => new
                {
                    ActorKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Revision = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ResourceKey = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    AdministratorKey = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Generation = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Reason = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Operations = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Paused = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    UtcTicks = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimDeviceGrantChanges", x => new { x.ActorKey, x.Revision });
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimDeviceGrantGenerations",
                columns: table => new
                {
                    ActorKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Revision = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimDeviceGrantGenerations", x => x.ActorKey);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimEntraBindings",
                columns: table => new
                {
                    StorageKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Revision = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Fence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Bindings = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimEntraBindings", x => x.StorageKey);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimFdoTransfers",
                columns: table => new
                {
                    OperationId = table.Column<string>(type: "varchar(36)", unicode: false, maxLength: 36, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Tenant = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Source = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Actor = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ResourceId = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Owner = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Mapping = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Pipeline = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Generation = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    AcceptedTicks = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    PolicyRevision = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ExpiresTicks = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Envelope = table.Column<byte[]>(type: "longblob", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ErasureReason = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Withdrawn = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    EndedTicks = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ConfirmedTicks = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    EvidenceId = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Revision = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimFdoTransfers", x => x.OperationId);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimIdempotencyKeys",
                columns: table => new
                {
                    StorageKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Claim = table.Column<string>(type: "varchar(32)", unicode: false, maxLength: 32, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ExpiresUtcTicks = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Fingerprint = table.Column<byte[]>(type: "varbinary(32)", maxLength: 32, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Status = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ResourceId = table.Column<string>(type: "varchar(256)", maxLength: 256, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ProblemCode = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimIdempotencyKeys", x => x.StorageKey);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimIdentityReservations",
                columns: table => new
                {
                    ReservationKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimIdentityReservations", x => x.ReservationKey);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimIndexKeyEnvelopes",
                columns: table => new
                {
                    StorageKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Binding = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Envelope = table.Column<byte[]>(type: "longblob", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Revision = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimIndexKeyEnvelopes", x => x.StorageKey);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimJournalInventories",
                columns: table => new
                {
                    Id = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    TenantId = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    SourceId = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    RetentionTicks = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Revision = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    LastRemovalTicks = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ExpiredRemoved = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    PrivacyRemoved = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimJournalInventories", x => x.Id);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimLifecycleReceipts",
                columns: table => new
                {
                    Key = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Stream = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Sequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Fingerprint = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Jti = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimLifecycleReceipts", x => x.Key);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimManagedProjectionReceipts",
                columns: table => new
                {
                    Id = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Operation = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimManagedProjectionReceipts", x => x.Id);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimMembershipGeneration",
                columns: table => new
                {
                    InventoryDigest = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Revision = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimMembershipGeneration", x => x.InventoryDigest);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimReferenceSources",
                columns: table => new
                {
                    InventoryDigest = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ServiceBase = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    EndpointDigest = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimReferenceSources", x => x.InventoryDigest);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimResumeOperations",
                columns: table => new
                {
                    Id = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    IntentDigest = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Actor = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Reason = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    AcceptedAt = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimResumeOperations", x => x.Id);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimSearchRateState",
                columns: table => new
                {
                    StorageKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Revision = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Payload = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimSearchRateState", x => x.StorageKey);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimSecurityEventDeletions",
                columns: table => new
                {
                    Key = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Deleted = table.Column<bool>(type: "tinyint(1)", nullable: false, defaultValue: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimSecurityEventDeletions", x => x.Key);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimSecurityEventDeliveries",
                columns: table => new
                {
                    Key = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Feed = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Id = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Digest = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Content = table.Column<byte[]>(type: "longblob", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Created = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    TransportSize = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Processed = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ProcessingRevision = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Releasable = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ReleaseEvidence = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    HistoryRemoved = table.Column<bool>(type: "tinyint(1)", nullable: false, defaultValue: false),
                    Attempted = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Acknowledged = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Ended = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    LateAcknowledged = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    TerminationRevision = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    TerminationEvidence = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    RecoveryPolicy = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ReceiverError = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Transaction = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ResourceType = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    SubjectUri = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Subject = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Method = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Revision = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Reason = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Agreement = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Lease = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Installation = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Receiver = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Attempt = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    FirstAttempt = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Started = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Deadline = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    FailureTime = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    NextAttempt = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    InvalidRetryAfter = table.Column<bool>(type: "tinyint(1)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    DisclosureKey = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    DispatchOrder = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Stage = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    TraceParent = table.Column<string>(type: "varchar(55)", unicode: false, maxLength: 55, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    DependencyKey = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    CreationProof = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    RetryAfter = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Window = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Delay = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    AttemptPolicy = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Outcome = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Failure = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Paths = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimSecurityEventDeliveries", x => x.Key);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimSecurityEventPrerequisites",
                columns: table => new
                {
                    Dependent = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Required = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Evidence = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimSecurityEventPrerequisites", x => new { x.Dependent, x.Required });
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimTextOrders",
                columns: table => new
                {
                    Key = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    TextOrder = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimTextOrders", x => x.Key);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimUniquePolicies",
                columns: table => new
                {
                    PolicyKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    SchemaScope = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    SchemaId = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Path = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Shape = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Mode = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimUniquePolicies", x => x.PolicyKey);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimAccountEvents",
                columns: table => new
                {
                    Id = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    AccountId = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    OperationId = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Actor = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Reason = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Generation = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    TargetRevision = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Desired = table.Column<bool>(type: "tinyint(1)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    DesiredOrigin = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    UtcTicks = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimAccountEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MyApp_ScimAccountEvents_MyApp_ScimAccounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "MyApp_ScimAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimAccountLinks",
                columns: table => new
                {
                    Id = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    SubjectKey = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Tenant = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Source = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    UserId = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Target = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    AccountId = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Detached = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Deleted = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    PauseReason = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Active = table.Column<bool>(type: "tinyint(1)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    SourceRevision = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Revision = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Generation = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    PolicyFingerprint = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    EndedUtcTicks = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    LastActor = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    LastOperation = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimAccountLinks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MyApp_ScimAccountLinks_MyApp_ScimAccounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "MyApp_ScimAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimManagedProfileFields",
                columns: table => new
                {
                    Id = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    AccountId = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Destination = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    MappingId = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Generation = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    PolicyFingerprint = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Revision = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Managed = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ClearOnRelease = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    DesiredJson = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    OverrideJson = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    OriginsJson = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ReleasedUtcTicks = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimManagedProfileFields", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MyApp_ScimManagedProfileFields_MyApp_ScimAccounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "MyApp_ScimAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimJournalEntries",
                columns: table => new
                {
                    StorageKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Revision = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    InventoryDigest = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    SchemaId = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    FormatVersion = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ReleasedValues = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    MappingLinks = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    WriteConfirmation = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    TenantId = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    SourceId = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ResourceId = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ResourceType = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ActorId = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Operation = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    OperationId = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    RunId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    RunPosition = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    PreviousRevision = table.Column<long>(type: "bigint", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ChangedUtcTicks = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ChangedAttributes = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimJournalEntries", x => new { x.StorageKey, x.Revision });
                    table.ForeignKey(
                        name: "FK_MyApp_ScimJournalEntries_MyApp_ScimIdentityReservations_Stor~",
                        column: x => x.StorageKey,
                        principalTable: "MyApp_ScimIdentityReservations",
                        principalColumn: "ReservationKey",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimResources",
                columns: table => new
                {
                    StorageKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    BaseSchemaId = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    TenantId = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    SourceId = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Id = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ResourceType = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ExternalId = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    DisplayName = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    CreatedUtcTicks = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ModifiedUtcTicks = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Revision = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ScopeTypeKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    EndpointKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ResourceEndpoint = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    MembershipValueMatch = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    MembershipValueSort = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    MembershipValueBucket = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    MembershipPathBucket = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    MembershipPathMatch = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    MembershipPathPrimary = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    MembershipPathSecondary = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    MembershipPathTertiary = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    MembershipPathScalars = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    InventoryKey = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    InventoryDigest = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    IdMatch = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    IdSort = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    IdBucket = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ExternalMatch = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ExternalKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ExternalSort = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ExternalBucket = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    DisplayMatch = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    DisplayKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    DisplaySort = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    DisplayBucket = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ManagerDisplayJsonSuffix = table.Column<string>(type: "longtext", unicode: false, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    VersionToken = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    VersionSuffixMatch = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    VersionSuffixPrimary = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    VersionSuffixSecondary = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    VersionSuffixTertiary = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    VersionSuffixScalars = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ChannelBaseRevision = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ChannelBaseModifiedUtcTicks = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ChannelBaseVersionToken = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    IdOrderPrefix = table.Column<byte[]>(type: "varbinary(128)", nullable: true, computedColumnSql: "UNHEX(LEFT(`IdSort`, 256))", stored: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimResources", x => x.StorageKey);
                    table.UniqueConstraint("AK_MyApp_ScimResources_InventoryDigest_StorageKey", x => new { x.InventoryDigest, x.StorageKey });
                    table.ForeignKey(
                        name: "DGFK_150728AE99A8F073071B806A_2C4253D833E8",
                        column: x => x.InventoryDigest,
                        principalTable: "MyApp_ScimJournalInventories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MyApp_ScimResources_MyApp_ScimIdentityReservations_StorageKey",
                        column: x => x.StorageKey,
                        principalTable: "MyApp_ScimIdentityReservations",
                        principalColumn: "ReservationKey",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimResumeTargets",
                columns: table => new
                {
                    Id = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Operation = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Target = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    State = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Blocker = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Receipt = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Revision = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ChangedAt = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Actor = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimResumeTargets", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MyApp_ScimResumeTargets_MyApp_ScimResumeOperations_Operation",
                        column: x => x.Operation,
                        principalTable: "MyApp_ScimResumeOperations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimAccountRights",
                columns: table => new
                {
                    Id = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    LinkId = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    AccountId = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    GroupId = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    MappingId = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Right = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Direct = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Generation = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    LinkRevision = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimAccountRights", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MyApp_ScimAccountRights_MyApp_ScimAccountLinks_LinkId",
                        column: x => x.LinkId,
                        principalTable: "MyApp_ScimAccountLinks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MyApp_ScimAccountRights_MyApp_ScimAccounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "MyApp_ScimAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimAttributeValues",
                columns: table => new
                {
                    StorageKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    NodeNumber = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ParentNumber = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Position = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    SchemaId = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    AttributePath = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    FieldKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    DataType = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    TextValue = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    BooleanValue = table.Column<bool>(type: "tinyint(1)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ReferenceValue = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ManagerTargetKey = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    BinaryValue = table.Column<byte[]>(type: "longblob", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    NumberLexeme = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    NumberOrder = table.Column<byte[]>(type: "longblob", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    DateTimeLexeme = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    DateTimeOrder = table.Column<byte[]>(type: "longblob", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    HasTimeZone = table.Column<bool>(type: "tinyint(1)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    IsSortOccurrence = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ScalarSortBucket = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ScalarMatchKey = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ReferenceMatchKey = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ScalarSortKey = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    HasPresentValue = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    HasAssignedValue = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimAttributeValues", x => new { x.StorageKey, x.NodeNumber });
                    table.ForeignKey(
                        name: "FK_MyApp_ScimAttributeValues_MyApp_ScimAttributeValues_StorageK~",
                        columns: x => new { x.StorageKey, x.ParentNumber },
                        principalTable: "MyApp_ScimAttributeValues",
                        principalColumns: new[] { "StorageKey", "NodeNumber" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MyApp_ScimAttributeValues_MyApp_ScimResources_StorageKey",
                        column: x => x.StorageKey,
                        principalTable: "MyApp_ScimResources",
                        principalColumn: "StorageKey",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimChannelVersions",
                columns: table => new
                {
                    StorageKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ChannelId = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Revision = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ModifiedUtcTicks = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    VersionToken = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimChannelVersions", x => new { x.StorageKey, x.ChannelId });
                    table.ForeignKey(
                        name: "FK_MyApp_ScimChannelVersions_MyApp_ScimResources_StorageKey",
                        column: x => x.StorageKey,
                        principalTable: "MyApp_ScimResources",
                        principalColumn: "StorageKey",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimDeviceCredentials",
                columns: table => new
                {
                    CredentialKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    StorageKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    SchemaId = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Attribute = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Returnable = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    AssignmentId = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Ciphertext = table.Column<byte[]>(type: "longblob", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimDeviceCredentials", x => x.CredentialKey);
                    table.ForeignKey(
                        name: "FK_MyApp_ScimDeviceCredentials_MyApp_ScimResources_StorageKey",
                        column: x => x.StorageKey,
                        principalTable: "MyApp_ScimResources",
                        principalColumn: "StorageKey",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimDeviceGrantBases",
                columns: table => new
                {
                    StorageKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ActorKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    BasisKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    CreatorDerived = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Read = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Replace = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Patch = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Delete = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Paused = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimDeviceGrantBases", x => new { x.StorageKey, x.ActorKey, x.BasisKey });
                    table.ForeignKey(
                        name: "FK_MyApp_ScimDeviceGrantBases_MyApp_ScimResources_StorageKey",
                        column: x => x.StorageKey,
                        principalTable: "MyApp_ScimResources",
                        principalColumn: "StorageKey",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimDeviceGrants",
                columns: table => new
                {
                    StorageKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ActorKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Creator = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Read = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Replace = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Patch = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Delete = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Paused = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimDeviceGrants", x => new { x.StorageKey, x.ActorKey });
                    table.ForeignKey(
                        name: "FK_MyApp_ScimDeviceGrants_MyApp_ScimResources_StorageKey",
                        column: x => x.StorageKey,
                        principalTable: "MyApp_ScimResources",
                        principalColumn: "StorageKey",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimFieldOrigins",
                columns: table => new
                {
                    StorageKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    FieldKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    SchemaId = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Field = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ChannelId = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Rank = table.Column<int>(type: "int", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimFieldOrigins", x => new { x.StorageKey, x.FieldKey });
                    table.ForeignKey(
                        name: "FK_MyApp_ScimFieldOrigins_MyApp_ScimResources_StorageKey",
                        column: x => x.StorageKey,
                        principalTable: "MyApp_ScimResources",
                        principalColumn: "StorageKey",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimGroupAffiliations",
                columns: table => new
                {
                    InventoryDigest = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    MemberKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    GroupKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Direct = table.Column<bool>(type: "tinyint(1)", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimGroupAffiliations", x => new { x.InventoryDigest, x.MemberKey, x.GroupKey });
                    table.ForeignKey(
                        name: "FK_MyApp_ScimGroupAffiliations_MyApp_ScimResources_InventoryDig~",
                        columns: x => new { x.InventoryDigest, x.GroupKey },
                        principalTable: "MyApp_ScimResources",
                        principalColumns: new[] { "InventoryDigest", "StorageKey" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MyApp_ScimGroupAffiliations_MyApp_ScimResources_InventoryDi~1",
                        columns: x => new { x.InventoryDigest, x.MemberKey },
                        principalTable: "MyApp_ScimResources",
                        principalColumns: new[] { "InventoryDigest", "StorageKey" },
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimGroupMembers",
                columns: table => new
                {
                    InventoryDigest = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    GroupKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    MemberKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Position = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Value = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Display = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Reference = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Type = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    DisplayMatch = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    DisplaySort = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    TypeMatch = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    TypeSort = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ExactTypeMatch = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ExactTypeSort = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ExactTypeBucket = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ReferenceFragment = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    DisplayBucket = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    TypeBucket = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimGroupMembers", x => new { x.InventoryDigest, x.GroupKey, x.MemberKey });
                    table.ForeignKey(
                        name: "DGFK_814C112A8EDE696211BCC7D2_2C4253D833E8",
                        column: x => x.InventoryDigest,
                        principalTable: "MyApp_ScimJournalInventories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MyApp_ScimGroupMembers_MyApp_ScimResources_InventoryDigest_G~",
                        columns: x => new { x.InventoryDigest, x.GroupKey },
                        principalTable: "MyApp_ScimResources",
                        principalColumns: new[] { "InventoryDigest", "StorageKey" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MyApp_ScimGroupMembers_MyApp_ScimResources_InventoryDigest_M~",
                        columns: x => new { x.InventoryDigest, x.MemberKey },
                        principalTable: "MyApp_ScimResources",
                        principalColumns: new[] { "InventoryDigest", "StorageKey" },
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimGroups",
                columns: table => new
                {
                    StorageKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimGroups", x => x.StorageKey);
                    table.ForeignKey(
                        name: "FK_MyApp_ScimGroups_MyApp_ScimResources_StorageKey",
                        column: x => x.StorageKey,
                        principalTable: "MyApp_ScimResources",
                        principalColumn: "StorageKey",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimMeBindings",
                columns: table => new
                {
                    SubjectDigest = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    StorageKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimMeBindings", x => x.SubjectDigest);
                    table.ForeignKey(
                        name: "FK_MyApp_ScimMeBindings_MyApp_ScimResources_StorageKey",
                        column: x => x.StorageKey,
                        principalTable: "MyApp_ScimResources",
                        principalColumn: "StorageKey",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimMemberCarriers",
                columns: table => new
                {
                    StorageKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Carriers = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimMemberCarriers", x => x.StorageKey);
                    table.ForeignKey(
                        name: "FK_MyApp_ScimMemberCarriers_MyApp_ScimResources_StorageKey",
                        column: x => x.StorageKey,
                        principalTable: "MyApp_ScimResources",
                        principalColumn: "StorageKey",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimPrivateAttributes",
                columns: table => new
                {
                    StorageKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Envelope = table.Column<byte[]>(type: "longblob", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimPrivateAttributes", x => x.StorageKey);
                    table.ForeignKey(
                        name: "FK_MyApp_ScimPrivateAttributes_MyApp_ScimResources_StorageKey",
                        column: x => x.StorageKey,
                        principalTable: "MyApp_ScimResources",
                        principalColumn: "StorageKey",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimUniqueAttributes",
                columns: table => new
                {
                    Claim = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    StorageKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimUniqueAttributes", x => x.Claim);
                    table.ForeignKey(
                        name: "FK_MyApp_ScimUniqueAttributes_MyApp_ScimResources_StorageKey",
                        column: x => x.StorageKey,
                        principalTable: "MyApp_ScimResources",
                        principalColumn: "StorageKey",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimUsers",
                columns: table => new
                {
                    StorageKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    UserName = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ComparisonKey = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ScopedNameKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Active = table.Column<bool>(type: "tinyint(1)", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    UserNameMatch = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    UserNameSort = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    UserNameBucket = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    PasswordVerifier_Algorithm = table.Column<string>(type: "longtext", nullable: true),
                    PasswordVerifier_AlgorithmVersion = table.Column<int>(type: "int", nullable: true),
                    PasswordVerifier_Iterations = table.Column<int>(type: "int", nullable: true),
                    PasswordVerifier_Lanes = table.Column<int>(type: "int", nullable: true),
                    PasswordVerifier_MemoryKiB = table.Column<int>(type: "int", nullable: true),
                    PasswordVerifier_PepperContext = table.Column<string>(type: "longtext", nullable: true),
                    PasswordVerifier_PepperReference = table.Column<string>(type: "longtext", nullable: true),
                    PasswordVerifier_Preparation = table.Column<string>(type: "longtext", nullable: true),
                    PasswordVerifier_RecordVersion = table.Column<int>(type: "int", nullable: true),
                    PasswordVerifier_Salt = table.Column<byte[]>(type: "longblob", nullable: true),
                    PasswordVerifier_Tag = table.Column<byte[]>(type: "longblob", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimUsers", x => x.StorageKey);
                    table.ForeignKey(
                        name: "FK_MyApp_ScimUsers_MyApp_ScimResources_StorageKey",
                        column: x => x.StorageKey,
                        principalTable: "MyApp_ScimResources",
                        principalColumn: "StorageKey",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "MyApp_ScimResumeChanges",
                columns: table => new
                {
                    Id = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Part = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Actor = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Blocker = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Receipt = table.Column<string>(type: "longtext", nullable: true)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Revision = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    ChangedAt = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    State = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MyApp_ScimResumeChanges", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MyApp_ScimResumeChanges_MyApp_ScimResumeTargets_Part",
                        column: x => x.Part,
                        principalTable: "MyApp_ScimResumeTargets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.InsertData(
                table: "MyApp_ScimAdmissionState",
                columns: new[] { "Id", "Revision", "State" },
                values: new object[] { 1, 0L, "{}" });

            migrationBuilder.InsertData(
                table: "MyApp_ScimSearchRateState",
                columns: new[] { "StorageKey", "Payload", "Revision" },
                values: new object[] { "0000000000000000000000000000000000000000000000000000000000000000", "{}", 0L });

            migrationBuilder.CreateIndex(
                name: "IX_Accounts_ScimId",
                table: "Accounts",
                column: "ScimId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimAccountEvents_AccountId",
                table: "MyApp_ScimAccountEvents",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimAccountEvents_OperationId",
                table: "MyApp_ScimAccountEvents",
                column: "OperationId");

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimAccountEvents_UtcTicks",
                table: "MyApp_ScimAccountEvents",
                column: "UtcTicks");

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimAccountLinks_AccountId",
                table: "MyApp_ScimAccountLinks",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimAccountLinks_EndedUtcTicks",
                table: "MyApp_ScimAccountLinks",
                column: "EndedUtcTicks");

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimAccountLinks_SubjectKey",
                table: "MyApp_ScimAccountLinks",
                column: "SubjectKey");

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimAccountRights_AccountId",
                table: "MyApp_ScimAccountRights",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimAccountRights_LinkId",
                table: "MyApp_ScimAccountRights",
                column: "LinkId");

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimAccounts_TargetScopeKey_Generation_Id",
                table: "MyApp_ScimAccounts",
                columns: new[] { "TargetScopeKey", "Generation", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimAccounts_TargetScopeKey_OverrideExpires_Id",
                table: "MyApp_ScimAccounts",
                columns: new[] { "TargetScopeKey", "OverrideExpires", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimAsyncOperations_Directory_OriginalIndex",
                table: "MyApp_ScimAsyncOperations",
                columns: new[] { "Directory", "OriginalIndex" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimAsyncOperations_Directory_Revision_ExecutionOrder",
                table: "MyApp_ScimAsyncOperations",
                columns: new[] { "Directory", "Revision", "ExecutionOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimAsyncOperations_Revision_Accepted_TransactionId_Ne~",
                table: "MyApp_ScimAsyncOperations",
                columns: new[] { "Revision", "Accepted", "TransactionId", "NextAttempt" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimAsyncOperations_Revision_Completed",
                table: "MyApp_ScimAsyncOperations",
                columns: new[] { "Revision", "Completed" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimAsyncOperations_SensitiveDeadline",
                table: "MyApp_ScimAsyncOperations",
                column: "SensitiveDeadline");

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimAttributeValues_FieldKey_IsSortOccurrence_ScalarSo~",
                table: "MyApp_ScimAttributeValues",
                columns: new[] { "FieldKey", "IsSortOccurrence", "ScalarSortBucket" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimAttributeValues_FieldKey_StorageKey",
                table: "MyApp_ScimAttributeValues",
                columns: new[] { "FieldKey", "StorageKey" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimAttributeValues_ManagerTargetKey_FieldKey",
                table: "MyApp_ScimAttributeValues",
                columns: new[] { "ManagerTargetKey", "FieldKey" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimAttributeValues_StorageKey_ParentNumber",
                table: "MyApp_ScimAttributeValues",
                columns: new[] { "StorageKey", "ParentNumber" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimChannelVersions_ChannelId_VersionToken",
                table: "MyApp_ScimChannelVersions",
                columns: new[] { "ChannelId", "VersionToken" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimCursorReferences_ExpiresUtcTicks",
                table: "MyApp_ScimCursorReferences",
                column: "ExpiresUtcTicks");

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimDeliveryDependencies_Message_Requires",
                table: "MyApp_ScimDeliveryDependencies",
                columns: new[] { "Message", "Requires" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimDeliveryDependencies_Requires",
                table: "MyApp_ScimDeliveryDependencies",
                column: "Requires");

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimDeliveryMessages_Destination_State_Due",
                table: "MyApp_ScimDeliveryMessages",
                columns: new[] { "Destination", "State", "Due" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimDeliveryMessages_OperationId",
                table: "MyApp_ScimDeliveryMessages",
                column: "OperationId");

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimDeliveryMessages_Pipeline_State_Due",
                table: "MyApp_ScimDeliveryMessages",
                columns: new[] { "Pipeline", "State", "Due" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimDeliveryMessages_Pipeline_State_PayloadState_Finis~",
                table: "MyApp_ScimDeliveryMessages",
                columns: new[] { "Pipeline", "State", "PayloadState", "Finished" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimDeliveryMessages_RecoveryId",
                table: "MyApp_ScimDeliveryMessages",
                column: "RecoveryId");

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimDeliveryMessages_Stream_Sequence",
                table: "MyApp_ScimDeliveryMessages",
                columns: new[] { "Stream", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimDeliveryNotices_Pipeline_Accepted_Due",
                table: "MyApp_ScimDeliveryNotices",
                columns: new[] { "Pipeline", "Accepted", "Due" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimDeliveryNotices_Recovery",
                table: "MyApp_ScimDeliveryNotices",
                column: "Recovery");

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimDeliveryRecoveries_Pipeline_Finished",
                table: "MyApp_ScimDeliveryRecoveries",
                columns: new[] { "Pipeline", "Finished" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimDeliveryRecoveries_Pipeline_Pending_Due",
                table: "MyApp_ScimDeliveryRecoveries",
                columns: new[] { "Pipeline", "Pending", "Due" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimDeliveryRecoveries_Stream",
                table: "MyApp_ScimDeliveryRecoveries",
                column: "Stream");

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimDeliveryTransitions_Message_Number",
                table: "MyApp_ScimDeliveryTransitions",
                columns: new[] { "Message", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimDeviceCredentials_StorageKey",
                table: "MyApp_ScimDeviceCredentials",
                column: "StorageKey");

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimDeviceGrantBases_ActorKey_StorageKey",
                table: "MyApp_ScimDeviceGrantBases",
                columns: new[] { "ActorKey", "StorageKey" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimDeviceGrantBases_BasisKey_ActorKey",
                table: "MyApp_ScimDeviceGrantBases",
                columns: new[] { "BasisKey", "ActorKey" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimDeviceGrants_ActorKey_StorageKey",
                table: "MyApp_ScimDeviceGrants",
                columns: new[] { "ActorKey", "StorageKey" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimFdoTransfers_Pipeline_EndedTicks",
                table: "MyApp_ScimFdoTransfers",
                columns: new[] { "Pipeline", "EndedTicks" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimFdoTransfers_Pipeline_ExpiresTicks",
                table: "MyApp_ScimFdoTransfers",
                columns: new[] { "Pipeline", "ExpiresTicks" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimGroupAffiliations_InventoryDigest_GroupKey_MemberK~",
                table: "MyApp_ScimGroupAffiliations",
                columns: new[] { "InventoryDigest", "GroupKey", "MemberKey" });

            migrationBuilder.CreateIndex(
                name: "DGIX_78CD9E5BFE65A815C70488D3_L",
                table: "MyApp_ScimGroupMembers",
                columns: new[] { "InventoryDigest", "MemberKey", "GroupKey" });

            migrationBuilder.CreateIndex(
                name: "DGIX_7D425EFBC0325716EEDEF14C_L",
                table: "MyApp_ScimGroupMembers",
                columns: new[] { "InventoryDigest", "GroupKey", "MemberKey" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimGroupMembers_InventoryDigest_ExactTypeBucket",
                table: "MyApp_ScimGroupMembers",
                columns: new[] { "InventoryDigest", "ExactTypeBucket" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimIdempotencyKeys_ExpiresUtcTicks",
                table: "MyApp_ScimIdempotencyKeys",
                column: "ExpiresUtcTicks");

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimJournalEntries_ChangedUtcTicks_InventoryDigest",
                table: "MyApp_ScimJournalEntries",
                columns: new[] { "ChangedUtcTicks", "InventoryDigest" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimJournalEntries_InventoryDigest_ChangedUtcTicks",
                table: "MyApp_ScimJournalEntries",
                columns: new[] { "InventoryDigest", "ChangedUtcTicks" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimLifecycleReceipts_Stream_Sequence",
                table: "MyApp_ScimLifecycleReceipts",
                columns: new[] { "Stream", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimManagedProfileFields_AccountId",
                table: "MyApp_ScimManagedProfileFields",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimManagedProfileFields_ReleasedUtcTicks",
                table: "MyApp_ScimManagedProfileFields",
                column: "ReleasedUtcTicks");

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimMeBindings_StorageKey",
                table: "MyApp_ScimMeBindings",
                column: "StorageKey");

            migrationBuilder.CreateIndex(
                name: "DGIX_47F1A8AE50348E6B9F69F972_L",
                table: "MyApp_ScimResources",
                columns: new[] { "InventoryDigest", "StorageKey" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimResources_DisplayKey",
                table: "MyApp_ScimResources",
                column: "DisplayKey");

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimResources_ExternalKey",
                table: "MyApp_ScimResources",
                column: "ExternalKey");

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimResources_InventoryDigest_CreatedUtcTicks",
                table: "MyApp_ScimResources",
                columns: new[] { "InventoryDigest", "CreatedUtcTicks" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimResources_InventoryDigest_DisplayBucket",
                table: "MyApp_ScimResources",
                columns: new[] { "InventoryDigest", "DisplayBucket" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimResources_InventoryDigest_ExternalBucket",
                table: "MyApp_ScimResources",
                columns: new[] { "InventoryDigest", "ExternalBucket" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimResources_InventoryDigest_IdBucket",
                table: "MyApp_ScimResources",
                columns: new[] { "InventoryDigest", "IdBucket" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimResources_InventoryDigest_IdOrderPrefix",
                table: "MyApp_ScimResources",
                columns: new[] { "InventoryDigest", "IdOrderPrefix" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimResources_InventoryDigest_ModifiedUtcTicks",
                table: "MyApp_ScimResources",
                columns: new[] { "InventoryDigest", "ModifiedUtcTicks" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimResources_InventoryDigest_VersionToken",
                table: "MyApp_ScimResources",
                columns: new[] { "InventoryDigest", "VersionToken" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimResources_ScopeTypeKey_EndpointKey",
                table: "MyApp_ScimResources",
                columns: new[] { "ScopeTypeKey", "EndpointKey" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimResumeChanges_Part_Revision",
                table: "MyApp_ScimResumeChanges",
                columns: new[] { "Part", "Revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimResumeTargets_Operation",
                table: "MyApp_ScimResumeTargets",
                column: "Operation");

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimSecurityEventDeliveries_Acknowledged",
                table: "MyApp_ScimSecurityEventDeliveries",
                column: "Acknowledged");

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimSecurityEventDeliveries_CreationProof",
                table: "MyApp_ScimSecurityEventDeliveries",
                column: "CreationProof");

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimSecurityEventDeliveries_Feed_Acknowledged_Created",
                table: "MyApp_ScimSecurityEventDeliveries",
                columns: new[] { "Feed", "Acknowledged", "Created" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimSecurityEventDeliveries_Feed_DisclosureKey_Created",
                table: "MyApp_ScimSecurityEventDeliveries",
                columns: new[] { "Feed", "DisclosureKey", "Created" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimSecurityEventDeliveries_Feed_DispatchOrder",
                table: "MyApp_ScimSecurityEventDeliveries",
                columns: new[] { "Feed", "DispatchOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimSecurityEventDeliveries_Feed_NextAttempt",
                table: "MyApp_ScimSecurityEventDeliveries",
                columns: new[] { "Feed", "NextAttempt" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimSecurityEventDeliveries_Feed_Processed",
                table: "MyApp_ScimSecurityEventDeliveries",
                columns: new[] { "Feed", "Processed" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimSecurityEventDeliveries_Installation_Lease",
                table: "MyApp_ScimSecurityEventDeliveries",
                columns: new[] { "Installation", "Lease" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimSecurityEventDeliveries_Installation_Receiver_Lease",
                table: "MyApp_ScimSecurityEventDeliveries",
                columns: new[] { "Installation", "Receiver", "Lease" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimSecurityEventDeliveries_Releasable",
                table: "MyApp_ScimSecurityEventDeliveries",
                column: "Releasable");

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimUniqueAttributes_StorageKey",
                table: "MyApp_ScimUniqueAttributes",
                column: "StorageKey");

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimUniquePolicies_SchemaScope",
                table: "MyApp_ScimUniquePolicies",
                column: "SchemaScope");

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimUsers_ScopedNameKey",
                table: "MyApp_ScimUsers",
                column: "ScopedNameKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimUsers_UserNameBucket",
                table: "MyApp_ScimUsers",
                column: "UserNameBucket");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Accounts");

            migrationBuilder.DropTable(
                name: "MyApp_ScimAccountEvents")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimAccountRights")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimAdmissionState")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimAsyncOperations")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimAttributeValues")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimChannelVersions")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimCoordinationLocks")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimCursorReferences")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimDeliveryDependencies")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimDeliveryMessages")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimDeliveryNotices")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimDeliveryPolicies")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimDeliveryRecoveries")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimDeliveryStreams")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimDeliveryTransitions")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimDeviceCreatorHolds")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimDeviceCredentials")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimDeviceGrantBases")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimDeviceGrantChanges")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimDeviceGrantGenerations")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimDeviceGrants")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimEntraBindings")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimFdoTransfers")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimFieldOrigins")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimGroupAffiliations")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimGroupMembers")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimGroups")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimIdempotencyKeys")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimIndexKeyEnvelopes")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimJournalEntries")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimLifecycleReceipts")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimManagedProfileFields")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimManagedProjectionReceipts")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimMeBindings")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimMemberCarriers")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimMembershipGeneration")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimPrivateAttributes")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimReferenceSources")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimResumeChanges")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimSearchRateState")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimSecurityEventDeletions")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimSecurityEventDeliveries")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimSecurityEventPrerequisites")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimTextOrders")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimUniqueAttributes")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimUniquePolicies")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimUsers")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimAccountLinks")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimResumeTargets")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimResources")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimAccounts")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimResumeOperations")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimJournalInventories")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "MyApp_ScimIdentityReservations")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");
        }
    }
}
