using CapFrameX.Contracts.Data;
using CapFrameX.Contracts.Sensor;
using Microsoft.Extensions.Logging;
using Mixaill.HwInfo.D3D;
using Mixaill.HwInfo.SetupApi;
using Mixaill.HwInfo.SetupApi.Defines;
using Mixaill.HwInfo.Vulkan;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using PhysicalDeviceType = Silk.NET.Vulkan.PhysicalDeviceType;

namespace CapFrameX.SystemInfo.NetStandard
{
    public class SystemInfo : ISystemInfo
    {
        private static readonly long ONE_GIB = 1073741824;

        private readonly ISensorService _sensorService;
        private readonly ILogger<SystemInfo> _logger;
        private readonly double _processorCount = Environment.ProcessorCount;

        /// <summary>
        /// Mainboard, BIOS, memory modules, core count and OS caption cannot change while the
        /// application runs, but they are asked for over and over - the info tab, the overlay's
        /// static rows, the custom hardware descriptions, every saved capture and the MCP tools.
        /// Collecting them costs a WMI round trip each, so the whole set is gathered once, with
        /// the independent providers queried concurrently.
        /// </summary>
        private readonly Lazy<StaticHardwareInfo> _staticHardwareInfo;

        private DateTime _lastTime;
        private TimeSpan _lastTotalProcessorTime;
        private DateTime _curTime;
        private TimeSpan _curTotalProcessorTime;
        private Process _cxProcess;

        // Each probe replaces its own list. After a failed probe the last good one stays.
        private List<GpuBarReading> _hardwareReadings;
        private List<GpuBarReading> _d3dReadings;
        private List<GpuBarReading> _vulkanReadings;
        private ResizableBarEvaluation _resizableBar = ResizableBarEvaluation.Unread;

        public EResizableBarStatus ResizableBarStatus => _resizableBar.Status;

        public ESystemInfoTertiaryStatus ResizableBarHardwareStatus => _resizableBar.HardwareStatus;

        public ESystemInfoTertiaryStatus ResizableBarD3DStatus => _resizableBar.D3DStatus;

        public ESystemInfoTertiaryStatus ResizableBarVulkanStatus => _resizableBar.VulkanStatus;

        public ESystemInfoTertiaryStatus GameModeStatus { get; private set; } = ESystemInfoTertiaryStatus.Error;

        public ESystemInfoTertiaryStatus HardwareAcceleratedGPUSchedulingStatus { get; private set; } = ESystemInfoTertiaryStatus.Error;

        public ESystemInfoTertiaryStatus SecureBootStatus { get; private set; } = ESystemInfoTertiaryStatus.Error;

        public ESystemInfoTertiaryStatus TestSigningStatus { get; private set; } = ESystemInfoTertiaryStatus.Error;

        public ESystemInfoTertiaryStatus VirtualizationBasedSecurityStatus { get; private set; } = ESystemInfoTertiaryStatus.Error;

        public ESystemInfoTertiaryStatus MemoryIntegrityStatus { get; private set; } = ESystemInfoTertiaryStatus.Error;

        public ulong PciBarSizeD3D => _resizableBar.D3DSize;

        public ulong PciBarSizeHardware => _resizableBar.HardwareSize;

        public ulong PciBarSizeVulkan => _resizableBar.VulkanSize;


        public SystemInfo(ISensorService sensorService,
                          ILogger<SystemInfo> logger)
        {
            _sensorService = sensorService;
            _logger = logger;

            _staticHardwareInfo = new Lazy<StaticHardwareInfo>(
                () => StaticHardwareInfo.Collect(_logger), LazyThreadSafetyMode.ExecutionAndPublication);

            _cxProcess = Process.GetProcessesByName("CapFrameX").FirstOrDefault();
            _lastTime = DateTime.UtcNow;
            _lastTotalProcessorTime = _cxProcess == null ? new TimeSpan() : _cxProcess.TotalProcessorTime;
        }

