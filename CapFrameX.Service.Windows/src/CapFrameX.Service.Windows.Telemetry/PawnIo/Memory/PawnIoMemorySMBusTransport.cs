// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using System.Text;
using BlackSharp.Driver.Models;
using BlackSharp.Driver.Synchronization;
using BlackSharp.Hardware.Memory.Access;
using BlackSharp.Hardware.Memory.Enums;
using BlackSharp.Hardware.Memory.Models;

namespace CapFrameX.Service.Monitoring.PawnIo.Memory;

/// <summary>
/// Adapts the PawnIO SMBus modules to BlackSharp.Hardware.Memory's driver-neutral transport, so the
/// library never opens its own kernel driver. Every transfer is an <c>ioctl_smbus_xfer</c> of the
/// module; callers hold <see cref="AcquireExclusiveAccess"/> (the system-wide SMBus mutex) around it.
/// Adapted from CapFrameX.Service.Monitoring's KernelDriver/PawnIo/Memory.
/// </summary>
/// <remarks>
/// The receive byte (<see cref="IMemorySMBusReceiveByteTransport"/>) is what lets the library find DDR4
/// modules whose EEPROMs were left on SPD page 1: it reads the page from the Read Page Address (0x36, no
/// acknowledgement on page 1) and selects page 0 again. Every full SPD read ends on page 1, so without it
/// only the first discovery after a power cycle found DDR4 modules.
/// </remarks>
internal sealed class PawnIoMemorySMBusTransport : IMemorySMBusTransport, IMemorySMBusReceiveByteTransport
{
    private const int ReadDirection = 1;
    private const int WriteDirection = 0;
    private const int ByteProtocol = 1;
    private const int ByteDataProtocol = 2;
    private const int WordDataProtocol = 3;
    private const int ProcessCallProtocol = 4;
    private const int BlockDataProtocol = 5;
    private const int I2CBlockDataProtocol = 8;
    private const int MaximumBlockLength = 32;

    private readonly IReadOnlyList<PawnIoController> _controllers;
    private readonly IReadOnlyList<MemorySMBusController> _controllerDescriptions;

    public PawnIoMemorySMBusTransport(IReadOnlyList<PawnIoMemoryModule> modules)
    {
        var controllers = new List<PawnIoController>();
        var descriptions = new List<MemorySMBusController>();

        foreach (PawnIoMemoryModule module in modules ?? [])
        {
            if (!TryIdentify(module, out string name, out ushort baseAddress, out ushort vendorId, out ushort deviceId))
                continue;

            int controllerCount = module.Kind == PawnIoMemoryModuleKind.IntelSkylakeImc ? 2 : 1;

            for (int moduleIndex = 0; moduleIndex < controllerCount; ++moduleIndex)
            {
                uint index = (uint)controllers.Count;
                bool hasWriteProtection = module.Kind == PawnIoMemoryModuleKind.IntelI801 && ReadWriteProtection(module);

                controllers.Add(new PawnIoController(module, moduleIndex));

                descriptions.Add(new MemorySMBusController
                {
                    Index = index,
                    Type = ToControllerType(module.Kind),
                    Name = module.Kind == PawnIoMemoryModuleKind.IntelSkylakeImc
                        ? $"{name} #{moduleIndex}"
                        : module.Piix4Port is int port ? $"{name} port {port}" : name,
                    VendorID = vendorId,
                    DeviceID = deviceId,
                    IsEnabled = true,
                    HasSPDWriteProtection = hasWriteProtection,
                    SMBusBaseAddress = baseAddress,
                    MaximumTransferLength = GetMaximumTransferLength(module.Kind)
                });
            }
        }

        _controllers = controllers.AsReadOnly();
        _controllerDescriptions = descriptions.AsReadOnly();
    }

    /// <summary>
    /// The controllers the modules identified, in the order the library numbers them.
    /// </summary>
    public IReadOnlyList<MemorySMBusController> Controllers => _controllerDescriptions;

    public IDisposable AcquireExclusiveAccess() => DriverHardwareAccessMutexes.AcquireSMBusAccess();

