namespace CapFrameX.Service.Linux.Telemetry.Helper;

/// <summary>Where a field of a protocol structure lies, in bytes.</summary>
/// <param name="Offset">From the start of the structure.</param>
/// <param name="Size">Its width.</param>
internal readonly record struct HelperField(int Offset, int Size);

/// <summary>
/// Version 1 of the telemetry helper's protocol as the service needs it: its constants, and where
/// every field of the structures the service reads or writes lies.
/// </summary>
/// <remarks>
/// <para>
/// The one definition is <c>native/protocol/capframex_helper_protocol.h</c>. Every number is
/// written down here a second time, and <c>HelperProtocolLayoutTests</c> compares all of them with
/// <c>native/tests/helper-protocol-layout.txt</c>, the layout as the C compiler prints it, as
/// <c>LayerProtocolLayoutTests</c> does for the capture protocol. A nested class names its
/// structure in <c>Struct</c>, and each of its <see cref="HelperField"/> members is called like
/// the C field in Pascal case.
/// </para>
/// <para>
/// All integers are little-endian. Fields the header calls <c>reserved</c> have no member: they are
/// written as zero and never read.
/// </para>
/// </remarks>
internal static class HelperProtocol
{
    /// <summary><c>CFX_HELPER_PROTOCOL_VERSION</c>.</summary>
    public const uint Version = 1;

    /// <summary><c>CFX_HELPER_MAGIC</c>, "CFHP": the first field of a hello and of a catalogue.</summary>
    public const uint Magic = 0x50484643;

    /// <summary><c>CFX_HELPER_SOCKET_DIRECTORY</c>: below it a directory per user id.</summary>
    public const string SocketDirectory = "/run/capframex-telemetry-helper";

    /// <summary><c>CFX_HELPER_SOCKET_NAME</c>: the helper that reads perf counters.</summary>
    public const string SocketName = "helper.sock";

    /// <summary><c>CFX_HELPER_LOWLEVEL_SOCKET_NAME</c>: the helper that reads registers.</summary>
    public const string LowLevelSocketName = "lowlevel.sock";

    /// <summary><c>CFX_HELPER_MAX_MESSAGE</c>: the largest datagram either side sends.</summary>
    public const int MaxMessage = 16384;

    /// <summary><c>CFX_HELPER_MAX_CATALOG_PER_MESSAGE</c>.</summary>
    public const int MaxCatalogPerMessage = 64;

    /// <summary><c>CFX_HELPER_MAX_SUBSCRIBED</c>: the most ids of one subscription.</summary>
    public const int MaxSubscribed = 512;

    /// <summary><c>CFX_HELPER_MIN_INTERVAL_MS</c>: no client gets values more often.</summary>
    public const int MinIntervalMs = 100;

    /// <summary><c>CFX_HELPER_MAX_INTERVAL_MS</c>.</summary>
    public const int MaxIntervalMs = 60000;

    /// <summary><c>CFX_HELPER_REGISTER_INTERVAL_MS</c>: registers are read at most this often.</summary>
    public const int RegisterIntervalMs = 1000;

    /// <summary><c>CFX_HELPER_IDLE_EXIT_MS</c>: the helper leaves this long after its last client.</summary>
    public const int IdleExitMs = 10000;

    /// <summary><c>CFX_HELPER_ACCESS_PERF</c>, a bit of <c>cfx_helper_catalog.access</c>: stage 1.</summary>
    public const uint AccessPerf = 1;

    /// <summary><c>CFX_HELPER_ACCESS_REGISTERS</c>: stage 2.</summary>
    public const uint AccessRegisters = 2;

    /// <summary><c>cfx_helper_header</c>, which precedes every message.</summary>
    public static class Header
    {
        public const string Struct = "cfx_helper_header";
        public const int Size = 8;
        public static readonly HelperField Type = new(0, 4);
        public static readonly HelperField PayloadSize = new(4, 4);
    }

    /// <summary><c>cfx_helper_hello</c>, the first message of a client.</summary>
    public static class Hello
    {
        public const string Struct = "cfx_helper_hello";
        public const int Size = 8;
        public static readonly HelperField Magic = new(0, 4);
        public static readonly HelperField ProtocolVersion = new(4, 4);
    }

