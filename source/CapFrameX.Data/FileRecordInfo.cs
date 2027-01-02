using CapFrameX.Contracts.Data;
using CapFrameX.Data.Session.Contracts;
using CapFrameX.Statistics.NetStandard;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;

namespace CapFrameX.Data
{
    public class FileRecordInfo : IFileRecordInfo
	{
		public static string HEADER_MARKER = "//";
		public static readonly char INFO_SEPERATOR = '=';

		private string[] _lines;

		public event PropertyChangedEventHandler PropertyChanged;

		public void NotifyPropertyChanged([CallerMemberName] string propertyName = "")
		{
			PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
		}

		public string CreationTimestamp => $@"{CreationDate}" + Environment.NewLine + $@"{CreationTime}";

		public string GameName { get; set; }
		public string ProcessName { get; set; }
		public string CreationDate { get; private set; }
		public string CreationTime { get; private set; }
		public double RecordTime { get; private set; }
		public string FullPath { get; private set; }
		public FileInfo FileInfo { get; private set; }
		public string CombinedInfo { get; private set; }
		public string DeviceName { get; private set; }
		public string MotherboardName { get; private set; }
		public string OsVersion { get; private set; }
		public string ProcessorName { get; set; }
		public string SystemRamInfo { get; set; }
		public string BaseDriverVersion { get; private set; }
		public string DriverPackage { get; private set; }
		public string NumberGPUs { get; private set; }
		public string GraphicCardName { get; set; }
		public string GPUCoreClock { get; private set; }
		public string GPUMemoryClock { get; private set; }
		public string GPUMemory { get; private set; }
		public string GPUDriverVersion { get; private set; }
		public string Comment { get; set; }
		public string IsAggregated { get; private set; }
		public bool IsValid { get; private set; }
		public bool HasInfoHeader { get; set; }
		public string Id { get; private set; }
		public string Hash { get; private set; }
		public string ApiInfo { get; private set; }
		public string ResizableBar { get; private set; }
		public string WinGameMode { get; private set; }
		public string HAGS { get; private set; }
		public string PresentationMode { get; private set; }
		public string DisplayLayer { get; private set; }
		public string FrameWarpStatus { get; private set; }
		public string Resolution { get; private set; }
		internal bool UsesProcessListGameName { get; set; }

		/// <summary>
		/// Takes over a newer read of the same record, so a list entry follows a metadata edit
		/// without being replaced: its selection and the session loaded for it stay.
		/// </summary>
		public void UpdateFrom(FileRecordInfo other)
		{
			_lines = other._lines;
			GameName = other.GameName;
			ProcessName = other.ProcessName;
			CreationDate = other.CreationDate;
			CreationTime = other.CreationTime;
			RecordTime = other.RecordTime;
			FullPath = other.FullPath;
			FileInfo = other.FileInfo;
			CombinedInfo = other.CombinedInfo;
			DeviceName = other.DeviceName;
			MotherboardName = other.MotherboardName;
			OsVersion = other.OsVersion;
			ProcessorName = other.ProcessorName;
			SystemRamInfo = other.SystemRamInfo;
			BaseDriverVersion = other.BaseDriverVersion;
			DriverPackage = other.DriverPackage;
			NumberGPUs = other.NumberGPUs;
			GraphicCardName = other.GraphicCardName;
			GPUCoreClock = other.GPUCoreClock;
			GPUMemoryClock = other.GPUMemoryClock;
			GPUMemory = other.GPUMemory;
			GPUDriverVersion = other.GPUDriverVersion;
			Comment = other.Comment;
			IsAggregated = other.IsAggregated;
			IsValid = other.IsValid;
			HasInfoHeader = other.HasInfoHeader;
			Id = other.Id;
			Hash = other.Hash;
			ApiInfo = other.ApiInfo;
			ResizableBar = other.ResizableBar;
			WinGameMode = other.WinGameMode;
			HAGS = other.HAGS;
			PresentationMode = other.PresentationMode;
			DisplayLayer = other.DisplayLayer;
			FrameWarpStatus = other.FrameWarpStatus;
			Resolution = other.Resolution;
			UsesProcessListGameName = other.UsesProcessListGameName;

			// An empty name tells the bindings that every property may have changed.
			NotifyPropertyChanged(string.Empty);
		}

