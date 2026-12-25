using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CapFrameX.Service.Data.Migrations;

/// <summary>
/// From here on the measurements of a run are packed (<see cref="PackedText"/>), and the columns are no JSON any more.
/// </summary>
/// <remarks>
/// Only the names change, which costs nothing however many captures there are. What is there unpacked is read as it is and stays so.
/// A version from before finds a migration it does not know, and leaves the database alone.
/// </remarks>
public partial class PackCaptures : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.RenameColumn(
            name: "SensorDataJson",
            table: "SessionRuns",
            newName: "SensorData");

        migrationBuilder.RenameColumn(
            name: "RtssFrameTimesJson",
            table: "SessionRuns",
            newName: "RtssFrameTimes");

        migrationBuilder.RenameColumn(
            name: "PmdSystemPowerJson",
            table: "SessionRuns",
            newName: "PmdSystemPower");

        migrationBuilder.RenameColumn(
            name: "PmdGpuPowerJson",
            table: "SessionRuns",
            newName: "PmdGpuPower");

        migrationBuilder.RenameColumn(
            name: "PmdCpuPowerJson",
            table: "SessionRuns",
            newName: "PmdCpuPower");

        migrationBuilder.RenameColumn(
            name: "CaptureDataJson",
            table: "SessionRuns",
            newName: "CaptureData");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.RenameColumn(
            name: "SensorData",
            table: "SessionRuns",
            newName: "SensorDataJson");

        migrationBuilder.RenameColumn(
            name: "RtssFrameTimes",
            table: "SessionRuns",
            newName: "RtssFrameTimesJson");

        migrationBuilder.RenameColumn(
            name: "PmdSystemPower",
            table: "SessionRuns",
            newName: "PmdSystemPowerJson");

        migrationBuilder.RenameColumn(
            name: "PmdGpuPower",
            table: "SessionRuns",
            newName: "PmdGpuPowerJson");

        migrationBuilder.RenameColumn(
            name: "PmdCpuPower",
            table: "SessionRuns",
            newName: "PmdCpuPowerJson");

        migrationBuilder.RenameColumn(
            name: "CaptureData",
            table: "SessionRuns",
            newName: "CaptureDataJson");
    }
}
