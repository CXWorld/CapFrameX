using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Data;
using CapFrameX.Contracts.Overlay;
using CapFrameX.Contracts.RTSS;
using CapFrameX.Contracts.Sensor;
using CapFrameX.EventAggregation.Messages;
using CapFrameX.Hardware.Controller;
using CapFrameX.Monitoring.Contracts;
using CapFrameX.Overlay;
using CapFrameX.PresentMonInterface;
using CapFrameX.Test.Mocks;
using CapFrameX.ViewModel;
using CapFrameX.ViewModel.OverlayRows;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Prism.Events;
using System;
using System.IO;
using System.Linq;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace CapFrameX.Test.ViewModel
{
    /// <summary>
    /// An edit on the overlay page has to enable the save button, also after the profile was
    /// switched: the switch reloads the entries, and the reloaded ones must report their edits.
    /// </summary>
    [STATestClass]
    public class OverlayViewModelSaveButtonTest
    {
        private string _configFolder;
        private MockSensorService _sensorService;
        private Mock<IAppConfiguration> _configuration;
        private Subject<(string key, object value)> _configurationChanges;
        private OverlayEntryProvider _provider;

        [TestInitialize]
        public void Setup()
        {
            _configFolder = Path.Combine(Path.GetTempPath(), "CxTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_configFolder);

            _sensorService = new MockSensorService(seed: 42);

            var core = new OverlayEntryCore();
            core.OverlayEntryCoreCompletionSource.SetResult(true);

            _configurationChanges = new Subject<(string key, object value)>();
            _configuration = new Mock<IAppConfiguration>();
            _configuration.SetupAllProperties();
            _configuration.Object.OverlayEntryConfigurationFile = 0;
            _configuration.Object.HardwareInfoSource = "Auto";
            _configuration.SetupGet(config => config.OnValueChanged).Returns(_configurationChanges);

            var eventAggregator = new Mock<IEventAggregator>();
            eventAggregator.Setup(aggregator => aggregator.GetEvent<PubSubEvent<ViewMessages.OptionPopupClosed>>())
                .Returns(new PubSubEvent<ViewMessages.OptionPopupClosed>());

            var rtss = new Mock<IRTSSService>();
            rtss.Setup(service => service.ProcessIdStream).Returns(new BehaviorSubject<int>(0));
            rtss.Setup(service => service.GetCurrentFramerate(It.IsAny<int>())).Returns(Tuple.Create(0.0, 0.0));

            var paths = new Mock<IPathService>();
            paths.Setup(service => service.ConfigFolder).Returns(_configFolder);

            _provider = new OverlayEntryProvider(
                _sensorService,
                _configuration.Object,
                eventAggregator.Object,
                Mock.Of<IOnlineMetricService>(),
                Mock.Of<ISystemInfo>(),
                rtss.Object,
                Mock.Of<ISensorConfig>(),
                core,
                Mock.Of<IThreadAffinityController>(),
                paths.Object,
                hookOverlayStatusService: null,
                Mock.Of<ILogger<OverlayEntryProvider>>(),
                () => Array.Empty<DetectedDisplay>());

            // Two saved profiles, so the switch loads real JSON instead of the defaults.
            _provider.GetOverlayEntries(false).Wait();
            _provider.SaveOverlayEntriesToJson(0).Wait();
            _provider.SaveOverlayEntriesToJson(1).Wait();
        }

        [TestCleanup]
        public void Cleanup()
        {
            _sensorService?.Dispose();
            _configurationChanges?.Dispose();
            foreach (string file in Directory.GetFiles(_configFolder))
                File.SetAttributes(file, FileAttributes.Normal);
            try { Directory.Delete(_configFolder, true); } catch { }
        }

        [TestMethod]
        public void EditBeforeSwitch_EnablesSave()
        {
            var viewModel = CreateViewModel();

            Toggle(viewModel.OverlayEntries.First());

            Assert.IsTrue(viewModel.SaveButtonIsEnable);
        }

        [TestMethod]
        public void PercentageDisplayEdit_EnablesSave()
        {
            var viewModel = CreateViewModel();
            var entry = viewModel.OverlayEntries.First(candidate => candidate.SupportsPercentageBar);

            entry.ValueDisplayMode = EOverlayValueDisplayMode.TextAndBar;

            Assert.IsTrue(viewModel.SaveButtonIsEnable);
        }

        [TestMethod]
        [DataRow("1", DisplayName = "Switch to profile 2")]
        [DataRow("0", DisplayName = "Switch to the active profile")]
        public void EditAfterSwitch_EnablesSave(string profile)
        {
            var viewModel = CreateViewModel();
            var before = viewModel.OverlayEntries.ToArray();

            viewModel.ConfigSwitchCommand.Execute(profile);
            PumpUntil(() => !viewModel.OverlayEntries.SequenceEqual(before), "the switched profile was never shown");
            PumpFor(TimeSpan.FromMilliseconds(300));
            Assert.IsFalse(viewModel.SaveButtonIsEnable, "a freshly loaded profile has nothing to save");

            Toggle(viewModel.OverlayEntries.First());

            Assert.IsTrue(viewModel.SaveButtonIsEnable, "the edit after the switch did not enable the save button");
        }

        [TestMethod]
        public void EditAfterTemplateAndSave_EnablesSave()
        {
            // Applying a template replaces the entries with templated clones.
            var viewModel = CreateViewModel();
            viewModel.ApplyOverlayTemplateCommand.Execute(null);
            Save(viewModel);

            Toggle(viewModel.OverlayEntries.First());

            Assert.IsTrue(viewModel.SaveButtonIsEnable, "the edit on a templated entry did not enable the save button");
        }

        [TestMethod]
        public void SwitchProfileApplyTemplateSaveThenEdit_EnablesSave()
        {
            // The reported sequence: profile 2 -> 1, load a template, save, keep editing.
            _provider.SwitchConfigurationTo(1).Wait();
            var viewModel = CreateViewModel();
            var profile2 = viewModel.OverlayEntries.ToArray();

            viewModel.ConfigSwitchCommand.Execute("0");
            PumpUntil(() => !viewModel.OverlayEntries.SequenceEqual(profile2), "profile 1 was never shown");
            PumpFor(TimeSpan.FromMilliseconds(300));

            viewModel.SelectedOverlayTemplate = EOverlayTemplate.Detailed;
            viewModel.ApplyOverlayTemplateCommand.Execute(null);
            Save(viewModel);

            Toggle(viewModel.OverlayEntries.First());

            Assert.IsTrue(viewModel.SaveButtonIsEnable, "the edit after template and save did not enable the save button");
        }

        [TestMethod]
        public void EditAfterTemplateRevertAndSave_EnablesSave()
        {
            // Reverting restores the entries stored when the template was applied.
            var viewModel = CreateViewModel();
            viewModel.ApplyOverlayTemplateCommand.Execute(null);
            viewModel.RevertOverlayTemplateCommand.Execute();
            Save(viewModel);

            Toggle(viewModel.OverlayEntries.First());

            Assert.IsTrue(viewModel.SaveButtonIsEnable, "the edit on a restored entry did not enable the save button");
        }

        [TestMethod]
        public void GroupRenameAfterTemplate_JoinsTheRowWithItsEmptyLines()
        {
            // As an MCP client renames an entry: the row it joins keeps its empty lines.
            var viewModel = CreateViewModel();
            viewModel.ApplyOverlayTemplateCommand.Execute(null);
            PumpFor(TimeSpan.FromMilliseconds(50));
            var rows = viewModel.RowEditor.Rows.Where(row => !row.IsRunHistory && row.Name.Length > 0).ToList();
            var target = rows.Last(row => row.EmptyLines > 0);
            var entry = rows.First(row => row.Name != target.Name && row.EmptyLines == 0).Entries[0];

            Task.Run(() => entry.GroupName = target.Name).Wait();
            PumpFor(TimeSpan.FromMilliseconds(50));

            Assert.AreEqual(target.EmptyLines, entry.GroupSeparators, "a renamed entry kept the empty lines of its old group");
            Assert.IsTrue(viewModel.RowEditor.Rows.Single(row => row.Name == target.Name).Entries.Contains(entry));
        }

        [TestMethod]
        public void SelectProfile_WithoutChanges_SwitchesAtOnce()
        {
            var viewModel = CreateViewModel();
            // The displays of this machine are new to the profile, which counts as a change.
            Save(viewModel);
            var before = viewModel.OverlayEntries.ToArray();

            viewModel.SelectProfileCommand.Execute("1");

            Assert.IsFalse(viewModel.IsProfileDialogOpen);
            Assert.IsTrue(viewModel.IsConfig1Checked);
            PumpUntil(() => viewModel.OverlayEntries.Any() && !viewModel.OverlayEntries.SequenceEqual(before), "the profile was never shown");
        }

        [TestMethod]
        public void SelectProfile_WithChanges_AsksFirst()
        {
            var viewModel = CreateViewModel();
            var before = viewModel.OverlayEntries.ToArray();
            Toggle(viewModel.OverlayEntries.First());

            viewModel.SelectProfileCommand.Execute("1");
            Assert.IsTrue(viewModel.IsProfileDialogOpen);
            Assert.IsTrue(viewModel.IsConfig0Checked, "the profile stays until the question is answered");

            viewModel.CancelProfileDialogCommand.Execute(null);
            PumpFor(TimeSpan.FromMilliseconds(200));
            Assert.IsFalse(viewModel.IsProfileDialogOpen);
            CollectionAssert.AreEqual(before, viewModel.OverlayEntries.ToArray());
            Assert.IsTrue(viewModel.SaveButtonIsEnable, "the changes are still there to save");
        }

        [TestMethod]
        [DataRow(true, DisplayName = "Save and switch")]
        [DataRow(false, DisplayName = "Discard changes")]
        public void SelectProfile_SavesOrDiscardsTheChanges(bool save)
        {
            var viewModel = CreateViewModel();
            var edited = viewModel.OverlayEntries.First();
            bool shown = !edited.ShowOnOverlay;
            Toggle(edited);
            viewModel.SelectProfileCommand.Execute("1");

            (save ? viewModel.SaveAndSwitchProfileCommand : viewModel.DiscardAndSwitchProfileCommand).Execute(null);
            PumpUntil(() => viewModel.IsConfig1Checked && viewModel.OverlayEntries.Any() && !viewModel.OverlayEntries.Contains(edited),
                "the second profile was never shown");
            PumpFor(TimeSpan.FromMilliseconds(300));
            Assert.IsFalse(viewModel.IsProfileDialogOpen);
            Assert.IsFalse(viewModel.SaveButtonIsEnable);
            Assert.IsFalse(viewModel.RowEditor.UndoCommand.CanExecute(), "the steps of the first profile do not belong to the second");

            _provider.SwitchConfigurationTo(0).Wait();
            var stored = _provider.GetOverlayEntries(false).Result.Single(entry => entry.Identifier == edited.Identifier);
            Assert.AreEqual(save ? shown : !shown, stored.ShowOnOverlay);
        }

        [TestMethod]
        public void SelectProfile_TheActiveOne_KeepsTheChanges()
        {
            var viewModel = CreateViewModel();
            Toggle(viewModel.OverlayEntries.First());

            viewModel.SelectProfileCommand.Execute("0");
            PumpFor(TimeSpan.FromMilliseconds(200));

            Assert.IsFalse(viewModel.IsProfileDialogOpen);
            Assert.IsTrue(viewModel.SaveButtonIsEnable);
        }

        [TestMethod]
        public void TheProfileHotkey_SwitchesWithoutAQuestion()
        {
            // It is pressed in a game, where nobody could answer.
            var viewModel = CreateViewModel();
            var before = viewModel.OverlayEntries.ToArray();
            Toggle(viewModel.OverlayEntries.First());
            var raised = new System.Collections.Generic.List<string>();
            viewModel.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

            Task.Run(() =>
            {
                viewModel.IsConfig1Checked = true;
                viewModel.ConfigSwitchCommand.Execute("1");
            }).Wait();
            CollectionAssert.Contains(raised, nameof(OverlayViewModel.IsConfig0Checked), "the button of the former profile has to give way");

            PumpUntil(() => viewModel.OverlayEntries.Any() && !viewModel.OverlayEntries.SequenceEqual(before), "the profile was never shown");
            Assert.IsFalse(viewModel.IsProfileDialogOpen);
        }

        [TestMethod]
        public void TheProfileHotkey_ClosesAnOpenQuestion()
        {
            // Its answer would save into the profile the hotkey has just loaded.
            var viewModel = CreateViewModel();
            var before = viewModel.OverlayEntries.ToArray();
            Toggle(viewModel.OverlayEntries.First());
            viewModel.SelectProfileCommand.Execute("1");
            Assert.IsTrue(viewModel.IsSwitchProfileQuestion);

            Task.Run(() => viewModel.ConfigSwitchCommand.Execute("1")).Wait();

            PumpUntil(() => viewModel.OverlayEntries.Any() && !viewModel.OverlayEntries.SequenceEqual(before), "the profile was never shown");
            Assert.IsFalse(viewModel.IsProfileDialogOpen);
        }

        [TestMethod]
        public void RowEdits_SurviveSavingAndLoading()
        {
            var viewModel = CreateViewModel();
            viewModel.ApplyOverlayTemplateCommand.Execute(EOverlayTemplate.Enthusiast);
            PumpFor(TimeSpan.FromMilliseconds(50));
            var editor = viewModel.RowEditor;
            var rows = editor.Items.OfType<OverlayRowItem>().ToList();
            Assert.IsTrue(rows.Count > 6, "the template shows too few rows for this test");
            editor.AddEmptyLineCommand.Execute(rows[2]);
            editor.AddEmptyLineCommand.Execute(rows[2]);
            editor.MoveRows(new[] { rows[1], rows[3] }, 8);
            editor.AddToRow(rows[4].Row.Entries, rows[3], 1);
            editor.RemoveRowCommand.Execute(rows[0]);
            string expected = Describe(viewModel);
            var hidden = viewModel.OverlayEntries.Where(entry => !entry.ShowOnOverlay).Select(entry => entry.Identifier).ToList();
            Save(viewModel);

            _provider.SwitchConfigurationTo(0).Wait();
            viewModel = CreateViewModel();

            Assert.AreEqual(expected, Describe(viewModel));
            CollectionAssert.AreEqual(hidden, viewModel.OverlayEntries.Where(entry => !entry.ShowOnOverlay).Select(entry => entry.Identifier).ToList());
        }

        [TestMethod]
        public void EntriesWithoutAGroupName_KeepTheirOwnEmptyLinesAfterLoading()
        {
            // Such an entry is a row of its own, so its empty lines are not those of the others.
            var viewModel = CreateViewModel();
            viewModel.ApplyOverlayTemplateCommand.Execute(EOverlayTemplate.Enthusiast);
            PumpFor(TimeSpan.FromMilliseconds(50));
            var entries = viewModel.OverlayEntries.Where(entry => entry.ShowOnOverlay).Take(3).ToList();
            foreach (var entry in entries)
            {
                entry.GroupName = string.Empty;
                entry.GroupSeparators = 0;
            }
            entries[2].GroupSeparators = 1;
            PumpFor(TimeSpan.FromMilliseconds(50));
            string expected = Describe(viewModel);
            Save(viewModel);

            _provider.SwitchConfigurationTo(0).Wait();

            Assert.AreEqual(expected, Describe(CreateViewModel()));
        }

        [TestMethod]
        public void SaveCopy_AsksBeforeItReplacesAnotherProfile()
        {
            var viewModel = CreateViewModel();
            viewModel.ApplyOverlayTemplateCommand.Execute(EOverlayTemplate.Detailed);
            string stored = File.ReadAllText(ProfileFile(1));

            viewModel.SaveConfigCommand.Execute("1");
            PumpFor(TimeSpan.FromMilliseconds(300));
            Assert.IsTrue(viewModel.IsReplaceProfileQuestion);
            Assert.AreEqual(stored, File.ReadAllText(ProfileFile(1)), "the profile stays until the question is answered");
            viewModel.CancelProfileDialogCommand.Execute(null);
            Assert.IsFalse(viewModel.IsProfileDialogOpen);
            Assert.AreEqual(stored, File.ReadAllText(ProfileFile(1)));

            viewModel.SaveConfigCommand.Execute("1");
            viewModel.ReplaceProfileCommand.Execute(null);
            PumpUntil(() => !viewModel.IsProfileDialogOpen && IsRewritten(ProfileFile(1), stored), "the copy was never saved");
            Assert.IsTrue(viewModel.IsConfig0Checked, "a copy does not switch the profile");
        }

        [TestMethod]
        public void SaveCopy_ToTheActiveProfile_SavesAtOnce()
        {
            var viewModel = CreateViewModel();
            Toggle(viewModel.OverlayEntries.First());

            viewModel.SaveConfigCommand.Execute("0");
            PumpUntil(() => !viewModel.SaveButtonIsEnable, "the profile was never saved");

            Assert.IsFalse(viewModel.IsProfileDialogOpen);
        }

        [TestMethod]
        [DataRow(0, DisplayName = "Save")]
        [DataRow(1, DisplayName = "Save copy to another profile")]
        [DataRow(2, DisplayName = "Save and switch")]
        public void AFailedSave_IsReported(int way)
        {
            var viewModel = CreateViewModel();
            Toggle(viewModel.OverlayEntries.First());
            File.SetAttributes(ProfileFile(way == 1 ? 1 : 0), FileAttributes.ReadOnly);

            if (way == 0)
                viewModel.SaveConfigCommand.Execute("3");
            else if (way == 1)
            {
                viewModel.SaveConfigCommand.Execute("1");
                viewModel.ReplaceProfileCommand.Execute(null);
            }
            else
            {
                viewModel.SelectProfileCommand.Execute("1");
                viewModel.SaveAndSwitchProfileCommand.Execute(null);
            }

            PumpUntil(() => viewModel.IsSaveFailedMessage, "nothing said that the profile was not saved");
            StringAssert.Contains(viewModel.ProfileDialogTitle, way == 1 ? "2" : "1");
            Assert.IsTrue(viewModel.SaveButtonIsEnable, "the changes are still there to save");
            Assert.IsTrue(viewModel.IsConfig0Checked, "the changes would be lost with a switch");
        }

        [TestMethod]
        public void MinimumOverlay_LeavesNoGraphBehind()
        {
            var viewModel = CreateViewModel();
            foreach (var entry in viewModel.OverlayEntries.Where(entry => entry.ShowGraphIsEnabled))
                entry.ShowGraph = true;

            viewModel.SetToMinOsdCommand.Execute(null);

            CollectionAssert.AreEquivalent(new[] { "CaptureTimer", "Framerate", "Frametime" },
                viewModel.OverlayEntries.Where(OverlayRow.IsInOverlay).Select(entry => entry.Identifier).ToList());
        }

        [TestMethod]
        public void CopyStyle_LeavesTheLimitsAloneByDefault()
        {
            // Copied from a value without limits, they would delete those of all others.
            var checkboxes = CreateViewModel().Checkboxes;

            Assert.IsFalse(checkboxes.Limits);
            Assert.IsTrue(checkboxes.Colors);
            Assert.IsTrue(checkboxes.Format);
        }

        [TestMethod]
        public void TypingInAField_AllowsSavingBeforeTheFieldIsLeft()
        {
            var viewModel = CreateViewModel();
            Save(viewModel);
            Assert.IsFalse(viewModel.CanSaveProfile);

            viewModel.IsEditingField = true;
            Assert.IsTrue(viewModel.CanSaveProfile);
            Assert.IsFalse(viewModel.SaveButtonIsEnable, "nothing is stored in the entry so far");

            viewModel.IsEditingField = false;
            Assert.IsFalse(viewModel.CanSaveProfile);
        }

        [TestMethod]
        public void Undo_TakesBackATemplateAndEnablesSave()
        {
            var viewModel = CreateViewModel();
            string before = Describe(viewModel);
            viewModel.ApplyOverlayTemplateCommand.Execute(EOverlayTemplate.Detailed);
            PumpFor(TimeSpan.FromMilliseconds(50));
            Assert.AreNotEqual(before, Describe(viewModel));
            Save(viewModel);

            viewModel.RowEditor.UndoCommand.Execute();

            Assert.AreEqual(before, Describe(viewModel));
            Assert.IsTrue(viewModel.SaveButtonIsEnable, "the saved profile differs again");
            CollectionAssert.AreEqual(viewModel.OverlayEntries.ToArray(), _provider.GetOverlayEntries(false).Result,
                "the overlay has to show the same order as the page");
        }

        [TestMethod]
        public void UndoBackToTheSavedProfile_LeavesNothingToSave()
        {
            var viewModel = CreateViewModel();
            var editor = viewModel.RowEditor;
            viewModel.ApplyOverlayTemplateCommand.Execute(EOverlayTemplate.Enthusiast);
            Save(viewModel);
            var rows = editor.Items.OfType<OverlayRowItem>().ToList();

            editor.MoveRows(new[] { rows[1] }, 5);
            editor.AddEmptyLineCommand.Execute(rows[2]);
            Assert.IsTrue(_provider.HasPendingChanges);
            editor.UndoCommand.Execute();
            Assert.IsTrue(viewModel.SaveButtonIsEnable, "the row is still moved");
            editor.UndoCommand.Execute();
            Assert.IsFalse(viewModel.SaveButtonIsEnable, "the profile is as saved");
            Assert.IsFalse(_provider.HasPendingChanges, "neither a switch nor the exit has to ask");

            editor.RedoCommand.Execute();
            Assert.IsTrue(viewModel.SaveButtonIsEnable);
            Save(viewModel);
            editor.UndoCommand.Execute();
            Assert.IsTrue(viewModel.SaveButtonIsEnable, "the file holds the moved row by now");
            editor.RedoCommand.Execute();
            Assert.IsFalse(viewModel.SaveButtonIsEnable);

            editor.UndoCommand.Execute();
            viewModel.SelectProfileCommand.Execute("1");
            Assert.IsTrue(viewModel.IsProfileDialogOpen);
        }

        [TestMethod]
        public void UndoBackToTheLoadedProfile_LeavesNothingToSave()
        {
            var viewModel = CreateViewModel();
            var before = viewModel.OverlayEntries.ToArray();
            viewModel.SelectProfileCommand.Execute("1");
            if (viewModel.IsProfileDialogOpen)
                viewModel.DiscardAndSwitchProfileCommand.Execute(null);
            PumpUntil(() => viewModel.OverlayEntries.Any() && !viewModel.OverlayEntries.SequenceEqual(before), "the profile was never shown");
            PumpFor(TimeSpan.FromMilliseconds(300));

            Toggle(viewModel.OverlayEntries.First());
            PumpFor(TimeSpan.FromMilliseconds(50));
            Assert.IsTrue(viewModel.SaveButtonIsEnable);
            viewModel.RowEditor.UndoCommand.Execute();

            Assert.IsFalse(viewModel.SaveButtonIsEnable);
            Assert.IsFalse(_provider.HasPendingChanges);
        }

        [TestMethod]
        public void UndoAfterAnotherClientSaved_KeepsTheChangesMarked()
        {
            var viewModel = CreateViewModel();
            Save(viewModel);
            Toggle(viewModel.OverlayEntries.First());
            PumpFor(TimeSpan.FromMilliseconds(50));
            // As an MCP client saves: the file holds the edit, the page only knows the state before it.
            _provider.SaveOverlayEntriesToJson(0).Wait();

            viewModel.RowEditor.UndoCommand.Execute();

            Assert.IsTrue(viewModel.SaveButtonIsEnable);
            Assert.IsTrue(_provider.HasPendingChanges, "the file differs from the page");
        }

        [TestMethod]
        public void AnEntryMovedByAnotherClient_MovesInTheList()
        {
            var viewModel = CreateViewModel();
            var expected = viewModel.OverlayEntries.ToList();
            var moved = expected[3];
            expected.RemoveAt(3);
            expected.Insert(0, moved);

            Task.Run(() =>
            {
                _provider.MoveEntry(3, 0);
                _provider.PublishEntryOrder();
            }).Wait();
            PumpFor(TimeSpan.FromMilliseconds(100));

            CollectionAssert.AreEqual(expected, viewModel.OverlayEntries.ToList());
            Assert.IsTrue(viewModel.RowEditor.UndoCommand.CanExecute());
        }

        private static string Describe(OverlayViewModel viewModel) => string.Join(" | ", viewModel.RowEditor.Rows.Select(row =>
            $"{row.EmptyLines} {row.Name}: {string.Join(" ", row.Entries.Select(entry => entry.Identifier))}"));

        private string ProfileFile(int index) => Path.Combine(_configFolder, $"OverlayEntryConfiguration_{index}.json");

        private void Save(OverlayViewModel viewModel)
        {
            viewModel.SaveConfigCommand.Execute("3");
            PumpUntil(() => !viewModel.SaveButtonIsEnable && !_provider.HasPendingChanges, "saving did not reset the save button");
        }

        private static void Toggle(IOverlayEntry entry) => entry.ShowOnOverlay = !entry.ShowOnOverlay;

        private OverlayViewModel CreateViewModel()
        {
            var overlayService = new Mock<IOverlayService>();

            var viewModel = new OverlayViewModel(
                overlayService.Object,
                _provider,
                _configuration.Object,
                Mock.Of<IPathService>(),
                _sensorService,
                Mock.Of<IRTSSService>(),
                Mock.Of<IThreadAffinityController>(),
                Mock.Of<IOnlineMetricService>(),
                new OverlayTemplateService(_sensorService),
                hookLearnedProfileService: null,
                hookOverlayStatusService: null);

            PumpUntil(() => viewModel.OverlayEntries.Any(), "the initial profile was never shown");
            PumpFor(TimeSpan.FromMilliseconds(300));
            return viewModel;
        }

        // The provider may still be writing: reading must neither fail then nor lock the file against it.
        private static bool IsRewritten(string file, string before)
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            string text = new StreamReader(stream).ReadToEnd().TrimEnd();
            return text != before.TrimEnd() && text.EndsWith('}');
        }

        private static void PumpUntil(Func<bool> condition, string message)
        {
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            while (true)
            {
                PumpOnce();
                if (condition())
                    return;
                if (DateTime.UtcNow > deadline)
                    Assert.Fail(message);
                Thread.Sleep(10);
            }
        }

        private static void PumpFor(TimeSpan duration)
        {
            var end = DateTime.UtcNow + duration;
            while (DateTime.UtcNow < end)
            {
                PumpOnce();
                Thread.Sleep(10);
            }
        }

        private static void PumpOnce()
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,
                new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
        }
    }
}
