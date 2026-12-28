using CapFrameX.Data;
using CapFrameX.Extensions;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CapFrameX.ViewModel
{
	public partial class ComparisonViewModel
	{
		private void OnShowContextLegendChanged()
		{
			if (!ComparisonRecords.Any())
				return;

			if (!IsContextLegendActive)
			{
				ComparisonFrametimesModel.Series.ForEach(series => series.Title = null);
				ComparisonFpsModel.Series.ForEach(series => series.Title = null);
                ComparisonDistributionModel.Series.ForEach(series => series.Title = null);
            }
			else
			{
				OnComparisonContextChanged();
			}

			ComparisonFrametimesModel.InvalidatePlot(true);
			ComparisonFpsModel.InvalidatePlot(true);
            ComparisonDistributionModel.InvalidatePlot(true);
        }

		internal string GetLegendTitle(ComparisonRecordInfoWrapper record)
		{
			int index = ComparisonRecords.IndexOf(record);
			return index < 0 ? GetChartLabel(record.WrappedRecordInfo).Context : GetLegendTitles()[index];
		}

		private string[] GetLegendTitles()
			=> CreateLegendTitles(ComparisonRecords.Select(record =>
			{
				var info = record.WrappedRecordInfo;
				var label = GetChartLabel(info);
				return (label.Context, label.GameName, $"{info.FileRecordInfo.CreationDate} {info.FileRecordInfo.CreationTime}");
			}).ToArray());

		/// <summary>
		/// Records with the same label, such as two runs on one PC, get the game as an additional line if
		/// their games differ, and the time of the capture if they share the game.
		/// </summary>
		internal static string[] CreateLegendTitles((string Context, string Game, string Time)[] records)
			=> records.Select(record =>
			{
				var sameLabel = records.Where(other => other.Context == record.Context).ToArray();
				if (sameLabel.Length == 1 || string.IsNullOrWhiteSpace(record.Context))
					return record.Context;

				var lines = new List<string> { record.Context };
				int sameGame = sameLabel.Count(other => other.Game == record.Game);
				if (sameGame < sameLabel.Length)
					lines.Add(record.Game);
				if (sameGame > 1)
					lines.Add(record.Time);
				return string.Join(Environment.NewLine, lines);
			}).ToArray();

		private string[] GetLabelForContext(ComparisonRecordInfo record, EComparisonContext context)
		{
			switch(context)
			{
				case EComparisonContext.CPU:
					return GetLabelLines(record.FileRecordInfo.ProcessorName);
				case EComparisonContext.GPU:
					return GetLabelLines(record.FileRecordInfo.GraphicCardName);
				case EComparisonContext.SystemRam:
					return GetLabelLines(record.FileRecordInfo.SystemRamInfo);
				case EComparisonContext.DateTime:
					return GetLabelLines($"{record.FileRecordInfo.CreationDate} { record.FileRecordInfo.CreationTime}");
				case EComparisonContext.Custom:
					return GetLabelLines(record.FileRecordInfo.Comment);
                case EComparisonContext.GPUDriver:
                    return GetLabelLines(record.FileRecordInfo.GPUDriverVersion);
                case EComparisonContext.API:
                    return GetLabelLines(record.FileRecordInfo.ApiInfo);
                default:
					return Array.Empty<string>();
			}
		}

		private string[] GetLabelLines(string rawLabel)
		{
			if(string.IsNullOrWhiteSpace(rawLabel))
			{
				return Array.Empty<string>();
			}
			var labelParts = rawLabel.SplitWordWise(PART_LENGTH);

			return labelParts.Where(part => !string.IsNullOrWhiteSpace(part)).ToArray();
		}
	}
}
