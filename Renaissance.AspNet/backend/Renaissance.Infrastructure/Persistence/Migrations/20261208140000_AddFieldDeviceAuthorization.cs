using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Renaissance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    [DbContext(typeof(Renaissance.Infrastructure.Persistence.RenaissanceDbContext))]
    [Migration("20261208140000_AddFieldDeviceAuthorization")]
    public partial class AddFieldDeviceAuthorization : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Status",
                table: "field_device",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Authorized");

            migrationBuilder.AddColumn<DateTime>(
                name: "AuthorizedAtUtc",
                table: "field_device",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AuthorizedBy",
                table: "field_device",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "BlockedAtUtc",
                table: "field_device",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BlockedBy",
                table: "field_device",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_field_device_Status",
                table: "field_device",
                column: "Status");

            // Existing tablets keep working; only newly joining devices start as Pending.
            migrationBuilder.Sql("""
                UPDATE field_device
                SET Status = N'Authorized',
                    AuthorizedAtUtc = ISNULL(AuthorizedAtUtc, FirstSeenUtc),
                    AuthorizedBy = ISNULL(AuthorizedBy, N'migration')
                WHERE Status IS NULL OR Status = N'' OR Status = N'Authorized';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_field_device_Status",
                table: "field_device");

            migrationBuilder.DropColumn(name: "BlockedBy", table: "field_device");
            migrationBuilder.DropColumn(name: "BlockedAtUtc", table: "field_device");
            migrationBuilder.DropColumn(name: "AuthorizedBy", table: "field_device");
            migrationBuilder.DropColumn(name: "AuthorizedAtUtc", table: "field_device");
            migrationBuilder.DropColumn(name: "Status", table: "field_device");
        }
    }
}