    /// <summary><c>cfx_helper_catalog</c>, which precedes the entries of a catalogue message.</summary>
    public static class Catalog
    {
        public const string Struct = "cfx_helper_catalog";
        public const int Size = 32;
        public static readonly HelperField Magic = new(0, 4);
        public static readonly HelperField ProtocolVersion = new(4, 4);
        public static readonly HelperField Accepted = new(8, 4);
        public static readonly HelperField Access = new(12, 4);
        public static readonly HelperField Total = new(16, 4);
        public static readonly HelperField First = new(20, 4);
        public static readonly HelperField Count = new(24, 4);
    }

    /// <summary><c>cfx_helper_value_info</c>, one value of the catalogue.</summary>
    public static class ValueInfo
    {
        public const string Struct = "cfx_helper_value_info";
        public const int Size = 128;
        public static readonly HelperField Id = new(0, 4);
        public static readonly HelperField Kind = new(4, 4);
        public static readonly HelperField Source = new(8, 4);
        public static readonly HelperField Package = new(12, 4);
        public static readonly HelperField Cpu = new(16, 4);
        public static readonly HelperField IntervalMs = new(20, 4);
        public static readonly HelperField Device = new(32, 32);
        public static readonly HelperField Name = new(64, 64);
    }

    /// <summary><c>cfx_helper_subscribe</c>, which precedes the ids of a subscription.</summary>
    public static class Subscribe
    {
        public const string Struct = "cfx_helper_subscribe";
        public const int Size = 8;
        public static readonly HelperField IntervalMs = new(0, 4);
        public static readonly HelperField Count = new(4, 4);
    }

    /// <summary><c>cfx_helper_values</c>, which precedes the readings of a values message.</summary>
    public static class Values
    {
        public const string Struct = "cfx_helper_values";
        public const int Size = 32;
        public static readonly HelperField TimeNs = new(0, 8);
        public static readonly HelperField IntervalNs = new(8, 8);
        public static readonly HelperField Sequence = new(16, 4);
        public static readonly HelperField Count = new(20, 4);
        public static readonly HelperField IntervalMs = new(24, 4);
    }

    /// <summary><c>cfx_helper_reading</c>, one value of a values message.</summary>
    public static class Reading
    {
        public const string Struct = "cfx_helper_reading";
        public const int Size = 16;
        public static readonly HelperField Value = new(0, 8);
        public static readonly HelperField Id = new(8, 4);
        public static readonly HelperField Status = new(12, 4);
    }
}

/// <summary>The messages of the protocol: <c>CFX_HELPER_MSG_*</c>.</summary>
internal enum HelperMessageType : uint
{
    Hello = 0x01,
    Subscribe = 0x02,
    Unsubscribe = 0x03,
    Catalog = 0x81,
    Values = 0x82,
}

/// <summary>What a value is, and the unit of its readings: <c>CFX_HELPER_KIND_*</c>.</summary>
internal enum HelperValueKind : uint
{
    /// <summary>0.01 W.</summary>
    Power = 1,

    /// <summary>0.1 % of the time.</summary>
    Share = 2,

    /// <summary>MHz.</summary>
    Frequency = 3,

    /// <summary>mV.</summary>
    Voltage = 4,

    /// <summary>1 while a condition held during the interval, else 0.</summary>
    Flag = 5,
}

/// <summary>Where a value comes from: <c>CFX_HELPER_SOURCE_*</c>.</summary>
internal enum HelperValueSource : uint
{
    Rapl = 1,
    I915 = 2,
    Xe = 3,
    Register = 4,
    Kernel = 5,
}

/// <summary>The status of one reading: <c>CFX_HELPER_VALUE_*</c>.</summary>
internal enum HelperReadingStatus : uint
{
    Ok = 0,

    /// <summary>The first interval of the subscription: nothing to average yet.</summary>
    Pending = 1,

    /// <summary>The counter or the register could not be opened or read.</summary>
    Unavailable = 2,
}
