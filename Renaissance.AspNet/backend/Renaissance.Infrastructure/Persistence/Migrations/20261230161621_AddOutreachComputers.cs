using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Renaissance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOutreachComputers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ComputerKeyHash",
                table: "field_device",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ConnectedByUserId",
                table: "field_device",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "cloud_connection",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ComputerId = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    Label = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    CloudAddress = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    ProtectedKey = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    ConnectedBy = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    ConnectedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    LastOnlineUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastSentUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastDownloadUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Refused = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_cloud_connection", x => x.TenantId);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "cloud_connection");

            migrationBuilder.DropColumn(
                name: "ComputerKeyHash",
                table: "field_device");

            migrationBuilder.DropColumn(
                name: "ConnectedByUserId",
                table: "field_device");
        }
    }
}
