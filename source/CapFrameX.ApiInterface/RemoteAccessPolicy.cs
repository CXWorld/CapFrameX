using System;
using System.Net;
using System.Net.Sockets;

namespace CapFrameX.ApiInterface
{
    /// <summary>
    /// Decides which requests the embedded web server answers. It listens on every interface
    /// (<c>http://*</c>), so the caller's address, not the binding, keeps it local unless
    /// <c>WebserviceAllowRemoteAccess</c> is on. The Host header has to name this machine or an IP
    /// address, which stops DNS rebinding, and a browser's Origin has to be a local page, which stops
    /// websites in the user's browser.
    /// </summary>
    public sealed class RemoteAccessPolicy
    {
        private readonly bool _allowNetwork;
        private readonly string[] _machineNames;

        public RemoteAccessPolicy(bool allowNetwork, params string[] machineNames)
        {
            _allowNetwork = allowNetwork;
            _machineNames = machineNames ?? Array.Empty<string>();
        }

        public static RemoteAccessPolicy ForThisMachine(bool allowNetwork)
        {
            string machine = Environment.MachineName;
            string domain = null;
            try { domain = System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().DomainName; }
            catch (Exception) { }

            return string.IsNullOrEmpty(domain)
                ? new RemoteAccessPolicy(allowNetwork, machine, machine + ".local")
                : new RemoteAccessPolicy(allowNetwork, machine, machine + ".local", machine + "." + domain);
        }

        public bool IsCallerAllowed(IPAddress remoteAddress)
            => remoteAddress != null && (_allowNetwork || IPAddress.IsLoopback(remoteAddress));

        public bool IsHostAllowed(string hostHeader)
        {
            string host = HostWithoutPort(hostHeader);
            return host != null && (IPAddress.TryParse(host, out _) || IsMachineName(host));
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
                return IPAddress.IsLoopback(address) || (_allowNetwork && IsPrivate(address));

            return IsMachineName(host);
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
                || (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
                || (bytes[0] == 192 && bytes[1] == 168)
                || (bytes[0] == 169 && bytes[1] == 254);
        }
    }
}
