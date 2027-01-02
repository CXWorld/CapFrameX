using System.Globalization;
using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Linux.Telemetry.FileSystem;

namespace CapFrameX.Service.Linux.Pmd;

/// <summary>The serial ports of this PC that are on USB, which is where the power measurement devices are.</summary>
/// <remarks>
/// <para>
/// The kernel lists dozens of ports nobody can connect to, and those of the mainboard; neither is ever a power measurement device. With them left out the only
/// port there is is the right one on most PCs, and the page chooses it by itself.
/// </para>
/// <para>
/// A port has the name udev gives it in <c>/dev/serial/by-id</c>: it says what is connected, and stays the same when the device is connected elsewhere, which
/// <c>ttyUSB0</c> does not. Two adapters of a kind without a serial number share that name, and udev gives it to one of them; the other one has the kernel's.
/// </para>
/// </remarks>
public sealed class LinuxSerialPorts
{
    private const string ById = "/dev/serial/by-id";
    private const string Terminals = "/sys/class/tty";

    private readonly ILinuxFileSystem _files;
    private readonly Func<string, int, int, Stream> _open;
    private readonly Func<string, uint?> _groupOf;
    private readonly string _user;

    /// <summary>Creates it; asks nothing.</summary>
    public LinuxSerialPorts()
        : this(new LinuxFileSystem(), SerialPort.Open, Libc.GroupOf, Environment.UserName)
    {
    }

    internal LinuxSerialPorts(ILinuxFileSystem files, Func<string, int, int, Stream> open, Func<string, uint?> groupOf, string user) =>
        (_files, _open, _groupOf, _user) = (files, open, groupOf, user);

    /// <summary>The names of those there are now.</summary>
    public IReadOnlyList<string> Names() => [.. Find().Select(port => port.Name)];

    /// <summary>The names of those with a number on USB.</summary>
    /// <param name="vendor">The number of the maker.</param>
    /// <param name="product">The number of the product.</param>
    public IReadOnlyList<string> Names(int vendor, int product) =>
        [.. Find().Where(port => port.Vendor == vendor && port.Product == product).Select(port => port.Name)];

    /// <summary>Opens one of them, and nothing else.</summary>
    /// <param name="name">One of <see cref="Names()"/>.</param>
    /// <param name="baudRate">Its speed.</param>
    /// <param name="gather">How many milliseconds a read collects what comes in; 0 to hand out everything at once.</param>
    /// <param name="ruled">Whether CapFrameX has a rule of udev for the device that is to be there (<c>packaging/pmd-access.sh</c>).</param>
    /// <exception cref="PowerMeterException">The user may not, and what he can do about it; or there is no such port.</exception>
    /// <exception cref="IOException">It does not open for another reason.</exception>
    public Stream Open(string name, int baudRate, int gather = 0, bool ruled = false)
    {
        var port = Find().FirstOrDefault(port => port.Name == name) ?? throw new PowerMeterException($"There is no serial port {name}.");

        try
        {
            return _open(port.File, baudRate, gather);
        }
        catch (UnauthorizedAccessException exception)
        {
            throw new PowerMeterException(Forbidden(port.File, ruled), exception);
        }
    }

    private string Forbidden(string file, bool ruled)
    {
        // Every distribution has such a group. Debian, Fedora and openSUSE call it dialout, Arch calls it uucp; root's is none to join.
        var group = _groupOf(file) is { } id and not 0 ? GroupName(id) : null;
        var join = group is null
            ? "Ask whoever administers this PC for access to it."
            : $"run \"sudo usermod -aG {group} {_user}\" in a terminal, then sign out and in again.";
        var rule = "Run \"sudo sh pmd-access.sh install\" once in the folder packaging of CapFrameX";

        return (ruled, group) switch
        {
            (true, null) => $"Linux does not let you use {file}. {rule}.",
            (true, _) => $"Linux does not let you use {file}. {rule}, or {join}",
            (false, null) => $"Linux does not let you use {file}. {join}",
            _ => $"Linux does not let you use {file}. To be allowed to, {join}",
        };
    }

    private string? GroupName(uint id) =>
        (_files.ReadTrimmed("/etc/group") ?? "")
            .Split('\n')
            .Select(line => line.Split(':'))
            .FirstOrDefault(parts => parts.Length > 2 && parts[2] == id.ToString(CultureInfo.InvariantCulture))?[0];

    private IEnumerable<Port> Find()
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var name in _files.ListDirectory(ById).Order(StringComparer.Ordinal))
        {
            names.TryAdd(_files.Canonicalize($"{ById}/{name}"), name);
        }

        // The screens of the console are most of what there is.
        return _files.ListDirectory(Terminals)
            .Where(name => !(name.StartsWith("tty", StringComparison.Ordinal) && name.Skip(3).All(char.IsAsciiDigit)))
            .OrderBy(name => name.Length)
            .ThenBy(name => name, StringComparer.Ordinal)
            .Select(name => (File: $"/dev/{name}", Usb: Usb($"{Terminals}/{name}/device")))
            .Where(port => port.Usb is not null && _files.Exists(port.File))
            .Select(port => new Port(names.GetValueOrDefault(port.File) ?? port.File["/dev/".Length..], port.File, port.Usb!.Value.Vendor, port.Usb.Value.Product));
    }

    /// <summary>The numbers of the USB device something belongs to; <c>null</c> where it belongs to none.</summary>
    private (int Vendor, int Product)? Usb(string device)
    {
        if (!_files.Exists(device))
        {
            return null;
        }

        // The port is part of an interface, and that one of the device, which alone has the numbers.
        for (var at = _files.Canonicalize(device); at.LastIndexOf('/') is > 0 and var slash; at = at[..slash])
        {
            if (Hexadecimal($"{at}/idVendor") is { } vendor && Hexadecimal($"{at}/idProduct") is { } product)
            {
                return (vendor, product);
            }
        }

        return null;
    }

    // Most of what is looked for is not there, and a file that is not there costs an exception to read.
    private int? Hexadecimal(string path) =>
        _files.Exists(path) && int.TryParse(_files.ReadTrimmed(path), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value) ? value : null;

    private sealed record Port(string Name, string File, int Vendor, int Product);
}
