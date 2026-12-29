using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Renaissance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddStaffEmail : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Email",
                table: "app_user",
                type: "nvarchar(254)",
                maxLength: 254,
                nullable: true);

            // Once: MedReach's M&E officers, who until now had only reports and administration, can open patient care too.
            // Changes made to the role afterwards are left alone.
            migrationBuilder.Sql(@"
DECLARE @tenant uniqueidentifier = 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa';
DECLARE @modules TABLE (Name nvarchar(50));
INSERT INTO @modules (Name) VALUES
    ('Clients'), ('Triage'), ('Consultations'), ('Pharmacy'), ('Laboratory'), ('Dental'), ('Ancillary'), ('Optometrists'),
    ('Ophthalmologists'), ('ClientDashboard'), ('SecondaryOutreach'), ('CancerCare'), ('PostEyeSurgery'), ('Ecg');
DECLARE @roles TABLE (Id uniqueidentifier);
INSERT INTO @roles (Id)
    SELECT r.Id FROM app_role r
    WHERE r.TenantId = @tenant
        AND (r.Id = 'a1000000-0000-0000-0000-000000000004' OR r.Name = N'M&E')
        AND EXISTS (SELECT 1 FROM role_module_access a WHERE a.RoleId = r.Id AND a.Module = 'Administration');
INSERT INTO role_module_access (RoleId, Module)
    SELECT r.Id, m.Name FROM @roles r CROSS JOIN @modules m
    WHERE NOT EXISTS (SELECT 1 FROM role_module_access a WHERE a.RoleId = r.Id AND a.Module = m.Name);
INSERT INTO user_module_access (UserId, Module)
    SELECT u.Id, m.Name FROM app_user u CROSS JOIN @modules m
    WHERE u.TenantId = @tenant AND u.RoleId IN (SELECT Id FROM @roles)
        AND EXISTS (SELECT 1 FROM user_module_access a WHERE a.UserId = u.Id AND a.Module = 'Administration')
        AND NOT EXISTS (SELECT 1 FROM user_module_access a WHERE a.UserId = u.Id AND a.Module = m.Name);
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Email",
                table: "app_user");
        }
    }
}
