using CapFrameX.Data.Session.Contracts;
using System;
using System.Collections.Generic;
using System.Reactive.Subjects;
using System.Threading.Tasks;

namespace CapFrameX.Contracts.Overlay
{
	public interface IOverlayService
	{
		ISubject<bool> IsOverlayActiveStream { get; }

		/// <summary>Published after CurrentOverlayEntries contains the processed display list.</summary>
		IObservable<IOverlayEntry[]> OnDictionaryUpdated { get; }

		void RequestRefresh();

		string SecondMetric { get; set; }

		string ThirdMetric { get; set; }

		int RunHistoryCount { get; }

		IReadOnlyList<string> RunHistory { get; }

		IReadOnlyList<bool> RunHistoryOutlierFlags { get; }

		string RunHistoryAggregation { get; }

		/// <summary>The run history with its numbers, for the run history tile; replaced as a whole on every change.</summary>
		RunHistorySnapshot RunHistoryTable { get; }

		void UpdateNumberOfRuns(int numberOfRuns);

		void SetCaptureTimerValue(int t);

		void StartCountdown(double seconds);

		void SetDelayCountdown(double seconds);

		void CancelDelayCountdown();

		void StartCaptureTimer();

		void StopCaptureTimer();

		void SetCaptureServiceStatus(string status);

		void ResetHistory();

		void AddRunToHistory(ISessionRun captureData, string process, string recordDirectory);

		/// <summary>Completes once the combined file of a finished aggregation is written.</summary>
		Task AggregatedFileWrite { get; }

		void ShutdownOverlayService();

		IOverlayEntry GetSensorOverlayEntry(string identifier);
		/// <summary>
		/// Processed output for renderers and remote clients. Entries may be detached snapshots;
		/// edit the profile through IOverlayEntryProvider rather than modifying this array.
		/// </summary>
		IOverlayEntry[] CurrentOverlayEntries { get; }
		Action<IOverlayEntry[]> OSDUpdateNotifier { get; set; }
	}
}
