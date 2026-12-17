using System.Globalization;
using System.Runtime.InteropServices;

namespace CapFrameX.Service.Linux.Telemetry.Helper;

/// <summary>Where the telemetry helpers of a user listen.</summary>
/// <remarks>
/// One directory per user id below <see cref="HelperProtocol.SocketDirectory"/>, which systemd
/// creates when it sets up the user's socket units: <c>/run/capframex-telemetry-helper/1000/helper.sock</c>.
/// The id is the service's own, the effective one of its process: the socket belongs to that user.
/// </remarks>
internal static partial class HelperSocketPath
{
    /// <summary>The socket of a user's helper.</summary>
    public static string For(uint uid, string socketName = HelperProtocol.SocketName) =>
        $"{HelperProtocol.SocketDirectory}/{uid.ToString(CultureInfo.InvariantCulture)}/{socketName}";

    /// <summary>The socket of the helper of the user this process runs as.</summary>
    public static string ForCurrentUser(string socketName = HelperProtocol.SocketName) => For(EffectiveUserId(), socketName);

    [LibraryImport("libc", EntryPoint = "geteuid")]
    private static partial uint EffectiveUserId();
}
