using System.Collections.Generic;
using System.Linq;
using CapFrameX.Contracts.Configuration;
using CapFrameX.ViewModel;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;

namespace CapFrameX.Test.ViewModel
{
    [TestClass]
    public class RecordGroupsTest
    {
        private IAppConfiguration _configuration;

        [TestInitialize]
        public void Initialize()
        {
            var configuration = new Mock<IAppConfiguration>();
            configuration.SetupAllProperties();
            _configuration = configuration.Object;
        }

        [TestMethod]
        public void Of_GivesEveryGameOneExpandedGroup()
        {
            var groups = new RecordGroups(_configuration);

            Assert.IsTrue(groups.Of("Game A").IsExpanded);
            Assert.AreSame(groups.Of("Game A"), groups.Convert("Game A", typeof(object), null, null));
            Assert.AreNotSame(groups.Of("Game A"), groups.Of("Game B"));
            Assert.AreSame(groups.Of(""), groups.Of(null), "Records without a game name.");
        }

        [TestMethod]
        public void CollapsedGames_SurviveARestart()
        {
            new RecordGroups(_configuration).Of("Game A").IsExpanded = false;

            var restarted = new RecordGroups(_configuration);
            Assert.IsFalse(restarted.Of("Game A").IsExpanded);
            Assert.IsTrue(restarted.Of("Game B").IsExpanded);

            restarted.Of("Game A").IsExpanded = true;
            Assert.IsEmpty(_configuration.RecordListCollapsedGames);
        }

        [TestMethod]
        public void Search_ExpandsEveryGroupAndForgetsWhatWasCollapsedDuringIt()
        {
            var groups = new RecordGroups(_configuration);
            var gameA = groups.Of("Game A");
            var gameB = groups.Of("Game B");
            gameA.IsExpanded = false;

            groups.IsSearching = true;
            Assert.IsTrue(gameA.IsExpanded);
            gameB.IsExpanded = false;
            Assert.IsFalse(gameB.IsExpanded);
            CollectionAssert.AreEqual(new[] { "Game A" }, _configuration.RecordListCollapsedGames);

            groups.IsSearching = false;
            Assert.IsFalse(gameA.IsExpanded);
            Assert.IsTrue(gameB.IsExpanded);
        }

        [TestMethod]
        public void SetExpanded_NotifiesTheChangedGroupsOnly()
        {
            var groups = new RecordGroups(_configuration);
            var changed = new List<string>();
            foreach (var name in new[] { "Game A", "Game B", "Game C" })
                groups.Of(name).PropertyChanged += (sender, _) => changed.Add(((RecordGroup)sender).GameName);
            int raised = 0;
            groups.ExpansionChanged += (_, _) => raised++;
            groups.Of("Game A").IsExpanded = false;

            groups.SetExpanded(["Game A", "Game B", "Game B"], false);
            groups.SetExpanded(["Game A", "Game B"], false);

            CollectionAssert.AreEqual(new[] { "Game A", "Game B" }, changed);
            Assert.AreEqual(2, raised);
            CollectionAssert.AreEquivalent(new[] { "Game A", "Game B" }, _configuration.RecordListCollapsedGames.ToArray());
        }
    }
}
