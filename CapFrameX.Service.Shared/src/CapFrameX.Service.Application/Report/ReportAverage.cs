using CapFrameX.Service.Contracts.Report;

namespace CapFrameX.Service.Application.Report;

/// <summary>
/// CapFrameX 1.x's row of averages (<c>ReportViewModel.AddAverageReportInfo</c>).
/// </summary>
/// <remarks>
/// 1.x adds it below the rows once there are at least two, averages every number column over them
/// and rounds each average to one place (<c>Math.Round(average, 1)</c>, so a half rounds to the even
/// place). The counts and the text are not averaged. A column one row cannot fill has no average:
/// 1.x's <c>NaN</c> made the whole average <c>NaN</c>, and an average of the rows that do have it,
/// labelled as the average of all of them, would say something about rows it never saw.
/// </remarks>
public static class ReportAverage
{
    /// <summary>The averages of the rows that could be read.</summary>
    /// <param name="columns">The report's columns.</param>
    /// <param name="rows">Its rows; rows with an error are left out.</param>
    /// <returns>The row of averages, or <c>null</c> with fewer than two rows to average.</returns>
    public static IReadOnlyDictionary<string, object?>? Of(IReadOnlyList<ReportColumnDto> columns, IReadOnlyList<ReportRowDto> rows)
    {
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(rows);

        var measured = rows.Where(row => row.Error is null).ToArray();

        if (measured.Length < 2)
        {
            return null;
        }

        var average = new Dictionary<string, object?>(StringComparer.Ordinal);

        foreach (var column in columns.Where(column => column.Kind == ReportColumnKinds.Number))
        {
            var sum = 0d;
            var complete = true;

            foreach (var row in measured)
            {
                if (row.Values.TryGetValue(column.Key, out var value) && value is double number && double.IsFinite(number))
                {
                    sum += number;
                }
                else
                {
                    complete = false;
                    break;
                }
            }

            average[column.Key] = complete ? Math.Round(sum / measured.Length, 1) : null;
        }

        return average;
    }
}