		private FileRecordInfo(FileInfo fileInfo, ISession session)
			: this(fileInfo, session?.Info, session?.Hash, session?.Runs?.Count ?? 0,
				session?.Runs?.LastOrDefault()?.CaptureData?.TimeInSeconds?.LastOrDefault() ?? 0)
		{
		}

		private FileRecordInfo(FileInfo fileInfo, ISessionInfo sessionInfo, string hash,
			int runCount, double recordTime)
		{
			if (fileInfo == null || sessionInfo == null)
			{
				throw new ArgumentException("Record metadata is incomplete.");
			}

			var creationDateTime = sessionInfo.CreationDate.ToLocalTime();
			FileInfo = fileInfo;
			FullPath = fileInfo.FullName;
			Id = sessionInfo.Id.ToString();
			CreationDate = creationDateTime.ToString("yyyy-MM-dd");
			CreationTime = creationDateTime.ToString("HH:mm:ss");
			ProcessName = sessionInfo.ProcessName;
			GameName = sessionInfo.GameName;
			ProcessorName = sessionInfo.Processor;
			GraphicCardName = sessionInfo.GPU;
			SystemRamInfo = sessionInfo.SystemRam;
			DeviceName = sessionInfo.DeviceName;
			MotherboardName = sessionInfo.Motherboard;
			OsVersion = sessionInfo.OS;
			GPUMemoryClock = sessionInfo.GpuMemoryClock;
			GPUCoreClock = sessionInfo.GpuCoreClock;
			DriverPackage = sessionInfo.DriverPackage;
			BaseDriverVersion = sessionInfo.BaseDriverVersion;
			GPUDriverVersion = sessionInfo.GPUDriverVersion;
			Comment = sessionInfo.Comment;
			IsAggregated = Convert.ToString(runCount > 1);
			IsValid = true;
			Hash = hash;
			RecordTime = recordTime;
			ApiInfo = sessionInfo.ApiInfo;
			ResizableBar = sessionInfo.ResizableBar;
			WinGameMode = sessionInfo.WinGameMode;
			HAGS = sessionInfo.HAGS;
			PresentationMode = sessionInfo.PresentationMode;
			DisplayLayer = sessionInfo.DisplayLayer;
			FrameWarpStatus = sessionInfo.FrameWarpStatus;
			Resolution = sessionInfo.ResolutionInfo;
		}

		private FileRecordInfo(FileInfo fileInfo, string hash)
			: this(fileInfo, hash, null)
		{
		}

