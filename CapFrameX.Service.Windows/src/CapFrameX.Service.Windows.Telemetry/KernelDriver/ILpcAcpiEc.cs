namespace CapFrameX.Service.Monitoring.KernelDriver;

internal interface ILpcAcpiEc : IHardwareModule
{
    bool TryReadPort(byte port, out byte value);

    bool TryWritePort(byte port, byte value);
}
