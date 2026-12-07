using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace CapFrameX
{
    /// <summary>
    /// The parts of a Windows event that <see cref="UnexpectedExitReport"/> reads, parsed from the
    /// event's XML. The named event data are language-independent, unlike the rendered message.
    /// </summary>
    public sealed class WindowsEventRecord
    {
        // SystemTime has seven fractional digits on current Windows versions, DateTime takes no more.
        private static readonly Regex ExcessFractionDigits = new Regex(@"(\.\d{7})\d+", RegexOptions.CultureInvariant);

        /// <summary>
        /// An event with the given fields.
        /// </summary>
        public WindowsEventRecord(string providerName, int id, DateTime timeCreatedUtc,
            IReadOnlyDictionary<string, string> data, string text)
        {
            ProviderName = providerName ?? string.Empty;
            Id = id;
            TimeCreatedUtc = DateTime.SpecifyKind(timeCreatedUtc, DateTimeKind.Utc);
            Data = data ?? new Dictionary<string, string>();
            Text = text ?? string.Empty;
        }

        /// <summary>
        /// The provider that wrote the event, such as "Application Error".
        /// </summary>
        public string ProviderName { get; }

        /// <summary>
        /// The event ID.
        /// </summary>
        public int Id { get; }

        /// <summary>
        /// When the event was written.
        /// </summary>
        public DateTime TimeCreatedUtc { get; }

        /// <summary>
        /// The named values of the event data.
        /// </summary>
        public IReadOnlyDictionary<string, string> Data { get; }

        /// <summary>
        /// The unnamed values of the event data, one per line: the report of the .NET runtime.
        /// </summary>
        public string Text { get; }

        /// <summary>
        /// The named value <paramref name="name"/>, or an empty string.
        /// </summary>
        public string Get(string name)
            => Data.TryGetValue(name, out string value) ? value ?? string.Empty : string.Empty;

        /// <summary>
        /// Parses the XML of an event as <c>EventRecord.ToXml</c> returns it.
        /// </summary>
        public static WindowsEventRecord Parse(string xml)
        {
            XElement root = XElement.Parse(xml);
            XNamespace ns = root.Name.Namespace;
            XElement system = root.Element(ns + "System")
                ?? throw new FormatException("The event has no System element.");

            string provider = system.Element(ns + "Provider")?.Attribute("Name")?.Value;
            int id = int.Parse(system.Element(ns + "EventID")?.Value ?? "0", NumberStyles.Integer, CultureInfo.InvariantCulture);
            string systemTime = system.Element(ns + "TimeCreated")?.Attribute("SystemTime")?.Value
                ?? throw new FormatException("The event has no creation time.");
            DateTime timeCreatedUtc = DateTime.Parse(ExcessFractionDigits.Replace(systemTime, "$1"), CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

            var data = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var texts = new List<string>();
            IEnumerable<XElement> values = root.Element(ns + "EventData")?.Elements(ns + "Data") ?? Enumerable.Empty<XElement>();
            foreach (XElement value in values)
            {
                string name = value.Attribute("Name")?.Value;
                if (string.IsNullOrEmpty(name))
                    texts.Add(value.Value);
                else
                    data[name] = value.Value;
            }

            return new WindowsEventRecord(provider, id, timeCreatedUtc, data, string.Join(Environment.NewLine, texts).Trim());
        }
    }
}