		private FileRecordInfo(FileInfo fileInfo, string hash, string[] lines)
		{
			if (fileInfo != null && File.Exists(fileInfo.FullName))
			{
				FileInfo = fileInfo;
				FullPath = fileInfo.FullName;
				Hash = hash;
				_lines = lines ?? File.ReadAllLines(fileInfo.FullName);

				if (_lines != null && _lines.Any())
				{
					Dictionary<string, string> infoKeyValueDictionary = new Dictionary<string, string>();

					if (!IsMangoHudFile(_lines[0]))
					{
						HasInfoHeader = StandardHasInfoHeader(_lines[0]);
						IsValid = StandardIsValid(_lines);

						if (IsValid)
						{
							if (HasInfoHeader)
							{
								FillPropertyDictionary(infoKeyValueDictionary);
							}
							else
							{
								// OCAT column headers
								// Application,ProcessID,SwapChainAddress,Runtime,SyncInterval,PresentFlags,
								// AllowsTearing,PresentMode,WasBatched,DwmNotified,Dropped,TimeInSeconds,
								// MsBetweenPresents,MsBetweenDisplayChange,MsInPresentAPI,MsUntilRenderComplete,
								// MsUntilDisplayed,Motherboard,OS,Processor,System RAM,Base Driver Version,
								// Driver Package,GPU #,GPU,GPU Core Clock (MHz),GPU Memory Clock (MHz),GPU Memory (MB)

								var columnHeader = _lines[0].Split(',');

								var infosCharList = new List<char>();
								var line = _lines[1];

								int isInner = -1;
								for (int i = 0; i < line.Length; i++)
								{
									if (line[i] == '"')
										isInner *= -1;

									if (!(line[i] == ',' && isInner == 1))
										infosCharList.Add(line[i]);

								}
								var infos = new string(infosCharList.ToArray()).Split(',');

								var lastDataSet = _lines.Last().Split(',');

								infoKeyValueDictionary.Add("Id", FullPath);
								infoKeyValueDictionary.Add("GameName", infos[0]);
								infoKeyValueDictionary.Add("ProcessName", infos[0]);
								infoKeyValueDictionary.Add("CreationDate", fileInfo.LastWriteTime.ToString("yyyy-MM-dd"));
								infoKeyValueDictionary.Add("CreationTime", fileInfo.LastWriteTime.ToString("HH:mm:ss"));

								int timeInSecondsIndex = Array.IndexOf(columnHeader, "TimeInSeconds");
								int motherboardNameIndex = Array.IndexOf(columnHeader, "Motherboard");
								int osVersionIndex = Array.IndexOf(columnHeader, "OS");
								int processorNameIndex = Array.IndexOf(columnHeader, "Processor");
								if (processorNameIndex < 0)
									processorNameIndex = Array.IndexOf(columnHeader, "CPU");
								int systemRamInfoIndex = Array.IndexOf(columnHeader, "System RAM");
								int baseDriverVersionIndex = Array.IndexOf(columnHeader, "Base Driver Version");
								int driverPackageNameIndex = Array.IndexOf(columnHeader, "Driver Package");
								int graphicCardNameIndex = Array.IndexOf(columnHeader, "GPU");
								int numberGPUsIndex = Array.IndexOf(columnHeader, "GPU #");
								int gPUCoreClockIndex = Array.IndexOf(columnHeader, "GPU Core Clock (MHz)");
								int gPUMemoryClockIndex = Array.IndexOf(columnHeader, "GPU Memory Clock (MHz)");
								int gPUMemoryIndex = Array.IndexOf(columnHeader, "GPU Memory (MB)");
								int commentIndex = Array.IndexOf(columnHeader, "Comment");

								if (timeInSecondsIndex > -1 && timeInSecondsIndex < lastDataSet.Length)
									infoKeyValueDictionary.Add("RecordTime", lastDataSet[timeInSecondsIndex]);
								if (motherboardNameIndex > -1 && motherboardNameIndex < infos.Length)
									infoKeyValueDictionary.Add("Motherboard", infos[motherboardNameIndex].Replace("\"", ""));
								if (osVersionIndex > -1 && osVersionIndex < infos.Length)
									infoKeyValueDictionary.Add("OS", infos[osVersionIndex].Replace("\"", ""));
								if (processorNameIndex > -1 && processorNameIndex < infos.Length)
									infoKeyValueDictionary.Add("Processor", infos[processorNameIndex].Replace("\"", ""));
								if (systemRamInfoIndex > -1 && systemRamInfoIndex < infos.Length)
									infoKeyValueDictionary.Add("System RAM", infos[systemRamInfoIndex].Replace("\"", ""));
								if (baseDriverVersionIndex > -1 && baseDriverVersionIndex < infos.Length)
									infoKeyValueDictionary.Add("BaseDriverVersion", infos[baseDriverVersionIndex].Replace("\"", ""));
								if (driverPackageNameIndex > -1 && driverPackageNameIndex < infos.Length)
									infoKeyValueDictionary.Add("Base Driver Version", infos[driverPackageNameIndex].Replace("\"", ""));
								if (graphicCardNameIndex > -1 && graphicCardNameIndex < infos.Length)
									infoKeyValueDictionary.Add("GPU", infos[graphicCardNameIndex].Replace("\"", ""));
								if (numberGPUsIndex > -1 && numberGPUsIndex < infos.Length)
									infoKeyValueDictionary.Add("GPU #", infos[numberGPUsIndex].Replace("\"", ""));
								if (gPUCoreClockIndex > -1 && gPUCoreClockIndex < infos.Length)
									infoKeyValueDictionary.Add("GPU Core Clock (MHz)", infos[gPUCoreClockIndex].Replace("\"", ""));
								if (gPUMemoryClockIndex > -1 && gPUMemoryClockIndex < infos.Length)
									infoKeyValueDictionary.Add("GPU Memory Clock (MHz)", infos[gPUMemoryClockIndex].Replace("\"", ""));
								if (gPUMemoryIndex > -1 && gPUMemoryIndex < infos.Length)
									infoKeyValueDictionary.Add("GPU Memory (MB)", infos[gPUMemoryIndex].Replace("\"", ""));
								if (commentIndex > -1 && commentIndex < infos.Length)
									infoKeyValueDictionary.Add("Comment", infos[commentIndex].Replace("\"", ""));
							}

							SetInfoProperties(infoKeyValueDictionary);

							// set search string info
							CombinedInfo = $"{GameName} {ProcessName} {Comment}";

							// Free record data
							_lines = null;
						}
						else
						{
							if (HasInfoHeader)
							{
								FillPropertyDictionary(infoKeyValueDictionary);
								SetInfoProperties(infoKeyValueDictionary);

								// set search string info
								CombinedInfo = $"{GameName} {ProcessName} {Comment}";

								// Free record data
								_lines = null;
							}
						}
					}
					else
					{
						HasInfoHeader = false;
						IsValid = MangoHudIsValid(_lines);

						if (IsValid)
						{
							infoKeyValueDictionary.Add("Id", FullPath);
							infoKeyValueDictionary.Add("GameName", "Game Name");
							infoKeyValueDictionary.Add("ProcessName", "Process Name");
							infoKeyValueDictionary.Add("CreationDate", fileInfo.LastWriteTime.ToString("yyyy-MM-dd"));
							infoKeyValueDictionary.Add("CreationTime", fileInfo.LastWriteTime.ToString("HH:mm:ss"));

							var columnHeader = _lines[0].Split(',');

							int osVersionIndex = Array.IndexOf(columnHeader, "os");
							int cpuNameIndex = Array.IndexOf(columnHeader, "cpu");
							int graphicCardNameIndex = Array.IndexOf(columnHeader, "gpu");
							int systemRamInfoIndex = Array.IndexOf(columnHeader, "ram");
							int baseDriverVersionIndex = Array.IndexOf(columnHeader, "driver");

							var infos = _lines[1].Split(',');

							if (osVersionIndex > -1 && osVersionIndex < infos.Length)
								infoKeyValueDictionary.Add("OS", infos[osVersionIndex]);
							if (cpuNameIndex > -1 && cpuNameIndex < infos.Length)
								infoKeyValueDictionary.Add("Processor", infos[cpuNameIndex]);
							if (graphicCardNameIndex > -1 && graphicCardNameIndex < infos.Length)
								infoKeyValueDictionary.Add("GPU", infos[graphicCardNameIndex]);
							if (systemRamInfoIndex > -1 && systemRamInfoIndex < infos.Length)
								infoKeyValueDictionary.Add("System RAM", $"{Math.Round(Convert.ToDouble(infos[systemRamInfoIndex]) / 1048576, 1, MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture)}GB");
							if (baseDriverVersionIndex > -1 && baseDriverVersionIndex < infos.Length)
								infoKeyValueDictionary.Add("Base Driver Version", infos[baseDriverVersionIndex]);


							SetInfoProperties(infoKeyValueDictionary);

							// set search string info
							CombinedInfo = $"{GameName} {ProcessName} {Comment}";

							// Free record data
							_lines = null;
						}
					}
				}
				else
				{
					IsValid = false;
				}
			}
			else
			{
				IsValid = false;
			}
		}

