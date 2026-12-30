namespace LibreHardwareMonitor.KernelDriver;

internal enum SuperIoRuntimeKind
{
    Unknown,
    IndexedIo,
    BankedIndexedIo,
    NuvotonEsio,
    DirectIo
}
