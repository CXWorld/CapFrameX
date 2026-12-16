using CapFrameX.Contracts.Configuration;
using CapFrameX.Data;
using CapFrameX.Remote.JsonPayload;
using EmbedIO;
using EmbedIO.Routing;
using EmbedIO.WebApi;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;

namespace CapFrameX.Remote
{
    public class CaptureController : WebApiController
    {
        private readonly CaptureManager _captureManager;
        private readonly IAppConfiguration _appConfiguration;
        private readonly IPathService _pathService;

        public CaptureController(CaptureManager captureManager, IAppConfiguration appConfiguration, IPathService pathService)
        {
            _captureManager = captureManager;
            _appConfiguration = appConfiguration;
            _pathService = pathService;
        }

        /// <summary>
        /// A remote caller may only choose a folder below the capture root: the app runs elevated, and
        /// a network path would make it authenticate to that host.
        /// </summary>
        public static bool IsAllowedRecordDirectory(string recordDirectory, string captureRoot)
        {
            if (recordDirectory == null)
                return true;

            return Path.IsPathFullyQualified(recordDirectory)
                && !recordDirectory.StartsWith(@"\\", StringComparison.Ordinal)
                && !recordDirectory.StartsWith("//", StringComparison.Ordinal)
                && !string.IsNullOrEmpty(captureRoot)
                && RecordFolderPath.IsInFolder(recordDirectory, captureRoot);
        }

        [Route(HttpVerbs.Post, "/capture")]
        public async Task<object> StartCapture()
        {
            try
            {
                var parameters = await HttpContext.GetRequestDataAsync<StartCapturePayload>();
                var captureRoot = _pathService.ResolveDocumentsPlaceholder(_appConfiguration.CaptureRootDirectory);
                if (!IsAllowedRecordDirectory(parameters.RecordDirectory, captureRoot))
                {
                    Response.StatusCode = (int)HttpStatusCode.BadRequest;
                    return new
                    {
                        Message = "RecordDirectory has to be a folder below the capture root."
                    };
                }

                var processes = Process.GetProcessesByName(parameters.ProcessName);

                await _captureManager.StartCapture(new CaptureOptions()
                {
                    CaptureTime = parameters.CaptureTime,
                    CaptureFileMode = parameters.CaptureFileMode,
                    ProcessInfo = (parameters.ProcessName, processes.FirstOrDefault().Id),
                    RecordDirectory = parameters.RecordDirectory,
                    Remote = true,
                    Comment = parameters.Comment,
                });

                return new
                {
                    Message = "Capture started"
                };
            }
            catch (Exception ecx)
            {
                Response.StatusCode = (int)HttpStatusCode.InternalServerError;
                return new
                {
                    Message = ecx.Message
                };
            }
        }

        [Route(HttpVerbs.Delete, "/capture")]
        public async Task<object> StopCapture()
        {
            try
            {
                await _captureManager.StopCapture();

                return new
                {
                    Message = "Capture stopped"
                };
            }
            catch (Exception ecx)
            {
                Response.StatusCode = (int)HttpStatusCode.InternalServerError;
                return new
                {
                    Message = ecx.Message
                };
            }
        }

        [Route(HttpVerbs.Get, "/processes")]
        public async Task<IEnumerable<string>> GetProcesses()
        {
            return await Task.FromResult(_captureManager.GetAllNonBlacklistedProcesses().Select(info => info.Item1));
        }
    }
}
