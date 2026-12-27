using CapFrameX.Data.Session.Contracts;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace CapFrameX.Contracts.Data
{
	public interface IRecordManager
	{
		/// <param name="fileMayStillBeWritten">True for a file reported by a Created or Changed
		/// event, whose writer may not be done yet: its first read waits a moment. Files from a
		/// directory scan or a drop are read right away.</param>
		Task<IFileRecordInfo> GetFileRecordInfo(FileInfo fileInfo, bool fileMayStillBeWritten = false);

		/// <param name="gameName">The name to store; without one the running process or the process list gives it.</param>
		Task<bool> SaveSessionRunsToFile(IEnumerable<ISessionRun> runs, string processName, string comment, string recordDirectory, List<ISessionInfo> HWInfo, string gameName = null);

		void UpdateCustomData(IFileRecordInfo recordInfo, string customCpuInfo,
			string customGpuInfo, string customRamInfo, string customMainboardInfo,
			string customGameName, string customComment, string customResolution = null);

		List<ISystemInfoEntry> GetSystemInfos(IFileRecordInfo recordInfo);

		ISession LoadData(string file);

		ISessionRun ConvertPresentDataLinesToSessionRun(IEnumerable<string> presentLines);

		/// <summary>Also returns the time of the first retained frame on the input timeline.</summary>
		ISessionRun ConvertPresentDataLinesToSessionRun(IEnumerable<string> presentLines, out double firstFrameSeconds);

		Task SavePresentmonRawToFile(IEnumerable<string> lines, string process, string recordDirectory);

		void NormalizeStartTimesOfSessionRuns(IEnumerable<ISessionRun> sessionRuns);
	}
}