    public bool TryGetSMBusControllers(out IReadOnlyList<MemorySMBusController> controllers, out DriverIoctlFailure? failure)
    {
        controllers = _controllerDescriptions;
        failure = null;

        return true;
    }

    public bool TryRead(
        uint controllerIndex,
        ushort address,
        ushort command,
        ushort length,
        MemorySMBusTransferFlags flags,
        out byte[] data,
        out MemoryAccessError error)
    {
        data = [];

        if (!TryGetController(controllerIndex, out PawnIoController controller) ||
            address > 0x7F || command > 0xFF || length == 0 || length > MaximumBlockLength)
        {
            error = new MemoryAccessError(MemoryAccessErrorKind.InvalidRequest);
            return false;
        }

        if (length > GetMaximumTransferLength(controller.Module.Kind))
        {
            error = new MemoryAccessError(MemoryAccessErrorKind.Unsupported);
            return false;
        }

        if (!PrepareController(controller, out error))
            return false;

        int protocol = length switch
        {
            1 => ByteDataProtocol,
            2 => WordDataProtocol,
            _ => I2CBlockDataProtocol
        };

        var input = new long[9];
        input[0] = address;
        input[1] = ReadDirection;
        input[2] = command;
        input[3] = protocol;

        if (protocol == I2CBlockDataProtocol)
            input[4] = length;

        var output = new long[5];
        if (!Execute(controller.Module.Device, "ioctl_smbus_xfer", input, output, out error))
            return false;

        data = new byte[length];

        if (protocol == I2CBlockDataProtocol)
        {
            int returnedLength = Math.Min((int)output[0], MaximumBlockLength);

            if (returnedLength < length)
            {
                data = [];
                error = new MemoryAccessError(MemoryAccessErrorKind.TransportFailure);
                return false;
            }

            for (int i = 0; i < length; ++i)
                data[i] = GetPackedByte(output, sizeof(long) + i);
        }
        else
        {
            long value = output[0];

            for (int i = 0; i < length; ++i)
                data[i] = (byte)(value >> (i * 8));
        }

        ApplyWordSwap(data, flags);

        error = MemoryAccessError.None;
        return true;
    }

    /// <summary>
    /// An SMBus receive byte: a read without a command byte (<c>I2C_SMBUS_BYTE</c>). The i801 and PIIX4
    /// modules support it and report a device that does not acknowledge as STATUS_NO_SUCH_DEVICE, which
    /// <see cref="NormalizeError"/> maps to <see cref="MemoryAccessErrorKind.DeviceMissing"/>; the NCT6793
    /// module refuses the protocol (<see cref="MemoryAccessErrorKind.Unsupported"/>).
    /// </summary>
    public bool TryReceiveByte(uint controllerIndex, ushort address, out byte value, out MemoryAccessError error)
    {
        value = 0;

        if (!TryGetController(controllerIndex, out PawnIoController controller) || address > 0x7F)
        {
            error = new MemoryAccessError(MemoryAccessErrorKind.InvalidRequest);
            return false;
        }

        if (!PrepareController(controller, out error))
            return false;

        var output = new long[1];
        if (!Execute(controller.Module.Device, "ioctl_smbus_xfer", [address, ReadDirection, 0, ByteProtocol], output, out error))
            return false;

        value = (byte)output[0];
        return true;
    }

    /// <summary>
    /// Selects page 0 of the DDR4 SPD EEPROMs (EE1004) on the bus: a write to SPA0 (0x36) switches every
    /// module, as BlackSharp's own page selection does. An EE1004 may switch and still NACK the trailing data
    /// byte, so a refused write counts when the Read Page Address (0x36) acknowledges, which it does on
    /// page 0 only.
    /// </summary>
    public bool SelectFirstSpdPage(uint controllerIndex, out MemoryAccessError error)
    {
        using (AcquireExclusiveAccess())
        {
            if (TryWrite(controllerIndex, 0x36, 0, [0xFF], MemorySMBusTransferAccessKind.Default, MemorySMBusTransferFlags.None, out error))
                return true;

            if (error.Kind != MemoryAccessErrorKind.DeviceMissing || !TryReceiveByte(controllerIndex, 0x36, out _, out _))
                return false;

            error = MemoryAccessError.None;
            return true;
        }
    }

