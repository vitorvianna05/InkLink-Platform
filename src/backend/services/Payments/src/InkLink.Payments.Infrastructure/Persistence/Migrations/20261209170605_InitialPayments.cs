using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace InkLink.Payments.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class InitialPayments : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "payments");

        migrationBuilder.CreateTable(
            name: "notification_inbox",
            schema: "payments",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Provider = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                EventId = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                ChargeExternalId = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                ChargeCode = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                RecipientExternalId = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                ReceivedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ProcessedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                Outcome = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                Attempts = table.Column<int>(type: "integer", nullable: false),
                LastError = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                NextAttemptAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                QuarantinedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_notification_inbox", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "outbox",
            schema: "payments",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ChargeId = table.Column<Guid>(type: "uuid", nullable: false),
                Type = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                RoutingKey = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                Payload = table.Column<string>(type: "jsonb", nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                PublishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                Attempts = table.Column<int>(type: "integer", nullable: false),
                LastError = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                NextAttemptAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                QuarantinedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_outbox", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "recipients",
            schema: "payments",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ArtistAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                Provider = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                ExternalId = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                DocumentType = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                BankCode = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                BankAccountLastFour = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: false),
                RequestKey = table.Column<Guid>(type: "uuid", nullable: false),
                RequestFingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                CheckedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_recipients", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "charges",
            schema: "payments",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                EngagementId = table.Column<Guid>(type: "uuid", nullable: false),
                ProposalId = table.Column<Guid>(type: "uuid", nullable: false),
                ClientId = table.Column<Guid>(type: "uuid", nullable: false),
                ArtistAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                RecipientId = table.Column<Guid>(type: "uuid", nullable: false),
                Method = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                TotalCents = table.Column<long>(type: "bigint", nullable: false),
                PlatformFeeCents = table.Column<long>(type: "bigint", nullable: false),
                ArtistShareCents = table.Column<long>(type: "bigint", nullable: false),
                FeeBasisPoints = table.Column<int>(type: "integer", nullable: false),
                Provider = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                Code = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                ExternalId = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                PixCopyPaste = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                PixExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                CardBrand = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                CardLastFour = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: true),
                FailureReason = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                RequestKey = table.Column<Guid>(type: "uuid", nullable: false),
                RequestFingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                PaidAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                FinishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                LateRefund = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                Diagnostic = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_charges", x => x.Id);
                table.CheckConstraint("ck_fee", "\"FeeBasisPoints\" BETWEEN 0 AND 10000");
                table.CheckConstraint("ck_participants", "\"ClientId\" <> \"ArtistAccountId\"");
                table.CheckConstraint("ck_split", "\"PlatformFeeCents\" + \"ArtistShareCents\" = \"TotalCents\" AND \"TotalCents\" > 0 AND \"PlatformFeeCents\" >= 0 AND \"ArtistShareCents\" >= 0");
                table.ForeignKey(
                    name: "FK_charges_recipients_RecipientId",
                    column: x => x.RecipientId,
                    principalSchema: "payments",
                    principalTable: "recipients",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_charges_active_proposal",
            schema: "payments",
            table: "charges",
            column: "ProposalId",
            unique: true,
            filter: "\"Status\" IN ('Processing', 'Pending')");

        migrationBuilder.CreateIndex(
            name: "IX_charges_ClientId_RequestKey",
            schema: "payments",
            table: "charges",
            columns: new[] { "ClientId", "RequestKey" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_charges_Code",
            schema: "payments",
            table: "charges",
            column: "Code",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_charges_EngagementId_Id",
            schema: "payments",
            table: "charges",
            columns: new[] { "EngagementId", "Id" });

        migrationBuilder.CreateIndex(
            name: "IX_charges_LateRefund",
            schema: "payments",
            table: "charges",
            column: "LateRefund",
            filter: "\"LateRefund\" = 'Required'");

        migrationBuilder.CreateIndex(
            name: "IX_charges_Provider_ExternalId",
            schema: "payments",
            table: "charges",
            columns: new[] { "Provider", "ExternalId" },
            unique: true,
            filter: "\"ExternalId\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_charges_RecipientId",
            schema: "payments",
            table: "charges",
            column: "RecipientId");

        migrationBuilder.CreateIndex(
            name: "IX_charges_Status_CreatedAt",
            schema: "payments",
            table: "charges",
            columns: new[] { "Status", "CreatedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_charges_Status_ExpiresAt",
            schema: "payments",
            table: "charges",
            columns: new[] { "Status", "ExpiresAt" });

        migrationBuilder.CreateIndex(
            name: "IX_notification_inbox_ProcessedAt_NextAttemptAt",
            schema: "payments",
            table: "notification_inbox",
            columns: new[] { "ProcessedAt", "NextAttemptAt" });

        migrationBuilder.CreateIndex(
            name: "IX_notification_inbox_Provider_EventId",
            schema: "payments",
            table: "notification_inbox",
            columns: new[] { "Provider", "EventId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_outbox_ChargeId_Type",
            schema: "payments",
            table: "outbox",
            columns: new[] { "ChargeId", "Type" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_outbox_PublishedAt_CreatedAt",
            schema: "payments",
            table: "outbox",
            columns: new[] { "PublishedAt", "CreatedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_recipients_ArtistAccountId",
            schema: "payments",
            table: "recipients",
            column: "ArtistAccountId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_recipients_Provider_ExternalId",
            schema: "payments",
            table: "recipients",
            columns: new[] { "Provider", "ExternalId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_recipients_Status_CheckedAt",
            schema: "payments",
            table: "recipients",
            columns: new[] { "Status", "CheckedAt" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "charges",
            schema: "payments");

        migrationBuilder.DropTable(
            name: "notification_inbox",
            schema: "payments");

        migrationBuilder.DropTable(
            name: "outbox",
            schema: "payments");

        migrationBuilder.DropTable(
            name: "recipients",
            schema: "payments");
    }
}
