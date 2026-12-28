using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Renaissance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddServicePointForms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ConsultationId",
                table: "ren_pharmacy_prescription",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "QuantityPrescribed",
                table: "ren_pharmacy_prescription",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SubstituteDose",
                table: "ren_pharmacy_prescription",
                type: "nvarchar(320)",
                maxLength: 320,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SubstituteDrug",
                table: "ren_pharmacy_prescription",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SubstituteReason",
                table: "ren_pharmacy_prescription",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Substituted",
                table: "ren_pharmacy_prescription",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "RecommendedSurgery",
                table: "ren_optometrist",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "SurgeryAccepted",
                table: "ren_optometrist",
                type: "bit",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SurgeryRefusalReason",
                table: "ren_optometrist",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "TonometryLeft",
                table: "ren_optometrist",
                type: "decimal(5,1)",
                precision: 5,
                scale: 1,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "TonometryRight",
                table: "ren_optometrist",
                type: "decimal(5,1)",
                precision: 5,
                scale: 1,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "MonthlyIncome",
                table: "patient",
                type: "decimal(14,0)",
                precision: 14,
                scale: 0,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CondomsDispensed",
                table: "ancillary_service",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "DewormingGiven",
                table: "ancillary_service",
                type: "bit",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "NetDispensed",
                table: "ancillary_service",
                type: "bit",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "program_drug",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CareProgramId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Category = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Dosage = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Frequency = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Duration = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    PreviousNames = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedDate = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedDate = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Archived = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_program_drug", x => x.Id);
                    table.ForeignKey(
                        name: "FK_program_drug_care_program_CareProgramId",
                        column: x => x.CareProgramId,
                        principalTable: "care_program",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "service_record",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PatientId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Module = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Answers = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedDate = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UpdatedDate = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Archived = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_service_record", x => x.Id);
                    table.ForeignKey(
                        name: "FK_service_record_patient_PatientId",
                        column: x => x.PatientId,
                        principalTable: "patient",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ren_pharmacy_prescription_ConsultationId",
                table: "ren_pharmacy_prescription",
                column: "ConsultationId");

            migrationBuilder.CreateIndex(
                name: "IX_program_drug_CareProgramId_Name",
                table: "program_drug",
                columns: new[] { "CareProgramId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_service_record_PatientId_Module",
                table: "service_record",
                columns: new[] { "PatientId", "Module" });

            // The new service points are opened once for the people whose work they are. Later changes made on
            // the Roles and Users pages are left alone, because this runs only here.
            migrationBuilder.Sql("""
                DECLARE @medreach uniqueidentifier = 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa';
                DECLARE @grants TABLE (RoleId uniqueidentifier NOT NULL, Module nvarchar(50) NOT NULL);

                INSERT INTO @grants (RoleId, Module)
                SELECT r.Id, m.Module
                FROM app_role r
                CROSS JOIN (VALUES ('CancerCare'), ('PostEyeSurgery'), ('Ecg')) AS m (Module)
                WHERE r.IsSystem = 1
                   OR r.Id = '99999999-9999-9999-9999-999999999999'
                   OR (r.Id = 'a1000000-0000-0000-0000-000000000002' AND m.Module = 'CancerCare')
                   OR (r.Id = 'a1000000-0000-0000-0000-000000000003' AND m.Module = 'Ecg')
                   OR (m.Module = 'PostEyeSurgery'
                       AND (r.TenantId IS NULL OR r.TenantId = @medreach)
                       AND EXISTS (SELECT 1 FROM role_module_access a WHERE a.RoleId = r.Id AND a.Module = 'Optometrists')
                       AND NOT EXISTS (SELECT 1 FROM role_module_access a WHERE a.RoleId = r.Id AND a.Module = 'Consultations'));

                INSERT INTO role_module_access (RoleId, Module)
                SELECT g.RoleId, g.Module FROM @grants g
                WHERE NOT EXISTS (SELECT 1 FROM role_module_access a WHERE a.RoleId = g.RoleId AND a.Module = g.Module);

                -- Staff whose access was set one by one keep their own list, so it needs the same addition.
                INSERT INTO user_module_access (UserId, Module)
                SELECT u.Id, g.Module
                FROM app_user u
                JOIN @grants g ON g.RoleId = u.RoleId
                WHERE u.TenantId = @medreach
                  AND EXISTS (SELECT 1 FROM user_module_access a WHERE a.UserId = u.Id)
                  AND NOT EXISTS (SELECT 1 FROM user_module_access a WHERE a.UserId = u.Id AND a.Module = g.Module)
                  AND (g.Module <> 'PostEyeSurgery'
                       OR EXISTS (SELECT 1 FROM user_module_access a WHERE a.UserId = u.Id AND a.Module = 'Optometrists'));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var table in new[] { "role_module_access", "user_module_access" })
            {
                migrationBuilder.Sql($"DELETE FROM {table} WHERE Module IN ('CancerCare', 'PostEyeSurgery', 'Ecg');");
            }

            migrationBuilder.DropTable(
                name: "program_drug");

            migrationBuilder.DropTable(
                name: "service_record");

            migrationBuilder.DropIndex(
                name: "IX_ren_pharmacy_prescription_ConsultationId",
                table: "ren_pharmacy_prescription");

            migrationBuilder.DropColumn(
                name: "ConsultationId",
                table: "ren_pharmacy_prescription");

            migrationBuilder.DropColumn(
                name: "QuantityPrescribed",
                table: "ren_pharmacy_prescription");

            migrationBuilder.DropColumn(
                name: "SubstituteDose",
                table: "ren_pharmacy_prescription");

            migrationBuilder.DropColumn(
                name: "SubstituteDrug",
                table: "ren_pharmacy_prescription");

            migrationBuilder.DropColumn(
                name: "SubstituteReason",
                table: "ren_pharmacy_prescription");

            migrationBuilder.DropColumn(
                name: "Substituted",
                table: "ren_pharmacy_prescription");

            migrationBuilder.DropColumn(
                name: "RecommendedSurgery",
                table: "ren_optometrist");

            migrationBuilder.DropColumn(
                name: "SurgeryAccepted",
                table: "ren_optometrist");

            migrationBuilder.DropColumn(
                name: "SurgeryRefusalReason",
                table: "ren_optometrist");

            migrationBuilder.DropColumn(
                name: "TonometryLeft",
                table: "ren_optometrist");

            migrationBuilder.DropColumn(
                name: "TonometryRight",
                table: "ren_optometrist");

            migrationBuilder.DropColumn(
                name: "MonthlyIncome",
                table: "patient");

            migrationBuilder.DropColumn(
                name: "CondomsDispensed",
                table: "ancillary_service");

            migrationBuilder.DropColumn(
                name: "DewormingGiven",
                table: "ancillary_service");

            migrationBuilder.DropColumn(
                name: "NetDispensed",
                table: "ancillary_service");
        }
    }
}
