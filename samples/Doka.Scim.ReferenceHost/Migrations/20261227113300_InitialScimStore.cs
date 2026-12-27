using Doka.EntityFrameworkCore.MySql;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Doka.Scim.ReferenceHost.Migrations
{
    /// <inheritdoc />
    public partial class InitialScimStore : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Reference_ScimAccounts",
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
                    table.PrimaryKey("PK_Reference_ScimAccounts", x => x.Id);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimAdmissionState",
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
                    table.PrimaryKey("PK_Reference_ScimAdmissionState", x => x.Id);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimAsyncOperations",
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
                    table.PrimaryKey("PK_Reference_ScimAsyncOperations", x => x.TransactionId);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimCoordinationLocks",
                columns: table => new
                {
                    Key = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Reference_ScimCoordinationLocks", x => x.Key);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimCursorReferences",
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
                    table.PrimaryKey("PK_Reference_ScimCursorReferences", x => x.StorageKey);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimDeliveryDependencies",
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
                    table.PrimaryKey("PK_Reference_ScimDeliveryDependencies", x => x.Id);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimDeliveryMessages",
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
                    table.PrimaryKey("PK_Reference_ScimDeliveryMessages", x => x.Id);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimDeliveryNotices",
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
                    table.PrimaryKey("PK_Reference_ScimDeliveryNotices", x => x.Id);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimDeliveryPolicies",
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
                    table.PrimaryKey("PK_Reference_ScimDeliveryPolicies", x => x.Id);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimDeliveryRecoveries",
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
                    table.PrimaryKey("PK_Reference_ScimDeliveryRecoveries", x => x.Id);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimDeliveryStreams",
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
                    table.PrimaryKey("PK_Reference_ScimDeliveryStreams", x => x.Id);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimDeliveryTransitions",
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
                    table.PrimaryKey("PK_Reference_ScimDeliveryTransitions", x => x.Id);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimDeviceCreatorHolds",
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
                    table.PrimaryKey("PK_Reference_ScimDeviceCreatorHolds", x => x.ActorKey);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimDeviceGrantChanges",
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
                    table.PrimaryKey("PK_Reference_ScimDeviceGrantChanges", x => new { x.ActorKey, x.Revision });
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimDeviceGrantGenerations",
                columns: table => new
                {
                    ActorKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Revision = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Reference_ScimDeviceGrantGenerations", x => x.ActorKey);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimEntraBindings",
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
                    table.PrimaryKey("PK_Reference_ScimEntraBindings", x => x.StorageKey);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimFdoTransfers",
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
                    table.PrimaryKey("PK_Reference_ScimFdoTransfers", x => x.OperationId);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimIdempotencyKeys",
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
                    table.PrimaryKey("PK_Reference_ScimIdempotencyKeys", x => x.StorageKey);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimIdentityReservations",
                columns: table => new
                {
                    ReservationKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Reference_ScimIdentityReservations", x => x.ReservationKey);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimIndexKeyEnvelopes",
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
                    table.PrimaryKey("PK_Reference_ScimIndexKeyEnvelopes", x => x.StorageKey);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimJournalInventories",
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
                    table.PrimaryKey("PK_Reference_ScimJournalInventories", x => x.Id);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimLifecycleReceipts",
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
                    table.PrimaryKey("PK_Reference_ScimLifecycleReceipts", x => x.Key);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimManagedProjectionReceipts",
                columns: table => new
                {
                    Id = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Operation = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Reference_ScimManagedProjectionReceipts", x => x.Id);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimMembershipGeneration",
                columns: table => new
                {
                    InventoryDigest = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Revision = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Reference_ScimMembershipGeneration", x => x.InventoryDigest);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimReferenceSources",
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
                    table.PrimaryKey("PK_Reference_ScimReferenceSources", x => x.InventoryDigest);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimResumeOperations",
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
                    table.PrimaryKey("PK_Reference_ScimResumeOperations", x => x.Id);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimSearchRateState",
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
                    table.PrimaryKey("PK_Reference_ScimSearchRateState", x => x.StorageKey);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimSecurityEventDeletions",
                columns: table => new
                {
                    Key = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Deleted = table.Column<bool>(type: "tinyint(1)", nullable: false, defaultValue: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Reference_ScimSecurityEventDeletions", x => x.Key);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimSecurityEventDeliveries",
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
                    table.PrimaryKey("PK_Reference_ScimSecurityEventDeliveries", x => x.Key);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimSecurityEventPrerequisites",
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
                    table.PrimaryKey("PK_Reference_ScimSecurityEventPrerequisites", x => new { x.Dependent, x.Required });
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimTextOrders",
                columns: table => new
                {
                    Key = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    TextOrder = table.Column<int>(type: "int", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Reference_ScimTextOrders", x => x.Key);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimUniquePolicies",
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
                    table.PrimaryKey("PK_Reference_ScimUniquePolicies", x => x.PolicyKey);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimAccountEvents",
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
                    table.PrimaryKey("PK_Reference_ScimAccountEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Reference_ScimAccountEvents_Reference_ScimAccounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Reference_ScimAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimAccountLinks",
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
                    table.PrimaryKey("PK_Reference_ScimAccountLinks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Reference_ScimAccountLinks_Reference_ScimAccounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Reference_ScimAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimManagedProfileFields",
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
                    table.PrimaryKey("PK_Reference_ScimManagedProfileFields", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Reference_ScimManagedProfileFields_Reference_ScimAccounts_Ac~",
                        column: x => x.AccountId,
                        principalTable: "Reference_ScimAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimJournalEntries",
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
                    table.PrimaryKey("PK_Reference_ScimJournalEntries", x => new { x.StorageKey, x.Revision });
                    table.ForeignKey(
                        name: "FK_Reference_ScimJournalEntries_Reference_ScimIdentityReservati~",
                        column: x => x.StorageKey,
                        principalTable: "Reference_ScimIdentityReservations",
                        principalColumn: "ReservationKey",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimResources",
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
                    table.PrimaryKey("PK_Reference_ScimResources", x => x.StorageKey);
                    table.UniqueConstraint("AK_Reference_ScimResources_InventoryDigest_StorageKey", x => new { x.InventoryDigest, x.StorageKey });
                    table.ForeignKey(
                        name: "DGFK_4BFD775C97211373AA9DF660_DC2923A3A526",
                        column: x => x.InventoryDigest,
                        principalTable: "Reference_ScimJournalInventories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Reference_ScimResources_Reference_ScimIdentityReservations_S~",
                        column: x => x.StorageKey,
                        principalTable: "Reference_ScimIdentityReservations",
                        principalColumn: "ReservationKey",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimResumeTargets",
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
                    table.PrimaryKey("PK_Reference_ScimResumeTargets", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Reference_ScimResumeTargets_Reference_ScimResumeOperations_O~",
                        column: x => x.Operation,
                        principalTable: "Reference_ScimResumeOperations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimAccountRights",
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
                    table.PrimaryKey("PK_Reference_ScimAccountRights", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Reference_ScimAccountRights_Reference_ScimAccountLinks_LinkId",
                        column: x => x.LinkId,
                        principalTable: "Reference_ScimAccountLinks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Reference_ScimAccountRights_Reference_ScimAccounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "Reference_ScimAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimAttributeValues",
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
                    table.PrimaryKey("PK_Reference_ScimAttributeValues", x => new { x.StorageKey, x.NodeNumber });
                    table.ForeignKey(
                        name: "FK_Reference_ScimAttributeValues_Reference_ScimAttributeValues_~",
                        columns: x => new { x.StorageKey, x.ParentNumber },
                        principalTable: "Reference_ScimAttributeValues",
                        principalColumns: new[] { "StorageKey", "NodeNumber" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Reference_ScimAttributeValues_Reference_ScimResources_Storag~",
                        column: x => x.StorageKey,
                        principalTable: "Reference_ScimResources",
                        principalColumn: "StorageKey",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimChannelVersions",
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
                    table.PrimaryKey("PK_Reference_ScimChannelVersions", x => new { x.StorageKey, x.ChannelId });
                    table.ForeignKey(
                        name: "FK_Reference_ScimChannelVersions_Reference_ScimResources_Storag~",
                        column: x => x.StorageKey,
                        principalTable: "Reference_ScimResources",
                        principalColumn: "StorageKey",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimDeviceCredentials",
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
                    table.PrimaryKey("PK_Reference_ScimDeviceCredentials", x => x.CredentialKey);
                    table.ForeignKey(
                        name: "FK_Reference_ScimDeviceCredentials_Reference_ScimResources_Stor~",
                        column: x => x.StorageKey,
                        principalTable: "Reference_ScimResources",
                        principalColumn: "StorageKey",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimDeviceGrantBases",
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
                    table.PrimaryKey("PK_Reference_ScimDeviceGrantBases", x => new { x.StorageKey, x.ActorKey, x.BasisKey });
                    table.ForeignKey(
                        name: "FK_Reference_ScimDeviceGrantBases_Reference_ScimResources_Stora~",
                        column: x => x.StorageKey,
                        principalTable: "Reference_ScimResources",
                        principalColumn: "StorageKey",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimDeviceGrants",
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
                    table.PrimaryKey("PK_Reference_ScimDeviceGrants", x => new { x.StorageKey, x.ActorKey });
                    table.ForeignKey(
                        name: "FK_Reference_ScimDeviceGrants_Reference_ScimResources_StorageKey",
                        column: x => x.StorageKey,
                        principalTable: "Reference_ScimResources",
                        principalColumn: "StorageKey",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimFieldOrigins",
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
                    table.PrimaryKey("PK_Reference_ScimFieldOrigins", x => new { x.StorageKey, x.FieldKey });
                    table.ForeignKey(
                        name: "FK_Reference_ScimFieldOrigins_Reference_ScimResources_StorageKey",
                        column: x => x.StorageKey,
                        principalTable: "Reference_ScimResources",
                        principalColumn: "StorageKey",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimGroupAffiliations",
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
                    table.PrimaryKey("PK_Reference_ScimGroupAffiliations", x => new { x.InventoryDigest, x.MemberKey, x.GroupKey });
                    table.ForeignKey(
                        name: "FK_Reference_ScimGroupAffiliations_Reference_ScimResources_Inve~",
                        columns: x => new { x.InventoryDigest, x.GroupKey },
                        principalTable: "Reference_ScimResources",
                        principalColumns: new[] { "InventoryDigest", "StorageKey" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Reference_ScimGroupAffiliations_Reference_ScimResources_Inv~1",
                        columns: x => new { x.InventoryDigest, x.MemberKey },
                        principalTable: "Reference_ScimResources",
                        principalColumns: new[] { "InventoryDigest", "StorageKey" },
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimGroupMembers",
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
                    table.PrimaryKey("PK_Reference_ScimGroupMembers", x => new { x.InventoryDigest, x.GroupKey, x.MemberKey });
                    table.ForeignKey(
                        name: "DGFK_3DFCA827405A0F475F97B45B_DC2923A3A526",
                        column: x => x.InventoryDigest,
                        principalTable: "Reference_ScimJournalInventories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Reference_ScimGroupMembers_Reference_ScimResources_Inventory~",
                        columns: x => new { x.InventoryDigest, x.GroupKey },
                        principalTable: "Reference_ScimResources",
                        principalColumns: new[] { "InventoryDigest", "StorageKey" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Reference_ScimGroupMembers_Reference_ScimResources_Inventor~1",
                        columns: x => new { x.InventoryDigest, x.MemberKey },
                        principalTable: "Reference_ScimResources",
                        principalColumns: new[] { "InventoryDigest", "StorageKey" },
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimGroups",
                columns: table => new
                {
                    StorageKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Reference_ScimGroups", x => x.StorageKey);
                    table.ForeignKey(
                        name: "FK_Reference_ScimGroups_Reference_ScimResources_StorageKey",
                        column: x => x.StorageKey,
                        principalTable: "Reference_ScimResources",
                        principalColumn: "StorageKey",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimMeBindings",
                columns: table => new
                {
                    SubjectDigest = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    StorageKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Reference_ScimMeBindings", x => x.SubjectDigest);
                    table.ForeignKey(
                        name: "FK_Reference_ScimMeBindings_Reference_ScimResources_StorageKey",
                        column: x => x.StorageKey,
                        principalTable: "Reference_ScimResources",
                        principalColumn: "StorageKey",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimMemberCarriers",
                columns: table => new
                {
                    StorageKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Carriers = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Reference_ScimMemberCarriers", x => x.StorageKey);
                    table.ForeignKey(
                        name: "FK_Reference_ScimMemberCarriers_Reference_ScimResources_Storage~",
                        column: x => x.StorageKey,
                        principalTable: "Reference_ScimResources",
                        principalColumn: "StorageKey",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimPrivateAttributes",
                columns: table => new
                {
                    StorageKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    Envelope = table.Column<byte[]>(type: "longblob", nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Reference_ScimPrivateAttributes", x => x.StorageKey);
                    table.ForeignKey(
                        name: "FK_Reference_ScimPrivateAttributes_Reference_ScimResources_Stor~",
                        column: x => x.StorageKey,
                        principalTable: "Reference_ScimResources",
                        principalColumn: "StorageKey",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimUniqueAttributes",
                columns: table => new
                {
                    Claim = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None),
                    StorageKey = table.Column<string>(type: "char(64)", unicode: false, fixedLength: true, maxLength: 64, nullable: false)
                        .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Reference_ScimUniqueAttributes", x => x.Claim);
                    table.ForeignKey(
                        name: "FK_Reference_ScimUniqueAttributes_Reference_ScimResources_Stora~",
                        column: x => x.StorageKey,
                        principalTable: "Reference_ScimResources",
                        principalColumn: "StorageKey",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimUsers",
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
                    table.PrimaryKey("PK_Reference_ScimUsers", x => x.StorageKey);
                    table.ForeignKey(
                        name: "FK_Reference_ScimUsers_Reference_ScimResources_StorageKey",
                        column: x => x.StorageKey,
                        principalTable: "Reference_ScimResources",
                        principalColumn: "StorageKey",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "Reference_ScimResumeChanges",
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
                    table.PrimaryKey("PK_Reference_ScimResumeChanges", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Reference_ScimResumeChanges_Reference_ScimResumeTargets_Part",
                        column: x => x.Part,
                        principalTable: "Reference_ScimResumeTargets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.InsertData(
                table: "Reference_ScimAdmissionState",
                columns: new[] { "Id", "Revision", "State" },
                values: new object[] { 1, 0L, "{}" });

            migrationBuilder.InsertData(
                table: "Reference_ScimSearchRateState",
                columns: new[] { "StorageKey", "Payload", "Revision" },
                values: new object[] { "0000000000000000000000000000000000000000000000000000000000000000", "{}", 0L });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimAccountEvents_AccountId",
                table: "Reference_ScimAccountEvents",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimAccountEvents_OperationId",
                table: "Reference_ScimAccountEvents",
                column: "OperationId");

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimAccountEvents_UtcTicks",
                table: "Reference_ScimAccountEvents",
                column: "UtcTicks");

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimAccountLinks_AccountId",
                table: "Reference_ScimAccountLinks",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimAccountLinks_EndedUtcTicks",
                table: "Reference_ScimAccountLinks",
                column: "EndedUtcTicks");

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimAccountLinks_SubjectKey",
                table: "Reference_ScimAccountLinks",
                column: "SubjectKey");

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimAccountRights_AccountId",
                table: "Reference_ScimAccountRights",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimAccountRights_LinkId",
                table: "Reference_ScimAccountRights",
                column: "LinkId");

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimAccounts_TargetScopeKey_Generation_Id",
                table: "Reference_ScimAccounts",
                columns: new[] { "TargetScopeKey", "Generation", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimAccounts_TargetScopeKey_OverrideExpires_Id",
                table: "Reference_ScimAccounts",
                columns: new[] { "TargetScopeKey", "OverrideExpires", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimAsyncOperations_Directory_OriginalIndex",
                table: "Reference_ScimAsyncOperations",
                columns: new[] { "Directory", "OriginalIndex" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimAsyncOperations_Directory_Revision_ExecutionOr~",
                table: "Reference_ScimAsyncOperations",
                columns: new[] { "Directory", "Revision", "ExecutionOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimAsyncOperations_Revision_Accepted_TransactionI~",
                table: "Reference_ScimAsyncOperations",
                columns: new[] { "Revision", "Accepted", "TransactionId", "NextAttempt" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimAsyncOperations_Revision_Completed",
                table: "Reference_ScimAsyncOperations",
                columns: new[] { "Revision", "Completed" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimAsyncOperations_SensitiveDeadline",
                table: "Reference_ScimAsyncOperations",
                column: "SensitiveDeadline");

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimAttributeValues_FieldKey_IsSortOccurrence_Scal~",
                table: "Reference_ScimAttributeValues",
                columns: new[] { "FieldKey", "IsSortOccurrence", "ScalarSortBucket" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimAttributeValues_FieldKey_StorageKey",
                table: "Reference_ScimAttributeValues",
                columns: new[] { "FieldKey", "StorageKey" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimAttributeValues_ManagerTargetKey_FieldKey",
                table: "Reference_ScimAttributeValues",
                columns: new[] { "ManagerTargetKey", "FieldKey" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimAttributeValues_StorageKey_ParentNumber",
                table: "Reference_ScimAttributeValues",
                columns: new[] { "StorageKey", "ParentNumber" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimChannelVersions_ChannelId_VersionToken",
                table: "Reference_ScimChannelVersions",
                columns: new[] { "ChannelId", "VersionToken" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimCursorReferences_ExpiresUtcTicks",
                table: "Reference_ScimCursorReferences",
                column: "ExpiresUtcTicks");

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimDeliveryDependencies_Message_Requires",
                table: "Reference_ScimDeliveryDependencies",
                columns: new[] { "Message", "Requires" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimDeliveryDependencies_Requires",
                table: "Reference_ScimDeliveryDependencies",
                column: "Requires");

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimDeliveryMessages_Destination_State_Due",
                table: "Reference_ScimDeliveryMessages",
                columns: new[] { "Destination", "State", "Due" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimDeliveryMessages_OperationId",
                table: "Reference_ScimDeliveryMessages",
                column: "OperationId");

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimDeliveryMessages_Pipeline_State_Due",
                table: "Reference_ScimDeliveryMessages",
                columns: new[] { "Pipeline", "State", "Due" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimDeliveryMessages_Pipeline_State_PayloadState_F~",
                table: "Reference_ScimDeliveryMessages",
                columns: new[] { "Pipeline", "State", "PayloadState", "Finished" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimDeliveryMessages_RecoveryId",
                table: "Reference_ScimDeliveryMessages",
                column: "RecoveryId");

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimDeliveryMessages_Stream_Sequence",
                table: "Reference_ScimDeliveryMessages",
                columns: new[] { "Stream", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimDeliveryNotices_Pipeline_Accepted_Due",
                table: "Reference_ScimDeliveryNotices",
                columns: new[] { "Pipeline", "Accepted", "Due" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimDeliveryNotices_Recovery",
                table: "Reference_ScimDeliveryNotices",
                column: "Recovery");

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimDeliveryRecoveries_Pipeline_Finished",
                table: "Reference_ScimDeliveryRecoveries",
                columns: new[] { "Pipeline", "Finished" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimDeliveryRecoveries_Pipeline_Pending_Due",
                table: "Reference_ScimDeliveryRecoveries",
                columns: new[] { "Pipeline", "Pending", "Due" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimDeliveryRecoveries_Stream",
                table: "Reference_ScimDeliveryRecoveries",
                column: "Stream");

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimDeliveryTransitions_Message_Number",
                table: "Reference_ScimDeliveryTransitions",
                columns: new[] { "Message", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimDeviceCredentials_StorageKey",
                table: "Reference_ScimDeviceCredentials",
                column: "StorageKey");

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimDeviceGrantBases_ActorKey_StorageKey",
                table: "Reference_ScimDeviceGrantBases",
                columns: new[] { "ActorKey", "StorageKey" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimDeviceGrantBases_BasisKey_ActorKey",
                table: "Reference_ScimDeviceGrantBases",
                columns: new[] { "BasisKey", "ActorKey" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimDeviceGrants_ActorKey_StorageKey",
                table: "Reference_ScimDeviceGrants",
                columns: new[] { "ActorKey", "StorageKey" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimFdoTransfers_Pipeline_EndedTicks",
                table: "Reference_ScimFdoTransfers",
                columns: new[] { "Pipeline", "EndedTicks" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimFdoTransfers_Pipeline_ExpiresTicks",
                table: "Reference_ScimFdoTransfers",
                columns: new[] { "Pipeline", "ExpiresTicks" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimGroupAffiliations_InventoryDigest_GroupKey_Mem~",
                table: "Reference_ScimGroupAffiliations",
                columns: new[] { "InventoryDigest", "GroupKey", "MemberKey" });

            migrationBuilder.CreateIndex(
                name: "DGIX_A5CF6381653951319617EF26_L",
                table: "Reference_ScimGroupMembers",
                columns: new[] { "InventoryDigest", "GroupKey", "MemberKey" });

            migrationBuilder.CreateIndex(
                name: "DGIX_D8BAC29406859C3ED92850E2_L",
                table: "Reference_ScimGroupMembers",
                columns: new[] { "InventoryDigest", "MemberKey", "GroupKey" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimGroupMembers_InventoryDigest_ExactTypeBucket",
                table: "Reference_ScimGroupMembers",
                columns: new[] { "InventoryDigest", "ExactTypeBucket" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimIdempotencyKeys_ExpiresUtcTicks",
                table: "Reference_ScimIdempotencyKeys",
                column: "ExpiresUtcTicks");

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimJournalEntries_ChangedUtcTicks_InventoryDigest",
                table: "Reference_ScimJournalEntries",
                columns: new[] { "ChangedUtcTicks", "InventoryDigest" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimJournalEntries_InventoryDigest_ChangedUtcTicks",
                table: "Reference_ScimJournalEntries",
                columns: new[] { "InventoryDigest", "ChangedUtcTicks" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimLifecycleReceipts_Stream_Sequence",
                table: "Reference_ScimLifecycleReceipts",
                columns: new[] { "Stream", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimManagedProfileFields_AccountId",
                table: "Reference_ScimManagedProfileFields",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimManagedProfileFields_ReleasedUtcTicks",
                table: "Reference_ScimManagedProfileFields",
                column: "ReleasedUtcTicks");

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimMeBindings_StorageKey",
                table: "Reference_ScimMeBindings",
                column: "StorageKey");

            migrationBuilder.CreateIndex(
                name: "DGIX_2A5AA4C338D84CECF2C42AFF_L",
                table: "Reference_ScimResources",
                columns: new[] { "InventoryDigest", "StorageKey" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimResources_DisplayKey",
                table: "Reference_ScimResources",
                column: "DisplayKey");

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimResources_ExternalKey",
                table: "Reference_ScimResources",
                column: "ExternalKey");

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimResources_InventoryDigest_CreatedUtcTicks",
                table: "Reference_ScimResources",
                columns: new[] { "InventoryDigest", "CreatedUtcTicks" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimResources_InventoryDigest_DisplayBucket",
                table: "Reference_ScimResources",
                columns: new[] { "InventoryDigest", "DisplayBucket" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimResources_InventoryDigest_ExternalBucket",
                table: "Reference_ScimResources",
                columns: new[] { "InventoryDigest", "ExternalBucket" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimResources_InventoryDigest_IdBucket",
                table: "Reference_ScimResources",
                columns: new[] { "InventoryDigest", "IdBucket" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimResources_InventoryDigest_IdOrderPrefix",
                table: "Reference_ScimResources",
                columns: new[] { "InventoryDigest", "IdOrderPrefix" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimResources_InventoryDigest_ModifiedUtcTicks",
                table: "Reference_ScimResources",
                columns: new[] { "InventoryDigest", "ModifiedUtcTicks" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimResources_InventoryDigest_VersionToken",
                table: "Reference_ScimResources",
                columns: new[] { "InventoryDigest", "VersionToken" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimResources_ScopeTypeKey_EndpointKey",
                table: "Reference_ScimResources",
                columns: new[] { "ScopeTypeKey", "EndpointKey" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimResumeChanges_Part_Revision",
                table: "Reference_ScimResumeChanges",
                columns: new[] { "Part", "Revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimResumeTargets_Operation",
                table: "Reference_ScimResumeTargets",
                column: "Operation");

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimSecurityEventDeliveries_Acknowledged",
                table: "Reference_ScimSecurityEventDeliveries",
                column: "Acknowledged");

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimSecurityEventDeliveries_CreationProof",
                table: "Reference_ScimSecurityEventDeliveries",
                column: "CreationProof");

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimSecurityEventDeliveries_Feed_Acknowledged_Crea~",
                table: "Reference_ScimSecurityEventDeliveries",
                columns: new[] { "Feed", "Acknowledged", "Created" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimSecurityEventDeliveries_Feed_DisclosureKey_Cre~",
                table: "Reference_ScimSecurityEventDeliveries",
                columns: new[] { "Feed", "DisclosureKey", "Created" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimSecurityEventDeliveries_Feed_DispatchOrder",
                table: "Reference_ScimSecurityEventDeliveries",
                columns: new[] { "Feed", "DispatchOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimSecurityEventDeliveries_Feed_NextAttempt",
                table: "Reference_ScimSecurityEventDeliveries",
                columns: new[] { "Feed", "NextAttempt" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimSecurityEventDeliveries_Feed_Processed",
                table: "Reference_ScimSecurityEventDeliveries",
                columns: new[] { "Feed", "Processed" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimSecurityEventDeliveries_Installation_Lease",
                table: "Reference_ScimSecurityEventDeliveries",
                columns: new[] { "Installation", "Lease" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimSecurityEventDeliveries_Installation_Receiver_~",
                table: "Reference_ScimSecurityEventDeliveries",
                columns: new[] { "Installation", "Receiver", "Lease" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimSecurityEventDeliveries_Releasable",
                table: "Reference_ScimSecurityEventDeliveries",
                column: "Releasable");

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimUniqueAttributes_StorageKey",
                table: "Reference_ScimUniqueAttributes",
                column: "StorageKey");

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimUniquePolicies_SchemaScope",
                table: "Reference_ScimUniquePolicies",
                column: "SchemaScope");

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimUsers_ScopedNameKey",
                table: "Reference_ScimUsers",
                column: "ScopedNameKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimUsers_UserNameBucket",
                table: "Reference_ScimUsers",
                column: "UserNameBucket");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Reference_ScimAccountEvents")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimAccountRights")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimAdmissionState")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimAsyncOperations")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimAttributeValues")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimChannelVersions")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimCoordinationLocks")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimCursorReferences")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimDeliveryDependencies")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimDeliveryMessages")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimDeliveryNotices")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimDeliveryPolicies")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimDeliveryRecoveries")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimDeliveryStreams")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimDeliveryTransitions")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimDeviceCreatorHolds")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimDeviceCredentials")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimDeviceGrantBases")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimDeviceGrantChanges")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimDeviceGrantGenerations")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimDeviceGrants")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimEntraBindings")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimFdoTransfers")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimFieldOrigins")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimGroupAffiliations")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimGroupMembers")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimGroups")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimIdempotencyKeys")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimIndexKeyEnvelopes")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimJournalEntries")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimLifecycleReceipts")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimManagedProfileFields")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimManagedProjectionReceipts")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimMeBindings")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimMemberCarriers")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimMembershipGeneration")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimPrivateAttributes")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimReferenceSources")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimResumeChanges")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimSearchRateState")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimSecurityEventDeletions")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimSecurityEventDeliveries")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimSecurityEventPrerequisites")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimTextOrders")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimUniqueAttributes")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimUniquePolicies")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimUsers")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimAccountLinks")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimResumeTargets")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimResources")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimAccounts")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimResumeOperations")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimJournalInventories")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");

            migrationBuilder.DropTable(
                name: "Reference_ScimIdentityReservations")
                .Annotation("Doka:MySql:CharSet", "utf8mb4");
        }
    }
}
