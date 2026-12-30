using System;

namespace LibreHardwareMonitor.KernelDriver;

internal interface IHardwareModule : IDisposable
{
    void Close();
}
