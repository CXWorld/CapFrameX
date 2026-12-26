using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CapFrameX.Contracts.Overlay
{
	public interface IOverlayEntryProvider
	{
		bool HasHardwareChanged { get; }

		bool HasPendingChanges { get; }

		IObservable<IOverlayEntry[]> OverlayEntriesChanged { get; }

		IOverlayEntry GetOverlayEntry(string identifier);

		void MoveEntry(int sourceIndex, int targetIndex);

		/// <summary>
		/// Reports the current entries through <see cref="OverlayEntriesChanged"/> after a client other
		/// than the overlay page moved some, so the page follows.
		/// </summary>
		void PublishEntryOrder();

		void MarkPendingChanges();

		/// <summary>The entries are again as the file of the active profile holds them, after an undo.</summary>
		void ResetPendingChanges();

		/// <summary>
		/// Counts how often the active profile was loaded or saved, by whichever client. Who remembers the
		/// content of its file can tell with it whether the file was written since.
		/// </summary>
		int StorageRevision { get; }

		void ResetColorAndLimits(IOverlayEntry selectedEntry);

		void SetFormatForGroupName(string groupName, IOverlayEntry selectedEntry, IOverlayEntryFormatChange checkboxes);

		void SetFormatForSensorType(string sensorType, IOverlayEntry selectedEntry, IOverlayEntryFormatChange checkboxes);

        void SetFormatForAllGroups(IOverlayEntry selectedEntry, IOverlayEntryFormatChange checkboxes);

        void SetFormatForAllValues(IOverlayEntry selectedEntry, IOverlayEntryFormatChange checkboxes);

        /// <summary>Writes the entries to a profile; false when that failed, which is logged.</summary>
        Task<bool> SaveOverlayEntriesToJson(int targetConfig);

	    Task SwitchConfigurationTo(int index);

		Task<IOverlayEntry[]> GetOverlayEntries(bool updateFormats = true);

        /// <summary>Detached complete source catalog, including currently disabled classic items.</summary>
        Task<IOverlayEntry[]> GetTelemetrySourcesAsync();

        /// <summary>Read-only scalar/text values, independent of classic row selection and formatting.</summary>
        IReadOnlyDictionary<string, object> GetTelemetryValues();

        /// <summary>
        /// Only the values with the given identifiers. The others are not measured at all: no
        /// ping is sent and neither RTSS nor the displays are asked.
        /// </summary>
        IReadOnlyDictionary<string, object> GetTelemetryValues(IReadOnlySet<string> identifiers);

		Task<IEnumerable<IOverlayEntry>> GetDefaultOverlayEntries();

		void RefreshDisplayEntries(IReadOnlyList<DetectedDisplay> displays = null);

		void SortOverlayEntriesByType();

		void UpdateOverlayEntries(IEnumerable<IOverlayEntry> entries);

        void UpdateOverlayEntryFormats();
    }
}