		private void FillPropertyDictionary(Dictionary<string, string> infoKeyValueDictionary)
		{
			foreach (var line in _lines.TakeWhile(line => line.Contains(HEADER_MARKER)))
			{
				// Edits before 1.9.4 could leave an entry twice. An edit replaces the first one.
				var (name, value) = SplitHeaderLine(line);
				infoKeyValueDictionary.TryAdd(name, value);
			}
		}

		/// <summary>
		/// The name and the value of a header line. Only the first marker and the first separator belong
		/// to the format, the value can contain both.
		/// </summary>
		internal static (string Name, string Value) SplitHeaderLine(string line)
		{
			int start = line.IndexOf(HEADER_MARKER, StringComparison.Ordinal) + HEADER_MARKER.Length;
			var entry = line.Substring(start).Split(INFO_SEPERATOR, 2);
			return (entry[0], entry.Length > 1 ? entry[1] : string.Empty);
		}

		private void SetInfoProperties(Dictionary<string, string> infoKeyValueDictionary)
		{
			if (infoKeyValueDictionary.Any())
			{
				if (infoKeyValueDictionary.Keys.Contains("Id"))
					Id = infoKeyValueDictionary["Id"];
				else
					Id = FullPath;

				if (infoKeyValueDictionary.Keys.Contains("GameName"))
					GameName = infoKeyValueDictionary["GameName"];

				if (infoKeyValueDictionary.Keys.Contains("ProcessName"))
					ProcessName = infoKeyValueDictionary["ProcessName"];

				if (infoKeyValueDictionary.Keys.Contains("CreationDate"))
					CreationDate = infoKeyValueDictionary["CreationDate"];

				if (infoKeyValueDictionary.Keys.Contains("CreationTime"))
					CreationTime = infoKeyValueDictionary["CreationTime"];

				if (infoKeyValueDictionary.Keys.Contains("RecordTime"))
					RecordTime = Convert.ToDouble(infoKeyValueDictionary["RecordTime"], CultureInfo.InvariantCulture);

				if (infoKeyValueDictionary.Keys.Contains("Device Name"))
					DeviceName = infoKeyValueDictionary["Device Name"];

				if (infoKeyValueDictionary.Keys.Contains("Motherboard"))
					MotherboardName = infoKeyValueDictionary["Motherboard"];

				if (infoKeyValueDictionary.Keys.Contains("OS"))
					OsVersion = infoKeyValueDictionary["OS"];

				if (infoKeyValueDictionary.Keys.Contains("Processor"))
					ProcessorName = infoKeyValueDictionary["Processor"];

				if (infoKeyValueDictionary.Keys.Contains("System RAM"))
					SystemRamInfo = infoKeyValueDictionary["System RAM"];

				if (infoKeyValueDictionary.Keys.Contains("Base Driver Version"))
					BaseDriverVersion = infoKeyValueDictionary["Base Driver Version"];

				if (infoKeyValueDictionary.Keys.Contains("Driver Package"))
					DriverPackage = infoKeyValueDictionary["Driver Package"];

				if (infoKeyValueDictionary.Keys.Contains("GPU #"))
					NumberGPUs = infoKeyValueDictionary["GPU #"];

				if (infoKeyValueDictionary.Keys.Contains("GPU"))
					GraphicCardName = infoKeyValueDictionary["GPU"];

				if (infoKeyValueDictionary.Keys.Contains("GPU Core Clock (MHz)"))
					GPUCoreClock = infoKeyValueDictionary["GPU Core Clock (MHz)"];

				if (infoKeyValueDictionary.Keys.Contains("GPU Memory Clock (MHz)"))
					GPUMemoryClock = infoKeyValueDictionary["GPU Memory Clock (MHz)"];

				if (infoKeyValueDictionary.Keys.Contains("GPU Memory (MB)"))
					GPUMemory = infoKeyValueDictionary["GPU Memory (MB)"];

				if (infoKeyValueDictionary.Keys.Contains("Comment"))
					Comment = infoKeyValueDictionary["Comment"];

				if (infoKeyValueDictionary.Keys.Contains("IsAggregated"))
					IsAggregated = infoKeyValueDictionary["IsAggregated"];
				else
					IsAggregated = "false";
			}
		}

