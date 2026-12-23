using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Renaissance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOutreachStockAndUniqueNumbers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "outreach_stock_item",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CareProgramId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Category = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Unit = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    QuantityReceived = table.Column<int>(type: "int", nullable: false),
                    QuantityOnHand = table.Column<int>(type: "int", nullable: false),
                    LowStockLevel = table.Column<int>(type: "int", nullable: false),
                    GivePerRegistration = table.Column<bool>(type: "bit", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedDate = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedDate = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Archived = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_outreach_stock_item", x => x.Id);
                    table.ForeignKey(
                        name: "FK_outreach_stock_item_care_program_CareProgramId",
                        column: x => x.CareProgramId,
                        principalTable: "care_program",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "outreach_stock_movement",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StockItemId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Change = table.Column<int>(type: "int", nullable: false),
                    Shortfall = table.Column<int>(type: "int", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    SourceRecordId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_outreach_stock_movement", x => x.Id);
                    table.ForeignKey(
                        name: "FK_outreach_stock_movement_outreach_stock_item_StockItemId",
                        column: x => x.StockItemId,
                        principalTable: "outreach_stock_item",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // Numbers issued twice before this release keep the first holder; later ones get a suffix so none are lost.
            migrationBuilder.Sql(@"
                WITH numbered AS (
                    SELECT RegistrationCode,
                           ROW_NUMBER() OVER (PARTITION BY CareProgramId, RegistrationCode ORDER BY CreatedDate, Id) AS Copy
                    FROM secondary_outreach_registration
                    WHERE RegistrationCode IS NOT NULL)
                UPDATE numbered
                SET RegistrationCode = LEFT(RegistrationCode, 44) + '-D' + CAST(Copy AS varchar(4))
                WHERE Copy > 1;");

            // Staff now only work on outreaches they belong to. Add current staff to the running ones so nobody is locked out.
            migrationBuilder.Sql(@"
                INSERT INTO care_program_staff (CareProgramId, UserId)
                SELECT p.Id, u.Id
                FROM care_program p
                JOIN app_user u ON u.TenantId = p.TenantId AND u.Archived = 0 AND u.IsActive = 1
                JOIN app_role r ON r.Id = u.RoleId AND r.IsSystem = 0
                WHERE p.Archived = 0 AND p.Status = 'Active'
                  AND NOT EXISTS (SELECT 1 FROM care_program_staff s WHERE s.CareProgramId = p.Id AND s.UserId = u.Id);");

            migrationBuilder.CreateIndex(
                name: "IX_secondary_outreach_registration_CareProgramId_RegistrationCode",
                table: "secondary_outreach_registration",
                columns: new[] { "CareProgramId", "RegistrationCode" },
                unique: true,
                filter: "[RegistrationCode] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_outreach_stock_item_CareProgramId_Name",
                table: "outreach_stock_item",
                columns: new[] { "CareProgramId", "Name" },
                unique: true,
                filter: "[Archived] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_outreach_stock_movement_SourceRecordId",
                table: "outreach_stock_movement",
                column: "SourceRecordId");

            migrationBuilder.CreateIndex(
                name: "IX_outreach_stock_movement_StockItemId",
                table: "outreach_stock_movement",
                column: "StockItemId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "outreach_stock_movement");

            migrationBuilder.DropTable(
                name: "outreach_stock_item");

            migrationBuilder.DropIndex(
                name: "IX_secondary_outreach_registration_CareProgramId_RegistrationCode",
                table: "secondary_outreach_registration");
        }
    }
}
