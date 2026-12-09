using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace InkLink.Engagements.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class PaymentHold : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "PaymentChargeId",
            schema: "engagements",
            table: "engagements",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "payment_inbox",
            schema: "engagements",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                ChargeId = table.Column<Guid>(type: "uuid", nullable: false),
                Type = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                Fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                ProcessedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_payment_inbox", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_payment_inbox_ChargeId",
            schema: "engagements",
            table: "payment_inbox",
            column: "ChargeId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "payment_inbox",
            schema: "engagements");

        migrationBuilder.DropColumn(
            name: "PaymentChargeId",
            schema: "engagements",
            table: "engagements");
    }
}