		public static IFileRecordInfo Create(FileInfo fileInfo, string hash)
		{
			FileRecordInfo recordInfo = null;

			try
			{
				recordInfo = new FileRecordInfo(fileInfo, hash);
			}
			catch (ArgumentException)
			{
				// Log
			}
			catch (Exception)
			{
				// Log
			}

			return recordInfo;
		}

		internal static IFileRecordInfo Create(FileInfo fileInfo, string hash, string[] lines, ISessionRun run)
		{
			FileRecordInfo recordInfo = null;

			try
			{
				recordInfo = new FileRecordInfo(fileInfo, hash, lines)
                {
                    FrameWarpStatus = new[] { run }.GetFrameWarpStatus()
                };
                if (recordInfo.RecordTime == 0 && lines[0].Contains("PCLFrameWarpDetected"))
                    recordInfo.RecordTime = run.CaptureData.TimeInSeconds.LastOrDefault();
			}
			catch (ArgumentException)
			{
				// Log
			}
			catch (Exception)
			{
				// Log
			}

			return recordInfo;
		}

		public static IFileRecordInfo Create(FileInfo fileInfo, ISession session)
		{
			FileRecordInfo recordInfo = null;

			try
			{
				recordInfo = new FileRecordInfo(fileInfo, session);
			}
			catch (ArgumentException)
			{
				// Log
			}
			catch (Exception)
			{
				// Log
			}

			return recordInfo;
		}

