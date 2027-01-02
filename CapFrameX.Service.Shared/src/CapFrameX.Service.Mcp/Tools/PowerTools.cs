#nullable enable

using System.ComponentModel;
using CapFrameX.Mcp.Attributes;
using CapFrameX.Service.Application.Power;

namespace CapFrameX.Service.Mcp.Tools;

/// <summary>Power measurement devices. What one measured during a capture is in the record (<c>cfx_get_pmd_summary</c>).</summary>
/// <param name="power">The measurement.</param>
[McpServerToolType]
internal sealed class PowerTools(PowerMeasurement power)
{
    [McpServerTool(Name = "cfx_get_pmd_status", ReadOnly = true,
        Description = "Returns the power measurement devices CapFrameX can speak to (Powenetics v2, BENCHLAB), the serial ports there are, whether one measures now, "
            + "and if so what flowed into graphics card, processor and the whole PC over the last seconds, in watts, with every line of the device.")]
    public string GetStatus([Description("How many seconds the means cover, 1 to 600. Default 5.")] int seconds = 5)
    {
        var status = power.Status();

        return Answer.Of(new
        {
            status,
            readings = !power.IsMeasuring ? null : power.Readings(Math.Clamp(seconds, 1, 600)) is var now
                ? new { gpu = now.GpuStatistics, cpu = now.CpuStatistics, system = now.SystemStatistics, rails = now.Rails } : null,
        });
    }

    [McpServerTool(Name = "cfx_start_pmd",
        Description = "Has a power measurement device measure until cfx_stop_pmd. Captures take in what it measures if the settings say so (power.logWithCaptures, on by default).")]
    public async Task<string> Start(
        [Description("'powenetics' or 'benchlab'; cfx_get_pmd_status lists what is there.")] string device,
        [Description("The serial port, for a device that needs to be told (Powenetics).")] string? port = null)
    {
        await power.StartAsync(device, port);

        return Answer.Of(power.Status());
    }

    [McpServerTool(Name = "cfx_stop_pmd", Description = "Ends the power measurement.")]
    public async Task<string> Stop()
    {
        await power.StopAsync();

        return Answer.Of(power.Status());
    }
}
