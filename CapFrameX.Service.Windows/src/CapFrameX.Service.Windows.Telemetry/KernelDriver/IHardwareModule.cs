using System;

namespace CapFrameX.Service.Monitoring.KernelDriver;

internal interface IHardwareModule : IDisposable
{
    void Close();
}
