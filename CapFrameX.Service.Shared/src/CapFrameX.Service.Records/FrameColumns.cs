namespace CapFrameX.Service.Records;

/// <summary>Whether a column of a capture holds what somebody measured.</summary>
/// <remarks>
/// Every column of the format is there in every capture. What the source of the frames does not measure is zero in it, as in 1.x, and a
/// frame without a PC latency has NaN. No such value is a time, so one that is makes the difference.
/// </remarks>
public static class FrameColumns
{
    /// <summary>Whether there is a value among these.</summary>
    /// <param name="column">The values of a column, one for each frame.</param>
    public static bool HasValues(double[]? column) =>
        column is not null && Array.Exists(column, value => value > 0 && double.IsFinite(value));
}
