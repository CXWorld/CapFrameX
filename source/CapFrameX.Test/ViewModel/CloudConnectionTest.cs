using CapFrameX.Contracts.Configuration;
using CapFrameX.Contracts.Data;
using CapFrameX.Contracts.Localization;
using CapFrameX.Data;
using CapFrameX.Statistics.NetStandard.Contracts;
using CapFrameX.ViewModel;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Moq;
using Prism.Events;
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace CapFrameX.Test.ViewModel
{
    /// <summary>
    /// Without a connection, the Cloud page stayed at "Uploading..." with its buttons disabled and
    /// said nothing.
    /// </summary>
    [TestClass]
    public class CloudConnectionTest
    {
        private const string CollectionId = "12345678-1234-1234-1234-123456789012";
        private readonly List<string> _messages = new List<string>();

        [TestMethod]
        [DataRow(typeof(HttpRequestException))]
        [DataRow(typeof(TaskCanceledException))]
        public async Task AFailedUploadIsReportedAndCanBeRepeated(Type error)
        {
            var sut = CreateSut(_ => throw (Exception)Activator.CreateInstance(error));

            await sut.UploadRecords();

            AssertUploadCanBeRepeated(sut);
        }

        // The sign-in page of a public network answers with success, but without the link.
        [TestMethod]
        public async Task AnAnswerWithoutALinkIsReportedAsNoConnection()
        {
            var sut = CreateSut(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>login</html>") });

            await sut.UploadRecords();

            AssertUploadCanBeRepeated(sut);
            StringAssert.Contains(_messages[0], CxLang.T("CloudViewModel_ServerNotReached"));
        }

        [TestMethod]
        [DataRow("{ \"message\": \"Maintenance\" }")]
        [DataRow("<html>502</html>")]
        public async Task ARefusedUploadKeepsTheRecords(string body)
        {
            var sut = CreateSut(_ => new HttpResponseMessage(HttpStatusCode.BadGateway) { Content = new StringContent(body) });

            await sut.UploadRecords();

            AssertUploadCanBeRepeated(sut);
        }

        [TestMethod]
        public async Task ASuccessfulUploadShowsTheLinkAndEmptiesTheTable()
        {
            var sut = CreateSut(_ =>
            {
                var response = new HttpResponseMessage(HttpStatusCode.Created);
                response.Headers.Location = new Uri("https://example.com/share/1");
                return response;
            });

            await sut.UploadRecords();

            Assert.AreEqual("https://example.com/share/1", sut.ShareUrl);
            Assert.AreEqual(0, sut.CloudEntries.Count);
            Assert.IsFalse(sut.ShowUploadInfo);
            Assert.AreEqual(0, _messages.Count);
        }

        [TestMethod]
        public async Task ARecordAddedDuringAnUpload_WaitsForTheNextOne()
        {
            var added = new CloudEntry { FileRecordInfo = Mock.Of<IFileRecordInfo>() };
            CloudViewModel sut = null;
            sut = CreateSut(_ =>
            {
                sut.CloudEntries.Add(added);
                Assert.IsFalse(sut.EnableClearAndUploadButton, "A second upload could start.");
                Assert.IsFalse(sut.ShowUploadDescriptionTextBox);
                var response = new HttpResponseMessage(HttpStatusCode.Created);
                response.Headers.Location = new Uri("https://example.com/share/1");
                return response;
            });

            await sut.UploadRecords();

            Assert.AreEqual(0, _messages.Count);
            CollectionAssert.AreEqual(new[] { added }, sut.CloudEntries);
            Assert.IsTrue(sut.EnableClearAndUploadButton);
        }

        [TestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public async Task AFailedDownloadIsReportedAndCanBeRepeated(bool answers)
        {
            var sut = CreateSut(_ => answers
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html>login</html>") }
                : throw new HttpRequestException());
            sut.DownloadIDString = CollectionId;

            await sut.DownloadCaptureCollection(sut.DownloadIDString);

            Assert.IsFalse(sut.ShowDownloadInfo);
            Assert.IsTrue(sut.EnableDownloadButton);
            Assert.AreEqual(CollectionId, sut.DownloadIDString);
            Assert.AreEqual(1, _messages.Count);
        }

        private void AssertUploadCanBeRepeated(CloudViewModel sut)
        {
            Assert.IsFalse(sut.ShowUploadInfo, "Nothing is being uploaded any more.");
            Assert.IsTrue(sut.EnableClearAndUploadButton);
            Assert.IsTrue(sut.ShowUploadDescriptionTextBox);
            Assert.AreEqual(1, sut.CloudEntries.Count, "The records stay for the next try.");
            Assert.AreEqual(1, _messages.Count);
        }

        private CloudViewModel CreateSut(Func<HttpRequestMessage, HttpResponseMessage> answer)
        {
            var events = new EventAggregator();
            CloudViewModel sut = null;
            sut = new CloudViewModel(Mock.Of<IStatisticProvider>(), Mock.Of<IRecordManager>(), events,
                Mock.Of<IAppConfiguration>(), Mock.Of<IPathService>(), NullLogger<CloudViewModel>.Instance,
                Mock.Of<IAppVersionProvider>(), new LoginManager(NullLogger<LoginManager>.Instance, events))
            {
                CreateClient = () => new HttpClient(new Server(answer)) { BaseAddress = new Uri("https://example.com/api/") },
                ShowMessage = text =>
                {
                    Assert.IsFalse(sut.ShowUploadInfo || sut.ShowDownloadInfo, "Nothing runs any more behind the message.");
                    _messages.Add(text);
                }
            };
            sut.CloudEntries.Add(new CloudEntry { FileRecordInfo = Mock.Of<IFileRecordInfo>() });
            return sut;
        }

        private sealed class Server(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
        {
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                await Task.Yield();
                return answer(request);
            }
        }
    }
}
