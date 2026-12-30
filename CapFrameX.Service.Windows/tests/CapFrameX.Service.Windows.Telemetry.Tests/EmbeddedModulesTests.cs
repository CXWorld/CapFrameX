using System.Security.Cryptography;
using CapFrameX.Service.Monitoring.PawnIo.Memory;

namespace CapFrameX.Service.Monitoring.Tests;

/// <summary>
/// The PawnIO modules the memory and the mainboard are read through. The project file lists them by hand, and a module it
/// leaves out is no error: the sensors are missing then.
/// </summary>
public class EmbeddedModulesTests
{
    [Theory]
    [InlineData("SmbusI801.bin")]
    [InlineData("SmbusI801Unlock.bin")]
    [InlineData("SmbusPIIX4.bin")]
    [InlineData("SmbusNCT6793.bin")]
    [InlineData("SmbusIntelSkylakeIMC.bin")]
    [InlineData("LpcIO.bin")]
    [InlineData("LpcACPIEC.bin")]
    [InlineData("LpcCrOSEC.bin")]
    [InlineData("IntelPCHThermal.bin")]
    public void Every_module_is_embedded(string fileName)
    {
        Assert.NotEmpty(Read(fileName));
    }

    [Fact]
    public void The_module_that_frees_a_locked_bus_is_the_old_one()
    {
        // Newer releases no longer free it, so an update of the modules must not replace it.
        Assert.Equal("C561FD4A2669EC4E52676FDC6905F54EDF70C7308EFC93B4126AD644AC00A319", Convert.ToHexString(SHA256.HashData(Read("SmbusI801Unlock.bin"))));
    }

    private static byte[] Read(string fileName)
    {
        using Stream? stream = typeof(PawnIoMemoryModuleSet).Assembly.GetManifestResourceStream($"CapFrameX.Service.Monitoring.Resources.PawnIO.{fileName}");
        Assert.NotNull(stream);

        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }
}
