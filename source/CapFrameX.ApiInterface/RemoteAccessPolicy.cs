using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;

namespace CapFrameX.ApiInterface
{
    /// <summary>
    /// Decides which requests the embedded web server answers. It listens on every interface
    /// (<c>http://*</c>), so the caller's address, not the binding, keeps it local unless
    /// <c>WebserviceAllowRemoteAccess</c> is on. The Host header has to name this machine or an IP
    /// address, which stops DNS rebinding, and a browser's Origin has to be a local page, which stops
    /// websites in the user's browser. The network setting is read for every request, so switching it
    /// needs no restart.
    /// </summary>
    public sealed class RemoteAccessPolicy
    {
        /// <summary>OBS serves the local file of a browser source as http://absolute/&lt;path&gt;.</summary>
        private const string ObsLocalFileHost = "absolute";

        private readonly Func<bool> _allowNetwork;
        private readonly string[] _machineNames;

        public RemoteAccessPolicy(bool allowNetwork, params string[] machineNames)
            : this(() => allowNetwork, machineNames)
        {
        }

        public RemoteAccessPolicy(Func<bool> allowNetwork, params string[] machineNames)
        {
            _allowNetwork = allowNetwork;
            _machineNames = machineNames ?? Array.Empty<string>();
        }

        public static RemoteAccessPolicy ForThisMachine(Func<bool> allowNetwork)
        {
            var hosts = new List<string> { Environment.MachineName };
            try
            {
                // The NetBIOS name has at most 15 characters; the DNS host name is the whole one.
                string dnsHost = Dns.GetHostName();
                if (!string.IsNullOrEmpty(dnsHost) && !hosts.Contains(dnsHost, StringComparer.OrdinalIgnoreCase))
                    hosts.Add(dnsHost);
            }
            catch (Exception) { }

            string domain = null;
            try { domain = System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().DomainName; }
            catch (Exception) { }

            var names = new List<string>();
            foreach (var host in hosts)
            {
                names.Add(host);
                names.Add(host + ".local");
                if (!string.IsNullOrEmpty(domain))
                    names.Add(host + "." + domain);
            }

            return new RemoteAccessPolicy(allowNetwork, names.ToArray());
        }

        public bool IsCallerAllowed(IPAddress remoteAddress)
        {
            if (remoteAddress == null)
                return false;

            if (remoteAddress.IsIPv4MappedToIPv6)
                remoteAddress = remoteAddress.MapToIPv4();

            return IPAddress.IsLoopback(remoteAddress) || (_allowNetwork() && IsPrivate(remoteAddress));
        }

        public bool IsHostAllowed(string hostHeader)
        {
            string host = HostWithoutPort(hostHeader);
            return !string.IsNullOrEmpty(host) && (IPAddress.TryParse(host, out _) || IsMachineName(host.TrimEnd('.')));
        }

        /// <summary>A request without Origin comes from a client that is no browser page.</summary>
        public bool IsOriginAllowed(string origin)
        {
            if (string.IsNullOrEmpty(origin))
                return true;

            if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                return false;

            string host = uri.IdnHost.Trim('[', ']');
            if (IPAddress.TryParse(host, out var address))
                return IPAddress.IsLoopback(address) || (_allowNetwork() && IsPrivate(address));

            if (uri.Scheme == Uri.UriSchemeHttp && uri.IsDefaultPort
                && string.Equals(host, ObsLocalFileHost, StringComparison.OrdinalIgnoreCase))
                return true;

            return IsMachineName(host.TrimEnd('.'));
        }

        /// <summary>
        /// A website's image, script or link sends no Origin, but every current browser names the
        /// relation in Sec-Fetch-Site. Such a cross-site request counts only for a page this policy
        /// allows as Origin, named by its Referer.
        /// </summary>
        public bool IsBrowserRequestAllowed(string origin, string fetchSite, string referer)
        {
            if (!string.IsNullOrEmpty(origin))
                return IsOriginAllowed(origin);

            if (!string.Equals(fetchSite, "cross-site", StringComparison.OrdinalIgnoreCase))
                return true;

            return Uri.TryCreate(referer, UriKind.Absolute, out var page)
                && IsOriginAllowed(page.GetLeftPart(UriPartial.Authority));
        }

        private bool IsMachineName(string host)
        {
            if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
                return true;

            foreach (var name in _machineNames)
            {
                if (!string.IsNullOrEmpty(name) && string.Equals(host, name, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        private static string HostWithoutPort(string hostHeader)
        {
            if (string.IsNullOrWhiteSpace(hostHeader))
                return null;

            string host = hostHeader.Trim();
            if (host.StartsWith("["))
            {
                int end = host.IndexOf(']');
                return end > 1 ? host.Substring(1, end - 1) : null;
            }

            int colon = host.LastIndexOf(':');
            return colon >= 0 ? host.Substring(0, colon) : host;
        }

        private static bool IsPrivate(IPAddress address)
        {
            if (address.IsIPv4MappedToIPv6)
                address = address.MapToIPv4();

            if (address.AddressFamily == AddressFamily.InterNetworkV6)
                return address.IsIPv6LinkLocal || address.IsIPv6UniqueLocal || address.IsIPv6SiteLocal;

            byte[] bytes = address.GetAddressBytes();
            return bytes[0] == 10
                || (bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127)
                || (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
                || (bytes[0] == 192 && bytes[1] == 168)
                || (bytes[0] == 169 && bytes[1] == 254);
        }
    }
}
