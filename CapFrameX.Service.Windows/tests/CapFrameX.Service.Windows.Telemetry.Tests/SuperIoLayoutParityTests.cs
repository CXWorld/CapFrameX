using CapFrameX.Service.Linux.Telemetry.Readers.Hwmon;
using CapFrameX.Service.Monitoring.Hardware.Motherboard.Lpc;
using CapFrameX.Service.Monitoring.KernelDriver;

namespace CapFrameX.Service.Monitoring.Tests;

/// <summary>
/// The board tables count a chip's temperatures as <see cref="Nct677X"/> reads them. The Linux service finds them by the kernel's labels and carries the order
/// in a list of its own, since it cannot use a class that opens ports: this is what keeps the two the same.
/// </summary>
public class SuperIoLayoutParityTests
{
    [Theory]
    [InlineData(nameof(Chip.NCT6771F))]
    [InlineData(nameof(Chip.NCT6776F))]
    [InlineData(nameof(Chip.NCT6779D))]
    [InlineData(nameof(Chip.NCT6791D))]
    [InlineData(nameof(Chip.NCT6792D))]
    [InlineData(nameof(Chip.NCT6793D))]
    [InlineData(nameof(Chip.NCT6795D))]
    [InlineData(nameof(Chip.NCT6796D))]
    [InlineData(nameof(Chip.NCT6797D))]
    [InlineData(nameof(Chip.NCT6798D))]
    [InlineData(nameof(Chip.NCT6799D))]
    [InlineData(nameof(Chip.NCT6701D))]
    [InlineData(nameof(Chip.NCT6796DS))]
    [InlineData(nameof(Chip.NCT5585D))]
    public void The_sources_of_the_temperatures_stand_in_the_same_order(string name)
    {
        var chip = Enum.Parse<Chip>(name);
        var original = new Nct677X(null, chip, 0, 0x290, new VendorOnly());
        var sources = SuperIoLayout.TemperatureSources(chip);

        Assert.Equal(original.Temperatures.Length, sources.Count);
        Assert.Equal(
            Enumerable.Range(0, sources.Count).Select(original.GetTemperatureSource),
            sources.Select(SuperIoLayout.Source));
    }

    /// <summary>The chip's vendor and nothing else, which is all the constructor asks for.</summary>
    private sealed class VendorOnly : ISuperIoRegister
    {
        public byte ReadRegister(ushort address) => address switch { 0x804F => 0x5C, 0x004F => 0xA3, _ => 0 };

        public bool TryReadRegister(ushort address, out byte value)
        {
            value = ReadRegister(address);

            return true;
        }

        public void WriteRegister(ushort address, byte value) => throw new InvalidOperationException("Nothing is written.");

        public byte ReadRegister(byte bank, byte register) => ReadRegister((ushort)((bank << 8) | register));

        public bool TryReadRegister(byte bank, byte register, out byte value) => TryReadRegister((ushort)((bank << 8) | register), out value);

        public void WriteRegister(byte bank, byte register, byte value) => throw new InvalidOperationException("Nothing is written.");

        public void Close()
        {
        }

        public void Dispose()
        {
        }
    }
}
