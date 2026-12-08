using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CapFrameX.Service.Data.Migrations;

/// <inheritdoc />
public partial class AddComparisonSets : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ComparisonSets",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false, collation: "NOCASE"),
                Description = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                SchemaVersion = table.Column<int>(type: "INTEGER", nullable: false),
                Revision = table.Column<int>(type: "INTEGER", nullable: false),
                OptionsJson = table.Column<string>(type: "TEXT", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ComparisonSets", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "ComparisonSetItems",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                SetId = table.Column<Guid>(type: "TEXT", nullable: false),
                Position = table.Column<int>(type: "INTEGER", nullable: false),
                RecordId = table.Column<Guid>(type: "TEXT", nullable: false),
                Label = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                Caption = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ComparisonSetItems", x => x.Id);
                table.ForeignKey(
                    name: "FK_ComparisonSetItems_ComparisonSets_SetId",
                    column: x => x.SetId,
                    principalTable: "ComparisonSets",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ComparisonSetItems_RecordId",
            table: "ComparisonSetItems",
            column: "RecordId");

        migrationBuilder.CreateIndex(
            name: "IX_ComparisonSetItems_SetId_Position",
            table: "ComparisonSetItems",
            columns: new[] { "SetId", "Position" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ComparisonSets_Name",
            table: "ComparisonSets",
            column: "Name",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ComparisonSetItems");

        migrationBuilder.DropTable(
            name: "ComparisonSets");
    }
}
