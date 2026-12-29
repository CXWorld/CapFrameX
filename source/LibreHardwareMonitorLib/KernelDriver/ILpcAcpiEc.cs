namespace LibreHardwareMonitor.KernelDriver;

internal interface ILpcAcpiEc : IHardwareModule
{
    byte ReadPort(byte port);

    void WritePort(byte port, byte value);
}
