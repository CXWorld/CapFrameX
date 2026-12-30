using CapFrameX.Service.Monitoring.KernelDriver;

namespace CapFrameX.Service.Monitoring.PawnIo;

internal class LpcAcpiEc : ILpcAcpiEc
{
    private readonly PawnIo _pawnIO = PawnIo.LoadModuleFromResource(typeof(AmdFamily0F).Assembly, "CapFrameX.Service.Monitoring.Resources.PawnIO.LpcACPIEC.bin");

    // Execute returns zeros without an error when the driver is missing or refuses, and 0 °C looks like a reading.
    public bool TryReadPort(byte port, out byte value)
    {
        long[] result = new long[1];
        bool succeeded = _pawnIO.ExecuteHr("ioctl_pio_read", [port], 1, result, 1, out uint count) == 0 && count == 1;
        value = (byte)result[0];
        return succeeded;
    }

    public bool TryWritePort(byte port, byte value)
        => _pawnIO.IsLoaded && _pawnIO.ExecuteHr("ioctl_pio_write", [port, value], 2, [], 0, out _) == 0;

    public void Close() => _pawnIO.Close();

    public void Dispose() => Close();
}
