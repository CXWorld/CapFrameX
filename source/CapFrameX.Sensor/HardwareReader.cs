using LibreHardwareMonitor.Hardware;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;

namespace CapFrameX.Sensor
{
    /// <summary>
    /// Reads one device and adds its sensors to a list. A device that fails is left out, so the others keep
    /// their values, and is logged once: it is read several times per second.
    /// </summary>
    internal sealed class HardwareReader(ILogger logger)
    {
        private readonly HashSet<string> _failedDevices = [];

        /// <param name="keepFailed">Adds the sensors of a failed device too, for lists that need no values.</param>
        /// <returns>False if the device failed.</returns>
        public bool Read(IHardware hardware, bool update, List<ISensor> target, bool keepFailed = false)
        {
            bool succeeded = !update || TryUpdate(hardware);
            if (succeeded || keepFailed)
            {
                target.AddRange(hardware.Sensors);
                foreach (var sub in hardware.SubHardware)
                    target.AddRange(sub.Sensors);
            }

            return succeeded;
        }

        private bool TryUpdate(IHardware hardware)
        {
            try
            {
                hardware.Update();
                foreach (var sub in hardware.SubHardware)
                    sub.Update();

                return true;
            }
            catch (Exception ex)
            {
                if (_failedDevices.Add(hardware.Identifier.ToString()))
                    logger.LogWarning(ex, "Reading {hardware} failed. Until it succeeds, captures have no values of it and the overlay shows the last ones.", hardware.Name);

                return false;
            }
        }
    }
}
