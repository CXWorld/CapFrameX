using CapFrameX.Contracts.Logging;
using CapFrameX.Data.Logging;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using System;

namespace CapFrameX.Test.Data
{
    [TestClass]
    public class LogEntryManagerTest
    {
        // The rows of the Capture page are gone with the app, so a lost capture left no trace.
        [TestMethod]
        [DataRow(ELogMessageType.Error, 1)]
        [DataRow(ELogMessageType.BasicInfo, 0)]
        [DataRow(ELogMessageType.AdvancedInfo, 0)]
        public void Errors_AreAlsoWrittenToTheLogFile(ELogMessageType type, int expected)
        {
            var logger = new Mock<ILogger<LogEntryManager>>();

            new LogEntryManager(logger.Object).AddLogEntry("No file will be written.", type, false);

            logger.Verify(log => log.Log(LogLevel.Warning, It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((state, _) => state.ToString().Contains("No file will be written.")),
                null, It.IsAny<Func<It.IsAnyType, Exception, string>>()), Times.Exactly(expected));
        }
    }
}
