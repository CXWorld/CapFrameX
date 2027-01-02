using CapFrameX.Service.Core.Platform;
using CapFrameX.Service.Linux.Pmd;
using CapFrameX.Service.Linux.Tests.Telemetry;
using CapFrameX.Service.Pmd;

namespace CapFrameX.Service.Linux.Tests.Pmd;

/// <summary>Which serial ports there are, what they are called, and what is said when the user may not open one.</summary>
public sealed class LinuxSerialPortsTests
{
    private const string Hub = "/sys/devices/pci0000:00/0000:00:14.0/usb1";

    private readonly InMemoryLinuxFileSystem _files = new();
    private readonly List<(string File, int BaudRate, int Gather)> _opened = [];
    private uint? _group = 20;
    private Exception? _error;

    public LinuxSerialPortsTests()
    {
        // What every PC has: screens of the console, and ports of a mainboard that may or may not be there.
        _files.Write("/sys/class/tty/tty0/active", "tty2\n");
        _files.Write("/sys/class/tty/tty63/uevent", "");
        _files.Write("/sys/class/tty/ptmx/uevent", "");
        _files.Write("/sys/devices/platform/serial8250/serial8250:0/serial8250:0.0/uevent", "");
        _files.Write("/sys/devices/platform/serial8250/serial8250:0/serial8250:0.0/tty/ttyS0/type", "0\n");
        _files.Link("/sys/devices/platform/serial8250/serial8250:0/serial8250:0.0/tty/ttyS0/device", "../../../serial8250:0.0");
        _files.Link("/sys/class/tty/ttyS0", "../../devices/platform/serial8250/serial8250:0/serial8250:0.0/tty/ttyS0");
        _files.Write("/dev/ttyS0", "");
        _files.Write("/etc/group", "root:x:0:\ntty:x:5:\ndialout:x:20:\nuucp:x:10:\nada:x:1000:\n");
    }

    private LinuxSerialPorts Ports() => new(_files, Open, _ => _group, "ada");

    private Stream Open(string file, int baudRate, int gather)
    {
        _opened.Add((file, baudRate, gather));

        return _error is null ? new MemoryStream() : throw _error;
    }

    /// <summary>Connects an adapter whose driver has a port of its own below the interface, as all for USB serial adapters have.</summary>
    private void ConnectAdapter(string name, string at, string vendor, string product, string? byId = null)
    {
        _files.Write($"{Hub}/{at}/idVendor", vendor + "\n");
        _files.Write($"{Hub}/{at}/idProduct", product + "\n");
        _files.Write($"{Hub}/{at}/{at}:1.0/{name}/tty/{name}/uevent", "");
        _files.Link($"{Hub}/{at}/{at}:1.0/{name}/tty/{name}/device", $"../../../{name}");
        _files.Link($"/sys/class/tty/{name}", $"../../{Hub["/sys/".Length..]}/{at}/{at}:1.0/{name}/tty/{name}");
        Appear(name, byId);
    }

    /// <summary>Connects something that is a serial port by itself (CDC ACM), as a BENCHLAB is.</summary>
    private void ConnectModem(string name, string at, string vendor, string product, string? byId = null)
    {
        _files.Write($"{Hub}/{at}/idVendor", vendor + "\n");
        _files.Write($"{Hub}/{at}/idProduct", product + "\n");
        _files.Write($"{Hub}/{at}/{at}:1.0/tty/{name}/uevent", "");
        _files.Link($"{Hub}/{at}/{at}:1.0/tty/{name}/device", $"../../../{at}:1.0");
        _files.Link($"/sys/class/tty/{name}", $"../../{Hub["/sys/".Length..]}/{at}/{at}:1.0/tty/{name}");
        Appear(name, byId);
    }

    private void Appear(string name, string? byId)
    {
        _files.Write($"/dev/{name}", "");

        if (byId is not null)
        {
            _files.Link($"/dev/serial/by-id/{byId}", $"../../{name}");
        }
    }

    [Fact]
    public void A_PC_without_an_adapter_has_none()
    {
        Assert.Empty(Ports().Names());
        Assert.Empty(new LinuxSerialPorts(new InMemoryLinuxFileSystem(), Open, _ => null, "ada").Names());
    }

    [Fact]
    public void A_port_is_called_by_what_is_connected_to_it()
    {
        ConnectAdapter("ttyUSB10", "1-4", "1a86", "7523");
        ConnectAdapter("ttyUSB0", "1-3", "0403", "6001", "usb-FTDI_FT232R_USB_UART_A50285BI-if00-port0");
        ConnectAdapter("ttyUSB2", "1-5.2", "10c4", "ea60", "usb-Silicon_Labs_CP2102N_USB_to_UART_Bridge_Controller_0a1b2c3d4e5f60718293a4b5c6d7e8f9-if00-port0");
        ConnectModem("ttyACM0", "1-2", "0483", "5740", "usb-STMicroelectronics_BENCHLAB_Virtual_COM_Port_207C39A25331-if00");

        Assert.Equal(
            [
                "usb-STMicroelectronics_BENCHLAB_Virtual_COM_Port_207C39A25331-if00",
                "usb-FTDI_FT232R_USB_UART_A50285BI-if00-port0",
                "usb-Silicon_Labs_CP2102N_USB_to_UART_Bridge_Controller_0a1b2c3d4e5f60718293a4b5c6d7e8f9-if00-port0",
                "ttyUSB10",
            ],
            Ports().Names());
        Assert.Equal(["usb-STMicroelectronics_BENCHLAB_Virtual_COM_Port_207C39A25331-if00"], Ports().Names(BenchlabSerialMeter.UsbVendor, BenchlabSerialMeter.UsbProduct));
    }