		internal static IFileRecordInfo Create(FileInfo fileInfo, ISessionInfo sessionInfo,
			string hash, int runCount, double recordTime)
		{
			try
			{
				return new FileRecordInfo(fileInfo, sessionInfo, hash, runCount, recordTime);
			}
			catch (Exception)
			{
				return null;
			}
		}

		/// <summary>
		/// The metadata as read from the file, for the on-disk record index. Taken before the
		/// process list's display name replaces the stored game name.
		/// </summary>
		internal RecordInfoIndexEntry ToIndexEntry()
			=> new RecordInfoIndexEntry
			{
				Id = Id,
				Hash = Hash,
				GameName = GameName,
				ProcessName = ProcessName,
				CreationDate = CreationDate,
				CreationTime = CreationTime,
				RecordTime = RecordTime,
				CombinedInfo = CombinedInfo,
				DeviceName = DeviceName,
				MotherboardName = MotherboardName,
				OsVersion = OsVersion,
				ProcessorName = ProcessorName,
				SystemRamInfo = SystemRamInfo,
				BaseDriverVersion = BaseDriverVersion,
				DriverPackage = DriverPackage,
				NumberGPUs = NumberGPUs,
				GraphicCardName = GraphicCardName,
				GPUCoreClock = GPUCoreClock,
				GPUMemoryClock = GPUMemoryClock,
				GPUMemory = GPUMemory,
				GPUDriverVersion = GPUDriverVersion,
				Comment = Comment,
				IsAggregated = IsAggregated,
				IsValid = IsValid,
				HasInfoHeader = HasInfoHeader,
				ApiInfo = ApiInfo,
				ResizableBar = ResizableBar,
				WinGameMode = WinGameMode,
				HAGS = HAGS,
				PresentationMode = PresentationMode,
				DisplayLayer = DisplayLayer,
				FrameWarpStatus = FrameWarpStatus,
				Resolution = Resolution
			};

		/// <summary>A record as the index remembers it; the file is not read.</summary>
		internal static FileRecordInfo FromIndexEntry(FileInfo fileInfo, RecordInfoIndexEntry entry)
			=> new FileRecordInfo(fileInfo, entry);