    public bool TryWrite(
        uint controllerIndex,
        ushort address,
        ushort command,
        byte[] data,
        MemorySMBusTransferAccessKind accessKind,
        MemorySMBusTransferFlags flags,
        out MemoryAccessError error)
    {
        if (!TryGetController(controllerIndex, out PawnIoController controller) ||
            address > 0x7F || command > 0xFF || data == null || data.Length == 0 || data.Length > MaximumBlockLength)
        {
            error = new MemoryAccessError(MemoryAccessErrorKind.InvalidRequest);
            return false;
        }

        if (accessKind == MemorySMBusTransferAccessKind.ProcessCallRead &&
            (controller.Module.Kind != PawnIoMemoryModuleKind.IntelI801 || data.Length != sizeof(ushort)))
        {
            error = new MemoryAccessError(MemoryAccessErrorKind.Unsupported);
            return false;
        }

        if (accessKind != MemorySMBusTransferAccessKind.Default &&
            accessKind != MemorySMBusTransferAccessKind.ProcessCallRead)
        {
            error = new MemoryAccessError(MemoryAccessErrorKind.Unsupported);
            return false;
        }

        if (data.Length > GetMaximumTransferLength(controller.Module.Kind) &&
            controller.Module.Kind == PawnIoMemoryModuleKind.IntelSkylakeImc)
        {
            error = new MemoryAccessError(MemoryAccessErrorKind.Unsupported);
            return false;
        }

        if (!PrepareController(controller, out error))
            return false;

        byte[] payload = (byte[])data.Clone();

        ApplyWordSwap(payload, flags);

        int protocol;
        if (accessKind == MemorySMBusTransferAccessKind.ProcessCallRead)
            protocol = ProcessCallProtocol;
        else if (payload.Length == 1)
            protocol = ByteDataProtocol;
        else if (payload.Length == 2)
            protocol = WordDataProtocol;
        else
            protocol = controller.Module.Kind == PawnIoMemoryModuleKind.IntelI801 ? I2CBlockDataProtocol : BlockDataProtocol;

        var input = new long[9];
        input[0] = address;
        input[1] = protocol == ProcessCallProtocol ? ReadDirection : WriteDirection;
        input[2] = command;
        input[3] = protocol;

        if (protocol is BlockDataProtocol or I2CBlockDataProtocol)
        {
            SetPackedByte(input, 0, (byte)payload.Length);

            for (int i = 0; i < payload.Length; ++i)
                SetPackedByte(input, i + 1, payload[i]);
        }
        else
        {
            for (int i = 0; i < payload.Length; ++i)
                input[4] |= (long)payload[i] << (i * 8);
        }

        var output = new long[5];
        return Execute(controller.Module.Device, "ioctl_smbus_xfer", input, output, out error);
    }

    private static ushort GetMaximumTransferLength(PawnIoMemoryModuleKind kind)
    {
        return kind == PawnIoMemoryModuleKind.IntelI801 ? (ushort)MaximumBlockLength : (ushort)2;
    }

    private static void ApplyWordSwap(byte[] data, MemorySMBusTransferFlags flags)
    {
        if ((flags & MemorySMBusTransferFlags.WordSwap) != 0 && data.Length == sizeof(ushort))
            (data[0], data[1]) = (data[1], data[0]);
    }

    private bool TryGetController(uint index, out PawnIoController controller)
    {
        if (index < _controllers.Count)
        {
            controller = _controllers[(int)index];
            return true;
        }

        controller = null;
        return false;
    }

    private static bool PrepareController(PawnIoController controller, out MemoryAccessError error)
    {
        if (controller.Module.Kind != PawnIoMemoryModuleKind.IntelSkylakeImc)
        {
            error = MemoryAccessError.None;
            return true;
        }

        return Execute(controller.Module.Device, "ioctl_smbus_index", [controller.ModuleIndex], [], out error);
    }

