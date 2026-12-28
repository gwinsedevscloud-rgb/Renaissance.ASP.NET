using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Renaissance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddNetGivenAtAncillary : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "AncillaryId",
                table: "ren_pharmacy_prescription",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ren_pharmacy_prescription_AncillaryId",
                table: "ren_pharmacy_prescription",
                column: "AncillaryId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ren_pharmacy_prescription_AncillaryId",
                table: "ren_pharmacy_prescription");

            migrationBuilder.DropColumn(
                name: "AncillaryId",
                table: "ren_pharmacy_prescription");
        }
    }
}
