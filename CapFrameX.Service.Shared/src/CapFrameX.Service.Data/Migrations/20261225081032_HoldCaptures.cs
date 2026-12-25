using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CapFrameX.Service.Data.Migrations;

/// <inheritdoc />
public partial class HoldCaptures : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "InfoJson",
            table: "Sessions",
            type: "TEXT",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "CaptureFiles",
            columns: table => new
            {
                Path = table.Column<string>(type: "TEXT", nullable: false),
                Size = table.Column<long>(type: "INTEGER", nullable: false),
                ModifiedUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                IndexVersion = table.Column<int>(type: "INTEGER", nullable: false),
                SessionId = table.Column<Guid>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CaptureFiles", x => x.Path);
                table.ForeignKey(
                    name: "FK_CaptureFiles_Sessions_SessionId",
                    column: x => x.SessionId,
                    principalTable: "Sessions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_CaptureFiles_SessionId",
            table: "CaptureFiles",
            column: "SessionId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "CaptureFiles");

        migrationBuilder.DropColumn(
            name: "InfoJson",
            table: "Sessions");
    }
}