    private static bool TryIdentify(PawnIoMemoryModule module, out string name, out ushort baseAddress, out ushort vendorId, out ushort deviceId)
    {
        name = string.Empty;
        baseAddress = 0;
        vendorId = 0;
        deviceId = 0;

        var output = new long[3];
        if (!Execute(module.Device, "ioctl_identity", [], output, out _))
            return false;

        name = DecodeName(output[0]);
        baseAddress = (ushort)output[1];
        vendorId = (ushort)output[2];
        deviceId = (ushort)(output[2] >> 16);

        return true;
    }

    private static bool ReadWriteProtection(PawnIoMemoryModule module)
    {
        var output = new long[1];
        return Execute(module.Device, "ioctl_write_protection", [], output, out _) && output[0] != 0;
    }

    private static bool Execute(IPawnIoModuleDevice device, string operation, long[] input, long[] output, out MemoryAccessError error)
    {
        if (device == null)
        {
            // The module set was disposed.
            error = new MemoryAccessError(MemoryAccessErrorKind.DeviceMissing);
            return false;
        }

        try
        {
            int result = device.ExecuteHr(operation, input, (uint)input.Length, output, (uint)output.Length, out _);

            if (result == 0)
            {
                error = MemoryAccessError.None;
                return true;
            }

            error = NormalizeError(result);
            return false;
        }
        catch (Exception exception)
        {
            error = new MemoryAccessError(MemoryAccessErrorKind.TransportFailure, exception.HResult);
            return false;
        }
    }

    /// <summary>
    /// Maps the HRESULT of a failed module call (HRESULT_FROM_WIN32 of the driver's NTSTATUS) onto the
    /// library's error kinds.
    /// </summary>
    internal static MemoryAccessError NormalizeError(int nativeCode)
    {
        int win32Code = nativeCode & 0xFFFF;

        MemoryAccessErrorKind kind = win32Code switch
        {
            2 or 21 or 55 or 433 or 1167 => MemoryAccessErrorKind.DeviceMissing, // FILE_NOT_FOUND, NOT_READY, DEV_NOT_EXIST, NO_SUCH_DEVICE, DEVICE_NOT_CONNECTED
            5 => MemoryAccessErrorKind.PermissionDenied,
            50 => MemoryAccessErrorKind.Unsupported,
            87 or 122 => MemoryAccessErrorKind.InvalidRequest,
            121 or 1460 => MemoryAccessErrorKind.Timeout, // SEM_TIMEOUT, TIMEOUT
            170 => MemoryAccessErrorKind.Busy,
            _ => MemoryAccessErrorKind.TransportFailure
        };

        return new MemoryAccessError(kind, nativeCode);
    }

    private static string DecodeName(long value)
    {
        byte[] bytes = BitConverter.GetBytes(value);

        int length = Array.IndexOf(bytes, (byte)0);
        if (length < 0)
            length = bytes.Length;

        return Encoding.ASCII.GetString(bytes, 0, length);
    }

    private static byte GetPackedByte(long[] cells, int byteOffset)
    {
        int cell = byteOffset / sizeof(long);
        int shift = byteOffset % sizeof(long) * 8;

        return (byte)(cells[cell] >> shift);
    }

    private static void SetPackedByte(long[] cells, int byteOffset, byte value)
    {
        int cell = 4 + byteOffset / sizeof(long);
        int shift = byteOffset % sizeof(long) * 8;

        cells[cell] |= (long)value << shift;
    }

    private static MemorySMBusControllerType ToControllerType(PawnIoMemoryModuleKind kind)
    {
        return kind switch
        {
            PawnIoMemoryModuleKind.IntelI801 => MemorySMBusControllerType.IntelI801,
            PawnIoMemoryModuleKind.AmdPiix4 => MemorySMBusControllerType.AmdPiix4,
            PawnIoMemoryModuleKind.NuvotonNct679x => MemorySMBusControllerType.NuvotonNct679x,
            PawnIoMemoryModuleKind.IntelSkylakeImc => MemorySMBusControllerType.IntelSkylakeIMC,
            _ => MemorySMBusControllerType.Unknown
        };
    }

    private sealed class PawnIoController(PawnIoMemoryModule module, int moduleIndex)
    {
        public PawnIoMemoryModule Module { get; } = module;

        public int ModuleIndex { get; } = moduleIndex;
    }
}
