using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace CapFrameX.Test.ViewModel
{
    /// <summary>
    /// Deleting records or a folder asks first. The tests only answer No: a Yes would fill the
    /// recycle bin of the user.
    /// </summary>
    [STATestClass]
    public class ControlViewModelDeleteTest
    {
        private string _folder;

        [TestInitialize]
        public void Initialize()
        {
            _folder = Path.Combine(Path.GetTempPath(), "CapFrameX.ControlViewModelDeleteTests", Guid.NewGuid().ToString("N"), "Runs");
            Directory.CreateDirectory(_folder);
            RecordListContext.WriteRecord(_folder, "a.json", gameName: "Game A");
            RecordListContext.WriteRecord(_folder, "b.json", gameName: "Game B");
        }

        [TestCleanup]
        public void Cleanup()
        {
            if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        }

        [TestMethod]
        [DataRow(false, DisplayName = "context menu")]
        [DataRow(true, DisplayName = "Del key")]
        public void DeletingARecord_NamesItAndKeepsItWhenDeclined(bool withKey)
        {
            using var context = new RecordListContext(_folder);
            Decline(context);
            context.SelectAndLoad(context.Model.RecordInfoList.Single(record => record.GameName == "Game A"));

            (withKey ? context.Model.DeleteRecordCommand : context.Model.DeleteRecordFileCommand).Execute(null);

            StringAssert.Contains(_question, "Game A");
            Assert.HasCount(2, Directory.GetFiles(_folder));
        }

        [TestMethod]
        public void DeletingSeveralRecords_StatesTheirNumber()
        {
            using var context = new RecordListContext(_folder);
            Decline(context);
            context.Model.SelectedRecordingsCommand.Execute(context.Model.RecordInfoList.ToList());

            context.Model.DeleteRecordFileCommand.Execute(null);

            StringAssert.Contains(_question, "2");
            Assert.HasCount(2, Directory.GetFiles(_folder));
        }

        [TestMethod]
        public void DeletingTheFolder_NamesItWithTheNumberOfFilesInside()
        {
            string sub = Directory.CreateDirectory(Path.Combine(_folder, "Sub")).FullName;
            RecordListContext.WriteRecord(sub, "c.json");
            using var context = new RecordListContext(_folder);
            Decline(context);

            context.Model.DeleteFolderCommand.Execute(null);

            StringAssert.Contains(_question, "Runs");
            StringAssert.Contains(_question, "3");
            Assert.IsTrue(Directory.Exists(_folder));
            Assert.AreEqual(_folder, context.Configuration.ObservedDirectory);
        }

        private string _question;

        private void Decline(RecordListContext context)
            => context.Model.ConfirmDeletion = (_, question) =>
            {
                _question = question;
                return false;
            };
    }
}
