using CapFrameX.ViewModel;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;

namespace CapFrameX.Test.ViewModel
{
    [TestClass]
    public class ComparisonLegendTitleTest
    {
        private static string Line(string context, string addition) => context + Environment.NewLine + addition;

        [TestMethod]
        public void LabelsThatDifferStayAsTheyAre()
        {
            CollectionAssert.AreEqual(new[] { "CPU 1", "CPU 2" }, ComparisonViewModel.CreateLegendTitles(new[]
            {
                ("CPU 1", "Game", "10:00"),
                ("CPU 2", "Game", "10:05")
            }));
        }

        [TestMethod]
        public void EqualLabelsOfDifferentGamesNameTheGame()
        {
            CollectionAssert.AreEqual(new[] { Line("PC", "Game A"), Line("PC", "Game B") }, ComparisonViewModel.CreateLegendTitles(new[]
            {
                ("PC", "Game A", "10:00"),
                ("PC", "Game B", "10:05")
            }));
        }

        [TestMethod]
        public void EqualLabelsOfTheSameGameNameTheTime()
        {
            CollectionAssert.AreEqual(new[] { Line("PC", "10:00"), "Other PC", Line("PC", "10:05") }, ComparisonViewModel.CreateLegendTitles(new[]
            {
                ("PC", "Game", "10:00"),
                ("Other PC", "Game", "10:02"),
                ("PC", "Game", "10:05")
            }));
        }

        // Two records of one game made the names of all games disappear.
        [TestMethod]
        public void SeveralGamesOfWhichOneRepeatsNameTheGameAndTheTimeOfTheRepeatedOne()
        {
            CollectionAssert.AreEqual(new[]
            {
                Line(Line("PC", "Game A"), "10:00"),
                Line("PC", "Game B"),
                Line(Line("PC", "Game A"), "10:10")
            }, ComparisonViewModel.CreateLegendTitles(new[]
            {
                ("PC", "Game A", "10:00"),
                ("PC", "Game B", "10:05"),
                ("PC", "Game A", "10:10")
            }));
        }

        [TestMethod]
        public void RecordsWithoutLabelsGetNone()
        {
            CollectionAssert.AreEqual(new[] { "", "" }, ComparisonViewModel.CreateLegendTitles(new[]
            {
                ("", "Game A", "10:00"),
                ("", "Game B", "10:05")
            }));
        }
    }
}
