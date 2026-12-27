using Doka.EntityFrameworkCore.MySql;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Doka.Scim.Accounts.Migrations
{
    /// <inheritdoc />
    public partial class ScheduleAsyncWorkAndIndexCleanup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MyApp_ScimFdoTransfers_EndedTicks",
                table: "MyApp_ScimFdoTransfers");

            migrationBuilder.DropIndex(
                name: "IX_MyApp_ScimFdoTransfers_ExpiresTicks",
                table: "MyApp_ScimFdoTransfers");

            migrationBuilder.DropIndex(
                name: "IX_MyApp_ScimAsyncOperations_Revision_Accepted_TransactionId",
                table: "MyApp_ScimAsyncOperations");

            migrationBuilder.AddColumn<string>(
                name: "Claim",
                table: "MyApp_ScimIdempotencyKeys",
                type: "varchar(32)",
                unicode: false,
                maxLength: 32,
                nullable: false,
                defaultValue: "")
                .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None);

            migrationBuilder.AddColumn<string>(
                name: "Pipeline",
                table: "MyApp_ScimFdoTransfers",
                type: "varchar(64)",
                unicode: false,
                maxLength: 64,
                nullable: true)
                .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None);

            migrationBuilder.AddColumn<int>(
                name: "PayloadState",
                table: "MyApp_ScimDeliveryMessages",
                type: "int",
                nullable: false,
                defaultValue: 0)
                .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None);

            migrationBuilder.AddColumn<int>(
                name: "Attempts",
                table: "MyApp_ScimAsyncOperations",
                type: "int",
                nullable: false,
                defaultValue: 0)
                .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None);

            migrationBuilder.AddColumn<long>(
                name: "NextAttempt",
                table: "MyApp_ScimAsyncOperations",
                type: "bigint",
                nullable: false,
                defaultValue: 0L)
                .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None);

            // WHY: The cleanup reads this column instead of the payload, so existing messages need their real state.
            migrationBuilder.Sql(
                """
                UPDATE MyApp_ScimDeliveryMessages
                SET PayloadState = 1
                WHERE Payload IS NOT NULL;
                """);

            // WHY: A route is copied only when exactly one matches. Every other transfer loses its voucher copy, because
            // no route may use it.
            migrationBuilder.Sql(
                """
                UPDATE MyApp_ScimFdoTransfers
                SET Pipeline = (
                    SELECT CASE WHEN COUNT(DISTINCT message.Pipeline) = 1 THEN MIN(message.Pipeline) END
                    FROM MyApp_ScimDeliveryMessages message
                    WHERE message.OperationId = MyApp_ScimFdoTransfers.OperationId
                        AND message.Tenant = MyApp_ScimFdoTransfers.Tenant
                        AND message.Source = MyApp_ScimFdoTransfers.Source
                        AND message.Target = MyApp_ScimFdoTransfers.Owner
                        AND message.Mapping = MyApp_ScimFdoTransfers.Mapping
                        AND message.Generation = MyApp_ScimFdoTransfers.Generation
                        AND message.ResourceId = MyApp_ScimFdoTransfers.ResourceId
                )
                WHERE Pipeline IS NULL;
                """);

            migrationBuilder.Sql(
                """
                UPDATE MyApp_ScimFdoTransfers
                SET Envelope = NULL, ErasureReason = 'transfer-unassigned', Revision = Revision + 1
                WHERE Pipeline IS NULL AND Envelope IS NOT NULL;
                """);

            // WHY: The defaults only fill existing rows. Without them, an instance of the earlier build fails on its
            // first insert instead of storing a wrong state.
            migrationBuilder.AlterColumn<string>(
                name: "Claim",
                table: "MyApp_ScimIdempotencyKeys",
                type: "varchar(32)",
                unicode: false,
                maxLength: 32,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "varchar(32)",
                oldUnicode: false,
                oldMaxLength: 32,
                oldDefaultValue: "")
                .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                .OldAnnotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None);

            migrationBuilder.AlterColumn<int>(
                name: "PayloadState",
                table: "MyApp_ScimDeliveryMessages",
                type: "int",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int",
                oldDefaultValue: 0)
                .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                .OldAnnotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None);

            migrationBuilder.AlterColumn<int>(
                name: "Attempts",
                table: "MyApp_ScimAsyncOperations",
                type: "int",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int",
                oldDefaultValue: 0)
                .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                .OldAnnotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None);

            migrationBuilder.AlterColumn<long>(
                name: "NextAttempt",
                table: "MyApp_ScimAsyncOperations",
                type: "bigint",
                nullable: false,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldDefaultValue: 0L)
                .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                .OldAnnotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None);

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimFdoTransfers_Pipeline_EndedTicks",
                table: "MyApp_ScimFdoTransfers",
                columns: new[] { "Pipeline", "EndedTicks" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimFdoTransfers_Pipeline_ExpiresTicks",
                table: "MyApp_ScimFdoTransfers",
                columns: new[] { "Pipeline", "ExpiresTicks" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimDeliveryRecoveries_Pipeline_Finished",
                table: "MyApp_ScimDeliveryRecoveries",
                columns: new[] { "Pipeline", "Finished" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimDeliveryMessages_Pipeline_State_PayloadState_Finis~",
                table: "MyApp_ScimDeliveryMessages",
                columns: new[] { "Pipeline", "State", "PayloadState", "Finished" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimAsyncOperations_Directory_Revision_ExecutionOrder",
                table: "MyApp_ScimAsyncOperations",
                columns: new[] { "Directory", "Revision", "ExecutionOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimAsyncOperations_Revision_Accepted_TransactionId_Ne~",
                table: "MyApp_ScimAsyncOperations",
                columns: new[] { "Revision", "Accepted", "TransactionId", "NextAttempt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MyApp_ScimFdoTransfers_Pipeline_EndedTicks",
                table: "MyApp_ScimFdoTransfers");

            migrationBuilder.DropIndex(
                name: "IX_MyApp_ScimFdoTransfers_Pipeline_ExpiresTicks",
                table: "MyApp_ScimFdoTransfers");

            migrationBuilder.DropIndex(
                name: "IX_MyApp_ScimDeliveryRecoveries_Pipeline_Finished",
                table: "MyApp_ScimDeliveryRecoveries");

            migrationBuilder.DropIndex(
                name: "IX_MyApp_ScimDeliveryMessages_Pipeline_State_PayloadState_Finis~",
                table: "MyApp_ScimDeliveryMessages");

            migrationBuilder.DropIndex(
                name: "IX_MyApp_ScimAsyncOperations_Directory_Revision_ExecutionOrder",
                table: "MyApp_ScimAsyncOperations");

            migrationBuilder.DropIndex(
                name: "IX_MyApp_ScimAsyncOperations_Revision_Accepted_TransactionId_Ne~",
                table: "MyApp_ScimAsyncOperations");

            migrationBuilder.DropColumn(
                name: "Claim",
                table: "MyApp_ScimIdempotencyKeys")
                .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None);

            migrationBuilder.DropColumn(
                name: "Pipeline",
                table: "MyApp_ScimFdoTransfers")
                .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None);

            migrationBuilder.DropColumn(
                name: "PayloadState",
                table: "MyApp_ScimDeliveryMessages")
                .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None);

            migrationBuilder.DropColumn(
                name: "Attempts",
                table: "MyApp_ScimAsyncOperations")
                .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None);

            migrationBuilder.DropColumn(
                name: "NextAttempt",
                table: "MyApp_ScimAsyncOperations")
                .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None);

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimFdoTransfers_EndedTicks",
                table: "MyApp_ScimFdoTransfers",
                column: "EndedTicks");

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimFdoTransfers_ExpiresTicks",
                table: "MyApp_ScimFdoTransfers",
                column: "ExpiresTicks");

            migrationBuilder.CreateIndex(
                name: "IX_MyApp_ScimAsyncOperations_Revision_Accepted_TransactionId",
                table: "MyApp_ScimAsyncOperations",
                columns: new[] { "Revision", "Accepted", "TransactionId" });
        }
    }
}
