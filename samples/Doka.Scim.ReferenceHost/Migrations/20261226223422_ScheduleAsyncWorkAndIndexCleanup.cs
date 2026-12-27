using Doka.EntityFrameworkCore.MySql;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Doka.Scim.ReferenceHost.Migrations
{
    /// <inheritdoc />
    public partial class ScheduleAsyncWorkAndIndexCleanup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Reference_ScimFdoTransfers_EndedTicks",
                table: "Reference_ScimFdoTransfers");

            migrationBuilder.DropIndex(
                name: "IX_Reference_ScimFdoTransfers_ExpiresTicks",
                table: "Reference_ScimFdoTransfers");

            migrationBuilder.DropIndex(
                name: "IX_Reference_ScimAsyncOperations_Revision_Accepted_TransactionId",
                table: "Reference_ScimAsyncOperations");

            migrationBuilder.AddColumn<string>(
                name: "Claim",
                table: "Reference_ScimIdempotencyKeys",
                type: "varchar(32)",
                unicode: false,
                maxLength: 32,
                nullable: false,
                defaultValue: "")
                .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None);

            migrationBuilder.AddColumn<string>(
                name: "Pipeline",
                table: "Reference_ScimFdoTransfers",
                type: "varchar(64)",
                unicode: false,
                maxLength: 64,
                nullable: true)
                .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None);

            migrationBuilder.AddColumn<int>(
                name: "PayloadState",
                table: "Reference_ScimDeliveryMessages",
                type: "int",
                nullable: false,
                defaultValue: 0)
                .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None);

            migrationBuilder.AddColumn<int>(
                name: "Attempts",
                table: "Reference_ScimAsyncOperations",
                type: "int",
                nullable: false,
                defaultValue: 0)
                .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None);

            migrationBuilder.AddColumn<long>(
                name: "NextAttempt",
                table: "Reference_ScimAsyncOperations",
                type: "bigint",
                nullable: false,
                defaultValue: 0L)
                .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None);

            // WHY: The cleanup reads this column instead of the payload, so existing messages need their real state.
            migrationBuilder.Sql(
                """
                UPDATE Reference_ScimDeliveryMessages
                SET PayloadState = 1
                WHERE Payload IS NOT NULL;
                """);

            // WHY: A route is copied only when exactly one matches. Every other transfer loses its voucher copy, because
            // no route may use it.
            migrationBuilder.Sql(
                """
                UPDATE Reference_ScimFdoTransfers
                SET Pipeline = (
                    SELECT CASE WHEN COUNT(DISTINCT message.Pipeline) = 1 THEN MIN(message.Pipeline) END
                    FROM Reference_ScimDeliveryMessages message
                    WHERE message.OperationId = Reference_ScimFdoTransfers.OperationId
                        AND message.Tenant = Reference_ScimFdoTransfers.Tenant
                        AND message.Source = Reference_ScimFdoTransfers.Source
                        AND message.Target = Reference_ScimFdoTransfers.Owner
                        AND message.Mapping = Reference_ScimFdoTransfers.Mapping
                        AND message.Generation = Reference_ScimFdoTransfers.Generation
                        AND message.ResourceId = Reference_ScimFdoTransfers.ResourceId
                )
                WHERE Pipeline IS NULL;
                """);

            migrationBuilder.Sql(
                """
                UPDATE Reference_ScimFdoTransfers
                SET Envelope = NULL, ErasureReason = 'transfer-unassigned', Revision = Revision + 1
                WHERE Pipeline IS NULL AND Envelope IS NOT NULL;
                """);

            // WHY: The defaults only fill existing rows. Without them, an instance of the earlier build fails on its
            // first insert instead of storing a wrong state.
            migrationBuilder.AlterColumn<string>(
                name: "Claim",
                table: "Reference_ScimIdempotencyKeys",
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
                table: "Reference_ScimDeliveryMessages",
                type: "int",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int",
                oldDefaultValue: 0)
                .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                .OldAnnotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None);

            migrationBuilder.AlterColumn<int>(
                name: "Attempts",
                table: "Reference_ScimAsyncOperations",
                type: "int",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int",
                oldDefaultValue: 0)
                .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                .OldAnnotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None);

            migrationBuilder.AlterColumn<long>(
                name: "NextAttempt",
                table: "Reference_ScimAsyncOperations",
                type: "bigint",
                nullable: false,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldDefaultValue: 0L)
                .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None)
                .OldAnnotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None);

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimFdoTransfers_Pipeline_EndedTicks",
                table: "Reference_ScimFdoTransfers",
                columns: new[] { "Pipeline", "EndedTicks" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimFdoTransfers_Pipeline_ExpiresTicks",
                table: "Reference_ScimFdoTransfers",
                columns: new[] { "Pipeline", "ExpiresTicks" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimDeliveryRecoveries_Pipeline_Finished",
                table: "Reference_ScimDeliveryRecoveries",
                columns: new[] { "Pipeline", "Finished" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimDeliveryMessages_Pipeline_State_PayloadState_F~",
                table: "Reference_ScimDeliveryMessages",
                columns: new[] { "Pipeline", "State", "PayloadState", "Finished" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimAsyncOperations_Directory_Revision_ExecutionOr~",
                table: "Reference_ScimAsyncOperations",
                columns: new[] { "Directory", "Revision", "ExecutionOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimAsyncOperations_Revision_Accepted_TransactionI~",
                table: "Reference_ScimAsyncOperations",
                columns: new[] { "Revision", "Accepted", "TransactionId", "NextAttempt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Reference_ScimFdoTransfers_Pipeline_EndedTicks",
                table: "Reference_ScimFdoTransfers");

            migrationBuilder.DropIndex(
                name: "IX_Reference_ScimFdoTransfers_Pipeline_ExpiresTicks",
                table: "Reference_ScimFdoTransfers");

            migrationBuilder.DropIndex(
                name: "IX_Reference_ScimDeliveryRecoveries_Pipeline_Finished",
                table: "Reference_ScimDeliveryRecoveries");

            migrationBuilder.DropIndex(
                name: "IX_Reference_ScimDeliveryMessages_Pipeline_State_PayloadState_F~",
                table: "Reference_ScimDeliveryMessages");

            migrationBuilder.DropIndex(
                name: "IX_Reference_ScimAsyncOperations_Directory_Revision_ExecutionOr~",
                table: "Reference_ScimAsyncOperations");

            migrationBuilder.DropIndex(
                name: "IX_Reference_ScimAsyncOperations_Revision_Accepted_TransactionI~",
                table: "Reference_ScimAsyncOperations");

            migrationBuilder.DropColumn(
                name: "Claim",
                table: "Reference_ScimIdempotencyKeys")
                .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None);

            migrationBuilder.DropColumn(
                name: "Pipeline",
                table: "Reference_ScimFdoTransfers")
                .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None);

            migrationBuilder.DropColumn(
                name: "PayloadState",
                table: "Reference_ScimDeliveryMessages")
                .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None);

            migrationBuilder.DropColumn(
                name: "Attempts",
                table: "Reference_ScimAsyncOperations")
                .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None);

            migrationBuilder.DropColumn(
                name: "NextAttempt",
                table: "Reference_ScimAsyncOperations")
                .Annotation("Doka:MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.None);

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimFdoTransfers_EndedTicks",
                table: "Reference_ScimFdoTransfers",
                column: "EndedTicks");

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimFdoTransfers_ExpiresTicks",
                table: "Reference_ScimFdoTransfers",
                column: "ExpiresTicks");

            migrationBuilder.CreateIndex(
                name: "IX_Reference_ScimAsyncOperations_Revision_Accepted_TransactionId",
                table: "Reference_ScimAsyncOperations",
                columns: new[] { "Revision", "Accepted", "TransactionId" });
        }
    }
}