    [Fact]
    public void One_that_was_pulled_out_is_gone_and_a_link_that_stayed_is_none()
    {
        ConnectAdapter("ttyUSB0", "1-3", "0403", "6001", "usb-FTDI-if00-port0");
        var ports = Ports();
        Assert.Single(ports.Names());

        _files.Delete("/dev/ttyUSB0");

        Assert.Empty(ports.Names());
        Assert.Equal("There is no serial port usb-FTDI-if00-port0.", Assert.Throws<PowerMeterException>(() => ports.Open("usb-FTDI-if00-port0", 921600)).Message);
    }

    [Fact]
    public void Only_a_port_that_is_listed_is_opened()
    {
        ConnectAdapter("ttyUSB0", "1-3", "0403", "6001", "usb-FTDI-if00-port0");
        var ports = Ports();

        ports.Open("usb-FTDI-if00-port0", 921600, gather: 10).Dispose();
        Assert.Equal([("/dev/ttyUSB0", 921600, 10)], _opened);

        foreach (var name in new[] { "ttyUSB0", "/dev/ttyUSB0", "ttyS0", "../sda", "/etc/passwd", "" })
        {
            Assert.Throws<PowerMeterException>(() => ports.Open(name, 921600));
        }

        Assert.Single(_opened);
    }

    [Theory]
    [InlineData(20u, false, "Linux does not let you use /dev/ttyACM0. To be allowed to, run \"sudo usermod -aG dialout ada\" in a terminal, then sign out and in again.")]
    [InlineData(10u, false, "Linux does not let you use /dev/ttyACM0. To be allowed to, run \"sudo usermod -aG uucp ada\" in a terminal, then sign out and in again.")]
    [InlineData(0u, false, "Linux does not let you use /dev/ttyACM0. Ask whoever administers this PC for access to it.")]
    [InlineData(77u, false, "Linux does not let you use /dev/ttyACM0. Ask whoever administers this PC for access to it.")]
    [InlineData(null, false, "Linux does not let you use /dev/ttyACM0. Ask whoever administers this PC for access to it.")]
    [InlineData(20u, true, "Linux does not let you use /dev/ttyACM0. Run \"sudo sh pmd-access.sh install\" once in the folder packaging of CapFrameX, or run \"sudo usermod -aG dialout ada\" in a terminal, then sign out and in again.")]
    [InlineData(0u, true, "Linux does not let you use /dev/ttyACM0. Run \"sudo sh pmd-access.sh install\" once in the folder packaging of CapFrameX.")]
    public void Who_may_not_is_told_what_to_do(uint? group, bool ruled, string said)
    {
        ConnectModem("ttyACM0", "1-2", "0483", "5740");
        (_group, _error) = (group, new UnauthorizedAccessException("Permission denied"));

        Assert.Equal(said, Assert.Throws<PowerMeterException>(() => Ports().Open("ttyACM0", 115200, ruled: ruled)).Message);
    }

    [Fact]
    public async Task Both_devices_pass_it_on()
    {
        ConnectModem("ttyACM0", "1-2", "0483", "5740");
        _error = new UnauthorizedAccessException("Permission denied");
        var ports = Ports();
        IPowerMeter powenetics = new PoweneticsMeter(port => ports.Open(port, PoweneticsMeter.BaudRate), ports.Names);
        IPowerMeter benchlab = new BenchlabSerialMeter(
            () => ports.Names(BenchlabSerialMeter.UsbVendor, BenchlabSerialMeter.UsbProduct), port => ports.Open(port, BenchlabSerialMeter.BaudRate, ruled: true));

        foreach (var meter in new[] { powenetics, benchlab })
        {
            var refused = await Assert.ThrowsAsync<PowerMeterException>(() => meter.StartAsync(new PowerMeterOptions("ttyACM0", 100), _ => { }, _ => { }));
            Assert.StartsWith("Linux does not let you use /dev/ttyACM0.", refused.Message);
        }

        // Another program has it.
        _error = new IOException("Device or resource busy");
        var busy = await Assert.ThrowsAsync<PowerMeterException>(() => benchlab.StartAsync(new PowerMeterOptions(null, 100), _ => { }, _ => { }));
        Assert.Equal("ttyACM0 could not be opened. Does another program use it?", busy.Message);
    }
}
