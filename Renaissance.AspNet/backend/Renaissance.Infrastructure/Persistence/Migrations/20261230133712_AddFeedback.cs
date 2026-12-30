using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Renaissance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddFeedback : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "feedback_invite",
                columns: table => new
                {
                    CareProgramId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PatientId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SentAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    SentBy = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_feedback_invite", x => new { x.CareProgramId, x.PatientId });
                    table.ForeignKey(
                        name: "FK_feedback_invite_care_program_CareProgramId",
                        column: x => x.CareProgramId,
                        principalTable: "care_program",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "feedback_link",
                columns: table => new
                {
                    CareProgramId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Token = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    IsOpen = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_feedback_link", x => x.CareProgramId);
                    table.ForeignKey(
                        name: "FK_feedback_link_care_program_CareProgramId",
                        column: x => x.CareProgramId,
                        principalTable: "care_program",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "feedback_response",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CareProgramId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PatientNumber = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Answers = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_feedback_response", x => x.Id);
                    table.ForeignKey(
                        name: "FK_feedback_response_care_program_CareProgramId",
                        column: x => x.CareProgramId,
                        principalTable: "care_program",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_feedback_link_Token",
                table: "feedback_link",
                column: "Token",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_feedback_response_CareProgramId_PatientNumber",
                table: "feedback_response",
                columns: new[] { "CareProgramId", "PatientNumber" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "feedback_invite");

            migrationBuilder.DropTable(
                name: "feedback_link");

            migrationBuilder.DropTable(
                name: "feedback_response");
        }
    }
}
