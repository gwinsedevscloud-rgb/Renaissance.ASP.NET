using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Renaissance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SeparateTabletsRolesAndServicesByOrganization : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropPrimaryKey(
                name: "PK_module_referral_link",
                table: "module_referral_link");

            migrationBuilder.DropPrimaryKey(
                name: "PK_hospital_module_config",
                table: "hospital_module_config");

            migrationBuilder.DropPrimaryKey(
                name: "PK_field_device",
                table: "field_device");

            migrationBuilder.DropIndex(
                name: "IX_app_role_Name",
                table: "app_role");

            migrationBuilder.AddColumn<Guid>(
                name: "TenantId",
                table: "module_referral_link",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "TenantId",
                table: "hospital_module_config",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "TenantId",
                table: "field_device",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "BaseRoleId",
                table: "app_role",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "TenantId",
                table: "app_role",
                type: "uniqueidentifier",
                nullable: true);

            // Existing tablets go to the organization of whoever last used them, so approvals carry over.
            // A username found in several organizations, or none, is treated as the default organization.
            migrationBuilder.Sql(@"
                UPDATE d SET TenantId = COALESCE(owner.TenantId, 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa')
                FROM field_device d
                OUTER APPLY (
                    SELECT TOP 1 u.TenantId FROM app_user u
                    WHERE u.UserName = d.LastActor AND u.TenantId IS NOT NULL
                    ORDER BY CASE WHEN u.TenantId = 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa' THEN 0 ELSE 1 END, u.TenantId
                ) owner;");

            migrationBuilder.AddPrimaryKey(
                name: "PK_module_referral_link",
                table: "module_referral_link",
                columns: new[] { "TenantId", "SourceModule", "TargetModule" });

            migrationBuilder.AddPrimaryKey(
                name: "PK_hospital_module_config",
                table: "hospital_module_config",
                columns: new[] { "TenantId", "Module" });

            migrationBuilder.AddPrimaryKey(
                name: "PK_field_device",
                table: "field_device",
                columns: new[] { "TenantId", "DeviceId" });

            migrationBuilder.CreateIndex(
                name: "IX_app_role_TenantId_Name",
                table: "app_role",
                columns: new[] { "TenantId", "Name" },
                unique: true,
                filter: "[Archived] = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropPrimaryKey(
                name: "PK_module_referral_link",
                table: "module_referral_link");

            migrationBuilder.DropPrimaryKey(
                name: "PK_hospital_module_config",
                table: "hospital_module_config");

            migrationBuilder.DropPrimaryKey(
                name: "PK_field_device",
                table: "field_device");

            migrationBuilder.DropIndex(
                name: "IX_app_role_TenantId_Name",
                table: "app_role");

            migrationBuilder.DropColumn(
                name: "TenantId",
                table: "module_referral_link");

            migrationBuilder.DropColumn(
                name: "TenantId",
                table: "hospital_module_config");

            migrationBuilder.DropColumn(
                name: "TenantId",
                table: "field_device");

            migrationBuilder.DropColumn(
                name: "BaseRoleId",
                table: "app_role");

            migrationBuilder.DropColumn(
                name: "TenantId",
                table: "app_role");

            migrationBuilder.AddPrimaryKey(
                name: "PK_module_referral_link",
                table: "module_referral_link",
                columns: new[] { "SourceModule", "TargetModule" });

            migrationBuilder.AddPrimaryKey(
                name: "PK_hospital_module_config",
                table: "hospital_module_config",
                column: "Module");

            migrationBuilder.AddPrimaryKey(
                name: "PK_field_device",
                table: "field_device",
                column: "DeviceId");

            migrationBuilder.CreateIndex(
                name: "IX_app_role_Name",
                table: "app_role",
                column: "Name",
                unique: true);
        }
    }
}
