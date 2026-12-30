// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Diagnostics;
using System.Threading;
using CapFrameX.Service.Monitoring.KernelDriver;

namespace CapFrameX.Service.Monitoring.Hardware.Motherboard.Lpc.EC;

/// <summary>
/// An unsafe but universal implementation for the ACPI Embedded Controller IO interface for Windows
/// </summary>
/// <remarks>
/// It is unsafe because of possible race condition between this application and the PC firmware when
/// writing to the EC registers. For a safe approach ACPI/WMI methods have to be used, but those are
/// different for each motherboard model.
/// </remarks>
internal class WindowsEmbeddedControllerIO : IEmbeddedControllerIO
{
    // Sleeps while waiting for the full output buffer, which some boards never report.
    private const int OutputBufferSleeps = 5;

    // implementation
    private const int WaitSpins = SpinsBeforeSleep + 50;

    // The controller answers within microseconds to a few milliseconds, while a sleep takes up to 15.6 ms and all other
    // sensors wait for this one: ask again a few times before sleeping.
    private const int SpinsBeforeSleep = 40;

    private readonly ILpcAcpiEc _lpcAcpiEc;
    private readonly bool _useBankSwitching;

    private bool _disposed;

    /// <param name="lpcAcpiEc">The driver module. It stays open.</param>
    /// <param name="useBankSwitching">
    /// <see langword="true" /> for ECs with register banks selected through register 0xFF (ASUS boards).
    /// <see langword="false" /> for flat ECs: then nothing is ever written to the EC and only registers 0x00-0xFF can be read.
    /// </param>
    public WindowsEmbeddedControllerIO(ILpcAcpiEc lpcAcpiEc, bool useBankSwitching)
    {
        _lpcAcpiEc = lpcAcpiEc;
        _useBankSwitching = useBankSwitching;

        if (!Mutexes.WaitEc(10))
        {
            throw new BusMutexLockingFailedException();
        }
    }

    public void Read(ushort[] registers, byte[] data)
    {
        Trace.Assert(registers.Length <= data.Length,
                     "data buffer length has to be greater or equal to the registers array length");

        if (!_useBankSwitching)
        {
            for (int i = 0; i < registers.Length; i++)
            {
                if (registers[i] > 0xFF)
                {
                    throw new ArgumentOutOfRangeException(nameof(registers), "register banks are not supported by this EC");
                }

                data[i] = ReadByte((byte)registers[i]);
            }

            return;
        }

        byte bank = 0;
        byte prevBank = SwitchBank(bank);

        // oops... somebody else is working with the EC too
        Trace.WriteLineIf(prevBank != 0, "Concurrent access to the ACPI EC detected.\nRace condition possible.");

        try
        {
            // read registers minimizing bank switches.
            for (int i = 0; i < registers.Length; i++)
            {
                byte regBank = (byte)(registers[i] >> 8);
                byte regIndex = (byte)(registers[i] & 0xFF);
                // registers are sorted by bank
                if (regBank > bank)
                {
                    bank = SwitchBank(regBank);
                }

                data[i] = ReadByte(regIndex);
            }
        }
        finally
        {
            SwitchBank(prevBank);
        }
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            Mutexes.ReleaseEc();
        }
    }

    private byte SwitchBank(byte bank)
    {
        byte previous = ReadByte(0xFF);
        WriteByte(0xFF, bank);
        return previous;
    }

    /// <exception cref="EmbeddedController.IOException">The byte did not come, instead of a zero that looks like a reading.</exception>
    private byte ReadByte(byte register)
    {
        WaitWrite();
        WriteIOPort(Port.Command, (byte)Command.Read);
        WaitWrite();
        WriteIOPort(Port.Data, register);
        WaitWrite();
        WaitRead();
        return ReadIOPort(Port.Data);
    }

    private void WriteByte(byte register, byte value)
    {
        WaitWrite();
        WriteIOPort(Port.Command, (byte)Command.Write);
        WaitWrite();
        WriteIOPort(Port.Data, register);
        WaitWrite();
        WriteIOPort(Port.Data, value);
    }

    private static void Pause(int attempt)
    {
        if (attempt < SpinsBeforeSleep)
            Thread.SpinWait(200);
        else
            Thread.Sleep(1);
    }

    private void WaitRead()
    {
        for (int i = 0; i < SpinsBeforeSleep + OutputBufferSleeps; i++)
        {
            if ((ReadIOPort(Port.Command) & (byte)Status.OutputBufferFull) != 0)
                return;

            Pause(i);
        }

        // ASUS workaround: Wait for IBF to clear instead of OBF
        // Testing on Z170 Pro Gaming shows IBF clears in 1-3ms when data is ready
        WaitWrite();
    }

    // A timeout ends the read; only the bank is still put back. Asking again would make all other sensors wait longer.
    private void WaitWrite()
    {
        for (int i = 0; i < WaitSpins; i++)
        {
            if ((ReadIOPort(Port.Command) & (byte)Status.InputBufferFull) == 0)
                return;

            Pause(i);
        }

        throw new EmbeddedController.TimeoutIOException();
    }

    private byte ReadIOPort(Port port)
    {
        return _lpcAcpiEc.TryReadPort((byte)port, out byte value) ? value : throw new EmbeddedController.IOException("the driver could not read a port");
    }

    private void WriteIOPort(Port port, byte datum)
    {
        if (!_lpcAcpiEc.TryWritePort((byte)port, datum))
            throw new EmbeddedController.IOException("the driver could not write a port");
    }

    public class BusMutexLockingFailedException : EmbeddedController.IOException
    {
        public BusMutexLockingFailedException() : base("could not lock ISA bus mutex")
        { }
    }

    // see the ACPI specification chapter 12
    private enum Port : byte
    {
        Command = 0x66,
        Data = 0x62
    }

    private enum Command : byte
    {
        Read = 0x80, // RD_EC
        Write = 0x81, // WR_EC
        BurstEnable = 0x82, // BE_EC
        BurstDisable = 0x83, // BD_EC
        Query = 0x84 // QR_EC
    }

    private enum Status : byte
    {
        OutputBufferFull = 0x01, // EC_OBF
        InputBufferFull = 0x02, // EC_IBF
        Command = 0x08, // CMD
        BurstMode = 0x10, // BURST
        SciEventPending = 0x20, // SCI_EVT
        SmiEventPending = 0x40 // SMI_EVT
    }
}