        #region System Info

        /// <summary>
        /// The probes address unrelated subsystems (setup API, D3D KMT, the Vulkan loader, the
        /// registry and the platform security state) and write disjoint members, so they run
        /// concurrently - creating the Vulkan instance alone costs more than the others together.
        /// </summary>
        public void SetSystemInfosStatus()
        {
            Task.WaitAll(
                Task.Run(() => SetSystemInfoSetupApi()),
                Task.Run(() => SetSystemInfoD3D()),
                Task.Run(() => SetSystemInfoVulkan()),
                Task.Run(() => SetSystemInfoRegistry()),
                Task.Run(() => SetSystemInfoPlatformSecurity()));

            // Only all probes together tell which of the GPUs are integrated.
            _resizableBar = ResizableBarEvaluation.Evaluate(_hardwareReadings, _d3dReadings, _vulkanReadings, GetSelectedGpu());
        }

        private SelectedGpu GetSelectedGpu()
        {
            // While the sensor service opens the hardware, a question would wait for its lock.
            return _sensorService?.SensorServiceCompletionSource?.Task.IsCompleted == true
                ? _sensorService.GetSelectedGpu() : null;
        }

        private void SetSystemInfoSetupApi()
        {
            //PCI Resizable BAR HW support
            try
            {
                using (var displayDevices = new DeviceInfoSet(DeviceClassGuid.Display, _logger))
                {
                    var readings = new List<GpuBarReading>();
                    foreach (var device in displayDevices.Devices.OfType<DeviceInfoPci>())
                    {
                        // A GPU that is switched off in the device manager has no memory assigned.
                        var memory = device.DeviceResourceMemory;
                        if (memory.Count == 0)
                            continue;

                        uint vendorId = 0, deviceId = 0;
                        _ = device.DeviceHardwareIds.Any(id => ResizableBarEvaluation.TryParsePciId(id, out vendorId, out deviceId));
                        readings.Add(new GpuBarReading
                        {
                            VendorId = vendorId,
                            DeviceId = deviceId,
                            Size = memory.Max(range => range.Size),
                            InUse = device.Pci_LargeMemory
                        });
                    }

                    _hardwareReadings = readings;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while getting Resizable Bar hardware status.");
            }
        }

        private void SetSystemInfoD3D()
        {
            try
            {
                var kmt = new Kmt(_logger);
                var adapters = kmt.GetAdapters();

                //Hardware-Accelerated GPU Scheduling
                if (adapters.Any(x => x.WddmCapabilities_27.HwSchEnabled))
                {
                    HardwareAcceleratedGPUSchedulingStatus = ESystemInfoTertiaryStatus.Enabled;
                }
                else if (adapters.Any(x => x.WddmCapabilities_27.HwSchSupported))
                {
                    HardwareAcceleratedGPUSchedulingStatus = ESystemInfoTertiaryStatus.Disabled;
                }

                //Host Visible Memory, without the software renderer and virtual displays
                _d3dReadings = adapters
                    .Where(x => !x.AdapterType.SoftwareDevice && !x.AdapterType.IndirectDisplayDevice)
                    .Select(x => new GpuBarReading
                    {
                        VendorId = x.DeviceIds.VendorID,
                        DeviceId = x.DeviceIds.DeviceID,
                        Size = x.HostVisibleMemory,
                        InUse = x.ResizableBarInUse,
                        // Not set says nothing: the flag comes from the driver.
                        IsIntegrated = x.AdapterType.HybridIntegrated ? true : (bool?)null
                    })
                    .ToList();

                adapters.ForEach(x => x.Dispose());
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while getting D3D KMT info");
            }
        }

        private void SetSystemInfoVulkan()
        {
            //PCI Resizable BAR SW support
            try
            {
                using (var vk = new Vulkan(_logger))
                {
                    _vulkanReadings = vk.GetPhysicalDevices()
                        .Where(x => x.DeviceType != PhysicalDeviceType.Cpu)
                        .Select(x => new GpuBarReading
                        {
                            VendorId = x.VendorId,
                            DeviceId = x.DeviceId,
                            Size = x.DeviceHostVisibleMemory,
                            InUse = x.DeviceResizableBarInUse,
                            IsIntegrated = x.DeviceType == PhysicalDeviceType.IntegratedGpu ? true
                                : x.DeviceType == PhysicalDeviceType.DiscreteGpu ? false : (bool?)null
                        })
                        .ToList();
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while getting Resizable Bar software status.");
            }
        }

        private void SetSystemInfoRegistry()
        {

            //Windows Game Mode
            try
            {
                const string gameBar = "SOFTWARE\\Microsoft\\GameBar";
                using (RegistryKey gameBarKey = Registry.CurrentUser.OpenSubKey(gameBar, true))
                {
                    var val = gameBarKey?.GetValue("AutoGameModeEnabled");
                    if (val != null)
                    {
                        bool valConverted = Convert.ToBoolean(val);
                        GameModeStatus = valConverted ? ESystemInfoTertiaryStatus.Enabled : ESystemInfoTertiaryStatus.Disabled;
                    }
                    else
                    {
                        // default enabled
                        GameModeStatus = ESystemInfoTertiaryStatus.Enabled;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while getting Windows Game Mode status.");
            }
        }

        /// <summary>
        /// Boot and code integrity state. It decides which kernel drivers load at all - a test-signed
        /// PawnIO build stops loading the moment Secure Boot is turned on - and VBS and memory
        /// integrity cost measurable performance, so runs are only comparable with the same state.
        /// </summary>
        private void SetSystemInfoPlatformSecurity()
        {
            try
            {
                using (RegistryKey stateKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State"))
                {
                    // The key only exists on UEFI systems; a legacy BIOS boot has no Secure Boot.
                    var val = stateKey?.GetValue("UEFISecureBootEnabled");
                    SecureBootStatus = val != null && Convert.ToInt32(val) != 0
                        ? ESystemInfoTertiaryStatus.Enabled : ESystemInfoTertiaryStatus.Disabled;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while getting Secure Boot status.");
            }

            try
            {
                // What the running kernel enforces, not what the boot configuration asks for: with
                // Secure Boot on, a "testsigning" BCD option is ignored.
                var info = new SystemCodeIntegrityInformation { Length = (uint)Marshal.SizeOf<SystemCodeIntegrityInformation>() };
                int status = NtQuerySystemInformation(SYSTEM_CODEINTEGRITY_INFORMATION_CLASS, ref info, info.Length, out _);
                if (status == 0)
                {
                    TestSigningStatus = (info.CodeIntegrityOptions & CODEINTEGRITY_OPTION_TESTSIGN) != 0
                        ? ESystemInfoTertiaryStatus.Enabled : ESystemInfoTertiaryStatus.Disabled;
                    MemoryIntegrityStatus = (info.CodeIntegrityOptions & CODEINTEGRITY_OPTION_HVCI_KMCI_ENABLED) != 0
                        ? ESystemInfoTertiaryStatus.Enabled : ESystemInfoTertiaryStatus.Disabled;
                }
                else
                {
                    _logger.LogWarning("Querying the code integrity options failed with NTSTATUS 0x{status:X8}.", status);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while getting code integrity status.");
            }

            try
            {
                using (var searcher = new ManagementObjectSearcher(@"root\Microsoft\Windows\DeviceGuard",
                    "SELECT VirtualizationBasedSecurityStatus FROM Win32_DeviceGuard"))
                using (var results = searcher.Get())
                {
                    foreach (ManagementBaseObject result in results)
                    {
                        using (result)
                        {
                            // 0 = off, 1 = configured but not running, 2 = running.
                            var val = result["VirtualizationBasedSecurityStatus"];
                            VirtualizationBasedSecurityStatus = val != null && Convert.ToInt32(val) == 2
                                ? ESystemInfoTertiaryStatus.Enabled : ESystemInfoTertiaryStatus.Disabled;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while getting virtualization-based security status.");
            }
        }

        #endregion

        private const int SYSTEM_CODEINTEGRITY_INFORMATION_CLASS = 103;
        private const uint CODEINTEGRITY_OPTION_TESTSIGN = 0x02;
        private const uint CODEINTEGRITY_OPTION_HVCI_KMCI_ENABLED = 0x400;

        [StructLayout(LayoutKind.Sequential)]
        private struct SystemCodeIntegrityInformation
        {
            public uint Length;
            public uint CodeIntegrityOptions;
        }

        [DllImport("ntdll.dll")]
        private static extern int NtQuerySystemInformation(int systemInformationClass,
            ref SystemCodeIntegrityInformation systemInformation, uint systemInformationLength, out uint returnLength);

        /// <summary>
        /// The computer name, i.e. what Windows shows as "Device name" in Settings → System → About.
        /// </summary>
        public string GetDeviceName()
        {
            try
            {
                return Environment.MachineName;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while getting device name.");
                return string.Empty;
            }
        }

        public string GetProcessorName() => _sensorService.GetCpuName();

        public string GetGraphicCardName()
        {
            var name = _sensorService.GetGpuName();
            return name == "Unknown" ?
                GetGraphicsCardNameFromWMI() : name;
        }

        public string GetOSVersion() => _staticHardwareInfo.Value.OsVersion;

        public string GetMotherboardName() => _staticHardwareInfo.Value.MainboardName;

        public string GetMotherboardManufacturerBrand() => _staticHardwareInfo.Value.MainboardBrand;

        public string GetBiosVersion() => _staticHardwareInfo.Value.BiosVersion;

        public string GetSystemRAMManufacturer()
        {
            var info = _staticHardwareInfo.Value;
            return ManufacturerBrandResolver.ResolveMemoryManufacturer(_sensorService.GetMemoryManufacturers(),
                info.RamManufacturer, info.RamModuleCount);
        }

        public string GetProcessorCoreCountInfo() => _staticHardwareInfo.Value.ProcessorCoreCountInfo;

        public string GetSystemRAMInfoName() => _staticHardwareInfo.Value.RamName;

        private static string GetGraphicsCardNameFromWMI()
        {
            string propertyDataValue = string.Empty;

            try
            {
                using (var searcher = new ManagementObjectSearcher("select DeviceName from Win32_DisplayConfiguration"))
                {
                    foreach (ManagementBaseObject managementBaseObject in searcher.Get())
                    {
                        propertyDataValue = managementBaseObject["DeviceName"] as string;
                    }
                }
            }
            catch { propertyDataValue = string.Empty; }

            //DeviceName
            return propertyDataValue;
        }

        /// <summary>
        /// One-shot snapshot of the hardware identification WMI can report. Each provider is
        /// queried exactly once and only for the columns actually used - <c>select *</c>
        /// materializes every property of the class, which is what made the operating system
        /// query an order of magnitude more expensive than the rest together.
        /// </summary>
        private sealed class StaticHardwareInfo
        {
            public string OsVersion { get; private set; } = string.Empty;

            public string MainboardName { get; private set; } = string.Empty;

            public string MainboardBrand { get; private set; } = string.Empty;

            public string BiosVersion { get; private set; } = string.Empty;

            public string RamName { get; private set; } = string.Empty;

            public string RamManufacturer { get; private set; } = string.Empty;

            public int RamModuleCount { get; private set; }

            public string ProcessorCoreCountInfo { get; private set; } = string.Empty;

            public static StaticHardwareInfo Collect(ILogger logger)
            {
                var info = new StaticHardwareInfo();

                // The WMI round trip dominates every one of these, and the providers are
                // unrelated, so the four queries overlap instead of adding up. The caller takes
                // one share itself: it would otherwise sit blocked while occupying a pool thread,
                // which on a low core count is exactly the thread the others are waiting for.
                try
                {
                    var mainboard = Task.Run(() => info.ReadMainboardAndBios(logger));
                    var memory = Task.Run(() => info.ReadMemory(logger));
                    var processor = Task.Run(() => info.ReadProcessor(logger));

                    info.ReadOperatingSystem(logger);

                    Task.WaitAll(mainboard, memory, processor);
                }
                catch (Exception ex)
                {
                    // The readers handle their own failures, so reaching here means WMI itself is
                    // unusable. The snapshot is cached for the process lifetime, so it must be
                    // returned half-filled rather than rethrown on every later call.
                    logger?.LogError(ex, "Error while collecting static hardware information.");
                }

                return info;
            }

            private void ReadOperatingSystem(ILogger logger)
            {
                string caption = string.Empty;
                string buildNumber = string.Empty;

                try
                {
                    using (var searcher = new ManagementObjectSearcher(
                        "select Caption, BuildNumber from Win32_OperatingSystem"))
                    {
                        foreach (ManagementBaseObject managementBaseObject in searcher.Get())
                        {
                            caption = managementBaseObject["Caption"] as string;
                            buildNumber = managementBaseObject["BuildNumber"] as string;
                        }
                    }
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Error while getting OS version.");
                    caption = "Windows OS";
                }

                OsVersion = $"{caption} Build {buildNumber}";
            }

            private void ReadMainboardAndBios(ILogger logger)
            {
                string manufacturer = string.Empty;
                string product = string.Empty;

                try
                {
                    using (var searcher = new ManagementObjectSearcher(
                        "select Manufacturer, Product from Win32_BaseBoard"))
                    {
                        foreach (ManagementBaseObject managementBaseObject in searcher.Get())
                        {
                            manufacturer = managementBaseObject["Manufacturer"] as string;
                            product = managementBaseObject["Product"] as string;

                            if (MainboardBrand.Length == 0)
                                MainboardBrand = ManufacturerBrandResolver.ToBrand(manufacturer);
                        }
                    }
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Error while getting mainboard information.");
                    manufacturer = string.Empty;
                    product = string.Empty;
                }

                //Manufacturer + Product, shortened to the brand people actually use
                MainboardName = MainboardNameShortener.Shorten(manufacturer, product);

                // Same firmware table behind it, so it shares the mainboard's query slot.
                try
                {
                    using (var searcher = new ManagementObjectSearcher(
                        "select SMBIOSBIOSVersion from Win32_BIOS"))
                    {
                        foreach (ManagementBaseObject managementBaseObject in searcher.Get())
                        {
                            var version = managementBaseObject["SMBIOSBIOSVersion"] as string;

                            if (!string.IsNullOrWhiteSpace(version))
                            {
                                BiosVersion = version.Trim();
                                break;
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Error while getting BIOS version.");
                }
            }

            private void ReadMemory(ILogger logger)
            {
                var moduleSetting = new Dictionary<long, int>();
                var wmiModules = new List<(string Manufacturer, string PartNumber)>();
                string speed = "unknown";

                try
                {
                    using (var searcher = new ManagementObjectSearcher(
                        "select Capacity, ConfiguredClockSpeed, Manufacturer, PartNumber from Win32_PhysicalMemory"))
                    {
                        foreach (ManagementBaseObject managementBaseObject in searcher.Get())
                        {
                            RamModuleCount++;
                            var configuredClockSpeed = managementBaseObject["ConfiguredClockSpeed"];
                            if (configuredClockSpeed != null)
                                speed = configuredClockSpeed.ToString();

                            var capacity = managementBaseObject["Capacity"];
                            if (capacity != null)
                            {
                                var currentCapacity = Convert.ToInt64(capacity);
                                if (moduleSetting.ContainsKey(currentCapacity))
                                    moduleSetting[currentCapacity]++;
                                else
                                    moduleSetting.Add(currentCapacity, 1);
                            }

                            wmiModules.Add((managementBaseObject["Manufacturer"] as string,
                                managementBaseObject["PartNumber"] as string));
                        }
                    }
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Error while getting memory information.");
                    speed = "unknown";
                    RamModuleCount = 0;
                    moduleSetting.Clear();
                    moduleSetting.Add(0, 1);
                }

                RamManufacturer = string.Join(" / ", ReadMemoryBrands(logger, wmiModules));

                if (!moduleSetting.Any())
                    moduleSetting.Add(0, 0);

                //RAM size + data rate
                // example: 48GB (4x4GB+4x8GB)
                var infoString = string.Empty;
                long wholeCapacity = 0;

                foreach (var item in moduleSetting)
                {
                    wholeCapacity += item.Value * item.Key;
                    infoString += $"{item.Value}x{item.Key / ONE_GIB}GB+";
                }

                RamName = $"{wholeCapacity / ONE_GIB}GB ({infoString.Remove(infoString.Length - 1)}) {speed}MT/s";
            }

            // The raw SMBIOS records describe the same modules as Win32_PhysicalMemory, plus the
            // module manufacturer ID copied from SPD. WMI only stands in when they cannot be read.
            private static List<string> ReadMemoryBrands(ILogger logger,
                List<(string Manufacturer, string PartNumber)> wmiModules)
            {
                var devices = ReadSmbiosMemoryDevices(logger);
                var brands = devices.Count > 0
                    ? devices.Select(device => ManufacturerBrandResolver.ToMemoryBrand(
                        device.ModuleManufacturerId, device.Manufacturer, device.PartNumber))
                    : wmiModules.Select(module => ManufacturerBrandResolver.ToMemoryBrand(
                        module.Manufacturer, module.PartNumber));

                return brands.Where(brand => brand.Length > 0).Distinct().ToList();
            }

            private static IReadOnlyList<SmbiosMemoryDevice> ReadSmbiosMemoryDevices(ILogger logger)
            {
                try
                {
                    using (var searcher = new ManagementObjectSearcher(
                        @"root\WMI", "select SMBiosData from MSSmBios_RawSMBiosTables"))
                    {
                        foreach (ManagementBaseObject table in searcher.Get())
                            return SmbiosMemoryDevice.Parse(table["SMBiosData"] as byte[]);
                    }
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Error while reading the SMBIOS memory devices, falling back to WMI.");
                }

                return Array.Empty<SmbiosMemoryDevice>();
            }

            private void ReadProcessor(ILogger logger)
            {
                try
                {
                    uint cores = 0;
                    uint threads = 0;

                    using (var searcher = new ManagementObjectSearcher(
                        "select NumberOfCores, NumberOfLogicalProcessors from Win32_Processor"))
                    {
                        foreach (ManagementBaseObject managementBaseObject in searcher.Get())
                        {
                            cores += Convert.ToUInt32(managementBaseObject["NumberOfCores"]);
                            threads += Convert.ToUInt32(managementBaseObject["NumberOfLogicalProcessors"]);
                        }
                    }

                    if (cores > 0 && threads > 0)
                        ProcessorCoreCountInfo = $"{cores} Cores / {threads} Threads";
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Error while getting processor core count.");
                }
            }
        }

        public double GetCapFrameXAppCpuUsage()
        {
            double cpuUsage = 0;

            if (_cxProcess != null)
            {
                _curTime = DateTime.UtcNow;

                try
                {
                    _curTotalProcessorTime = _cxProcess.TotalProcessorTime;
                }
                catch { }

                cpuUsage = (_curTotalProcessorTime.TotalMilliseconds - _lastTotalProcessorTime.TotalMilliseconds)
                    / _curTime.Subtract(_lastTime).TotalMilliseconds / _processorCount;

                _lastTime = _curTime;
                _lastTotalProcessorTime = _curTotalProcessorTime;
            }

            return cpuUsage * 100d;
        }
    }
}
