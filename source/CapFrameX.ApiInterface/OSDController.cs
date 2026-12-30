using CapFrameX.Contracts.Overlay;
using EmbedIO;
using EmbedIO.Routing;
using EmbedIO.WebApi;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace CapFrameX.ApiInterface
{
    public class OSDController: WebApiController
    {
        private readonly IOverlayService _overlayService;
        private readonly IRemoteOverlayDemand _remoteOverlayDemand;

        public OSDController(IOverlayService overlayService, IRemoteOverlayDemand remoteOverlayDemand)
        {
            _overlayService = overlayService;
            _remoteOverlayDemand = remoteOverlayDemand;
        }

        [Route(HttpVerbs.Get, "/osd")]
        public Task<string[]> GetOsd([QueryField] bool showAll)
        {
            // Keeps the entries refreshing while the overlay is off. The first read after a pause
            // still returns the values from the moment the refresh stopped.
            _remoteOverlayDemand.RegisterRequest();
            return Task.FromResult(GetEntries(_overlayService, showAll));
        }


        public static string[] GetEntries(IOverlayService overlayService, bool showAll)
        {
            return overlayService.CurrentOverlayEntries
                .Where(e => showAll || (e.IsEntryEnabled && e.ShowOnOverlay))
                .GroupBy(e => e.GroupName)
                .Select(g => $"{g.Key}  {string.Join(" ", g.Select(FormatEntry))}")
                .ToArray();
        }

        private static string FormatEntry(IOverlayEntry entry)
        {
            try
            {
                // Not read for a while; the overlay draws the same. 0 would be a fan that stands still.
                if (entry.OverlayEntryType == EOverlayEntryType.Mainboard && entry.Value == null)
                    return "-";

                double entryValue = 0;

                if (entry.Value != null && entry.IsNumeric)
                {
                    try 
                    {
                        entryValue = Convert.ToDouble(entry.Value, CultureInfo.InvariantCulture);
                    }
                    catch { entryValue = double.NaN; }
                }

                return entry.IsNumeric ? string.Format(CultureInfo.InvariantCulture, entry.ValueAlignmentAndDigits, entryValue) + (entry.StableIdentifier != null && entry.StableIdentifier.Contains("/temperature/") ? "°C " : entry.ValueUnitFormat ) : entry.Value?.ToString();
            } catch(Exception)
            {
                return string.Empty;
            }
        }
    }
}