		private FileRecordInfo(FileInfo fileInfo, RecordInfoIndexEntry entry)
		{
			FileInfo = fileInfo;
			FullPath = fileInfo.FullName;
			Id = entry.Id;
			Hash = entry.Hash;
			GameName = entry.GameName;
			ProcessName = entry.ProcessName;
			CreationDate = entry.CreationDate;
			CreationTime = entry.CreationTime;
			RecordTime = entry.RecordTime;
			CombinedInfo = entry.CombinedInfo;
			DeviceName = entry.DeviceName;
			MotherboardName = entry.MotherboardName;
			OsVersion = entry.OsVersion;
			ProcessorName = entry.ProcessorName;
			SystemRamInfo = entry.SystemRamInfo;
			BaseDriverVersion = entry.BaseDriverVersion;
			DriverPackage = entry.DriverPackage;
			NumberGPUs = entry.NumberGPUs;
			GraphicCardName = entry.GraphicCardName;
			GPUCoreClock = entry.GPUCoreClock;
			GPUMemoryClock = entry.GPUMemoryClock;
			GPUMemory = entry.GPUMemory;
			GPUDriverVersion = entry.GPUDriverVersion;
			Comment = entry.Comment;
			IsAggregated = entry.IsAggregated;
			IsValid = entry.IsValid;
			HasInfoHeader = entry.HasInfoHeader;
			ApiInfo = entry.ApiInfo;
			ResizableBar = entry.ResizableBar;
			WinGameMode = entry.WinGameMode;
			HAGS = entry.HAGS;
			PresentationMode = entry.PresentationMode;
			DisplayLayer = entry.DisplayLayer;
			FrameWarpStatus = entry.FrameWarpStatus;
			Resolution = entry.Resolution;
		}

		public static bool IsMangoHudFile(string line)
		{
			return line.Contains("kernel") && line.Contains("cpuscheduler");
		}

		private bool StandardIsValid(string[] lines)
		{
			bool isValid = false;

			// first check file length
			if (HasInfoHeader)
			{
				if (lines.Length > 40)
					isValid = true;
			}
			else
			{
				if (lines.Length > 20)
					isValid = true;
			}

			if (isValid)
			{
				// check column header
				int headerCount = 0;
				if (HasInfoHeader)
					while (lines[headerCount].Contains(HEADER_MARKER)) headerCount++;

				var columnHeaderLine = lines[headerCount];

                // CXPresentMon can report display time and Frame Warp without a Dropped column.
                bool legacy = columnHeaderLine.IndexOf("Dropped", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    columnHeaderLine.IndexOf("TimeInSeconds", StringComparison.OrdinalIgnoreCase) >= 0;
                bool frameWarp = columnHeaderLine.Contains("PCLFrameWarpDetected") &&
                    columnHeaderLine.Contains("MsPCLatency") && (columnHeaderLine.Contains("TimeInMs") ||
                    columnHeaderLine.Contains("TimeInQPC") || columnHeaderLine.Contains("TimeInSeconds"));
                isValid = (legacy || frameWarp) &&
                    columnHeaderLine.IndexOf("Application", StringComparison.OrdinalIgnoreCase) >= 0 &&
					columnHeaderLine.IndexOf("MsBetweenPresents", StringComparison.OrdinalIgnoreCase) >= 0 &&
					columnHeaderLine.IndexOf("MsBetweenDisplayChange", StringComparison.OrdinalIgnoreCase) >= 0;
			}

			return isValid;
		}

		private bool MangoHudIsValid(string[] lines)
		{
			bool isValid = false;

			if (lines.Length > 20)
				isValid = true;

			// Add further checks later

			return isValid;
		}

		private bool StandardHasInfoHeader(string firstLine)
		{
			if (firstLine == null)
				return false;

			return firstLine.Contains(HEADER_MARKER);
		}
	}
}
