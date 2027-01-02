// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// Partial Copyright (C) Michael Möller <mmoeller@openhardwaremonitor.org> and Contributors.
// All Rights Reserved.

//#define NCT677X_DEBUG_LOG

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using CapFrameX.Service.Monitoring.KernelDriver;

namespace CapFrameX.Service.Monitoring.Hardware.Motherboard.Lpc;

internal class Nct677X : ISuperIO
{
    // ReSharper disable InconsistentNaming
    private const ushort NUVOTON_VENDOR_ID = 0x5CA3;

    // NCT668X: the source each of the 32 monitoring channels is set to, one register per channel. Channel 0 is at 0x100.
    private const ushort NCT668X_MONITOR_CONFIG_REG = 0x1A0;
    private const int NCT668X_MONITOR_CHANNELS = 32;

    // NCT6683D and NCT6686D: each of the first 16 channels is a temperature or a voltage. The voltages among them are the inputs from 14 on, as in the tables.
    private const int NCT668X_MIXED_CHANNELS = 16;
    private const int NCT668X_FIRST_MIXED_VOLTAGE = 14;
    // ReSharper restore InconsistentNaming

    // Chip identity
    private readonly LpcPort _lpcPort;
    private readonly ISuperIoRegister _register;
    private readonly ushort _port;
    private readonly byte _revision;
    private readonly bool _isNuvotonVendor;

    // ReSharper disable InconsistentNaming
    private readonly ushort VENDOR_ID_HIGH_REGISTER;
    private readonly ushort VENDOR_ID_LOW_REGISTER;
    // ReSharper restore InconsistentNaming

    // Sensor registers
    private readonly ushort[] _fanCountRegister;
    private readonly ushort[] _fanRpmRegister;
    private readonly int _maxFanCount;
    private readonly int _minFanCount;
    private readonly int _minFanRpm;
    private readonly TemperatureSourceData[] _temperaturesSource;
    private readonly int[] _temperatureReadOrder;
    private readonly ushort _vBatMonitorControlRegister;
    private readonly ushort[] _voltageRegisters;
    private readonly ushort _voltageVBatRegister;
    private bool _isBatteryMonitored = true;

    // NCT668X: the source of every monitoring channel, as the firmware set it. Empty on other chips.
    private readonly byte[] _monitorSources = [];

    public Nct677X(LpcPort lpcPort, Chip chip, byte revision, ushort port, ISuperIoRegister register)
    {
        Chip = chip;
        _revision = revision;
        _port = port;
        _lpcPort = lpcPort;
        _register = register;

        if (chip == Chip.NCT610XD)
        {
            VENDOR_ID_HIGH_REGISTER = 0x80FE;
            VENDOR_ID_LOW_REGISTER = 0x00FE;

            _vBatMonitorControlRegister = 0x0318;
        }
        else if (!IsNct668X)
        {
            VENDOR_ID_HIGH_REGISTER = 0x804F;
            VENDOR_ID_LOW_REGISTER = 0x004F;

            _vBatMonitorControlRegister = 0x005D;
        }

        _isNuvotonVendor = IsNuvotonVendor();

        if (!_isNuvotonVendor)
            return;

        switch (chip)
        {
            case Chip.NCT6771F:
            case Chip.NCT6776F:
                if (chip == Chip.NCT6771F)
                {
                    Fans = new float?[4];

                    // min value RPM value with 16-bit fan counter
                    _minFanRpm = (int)(1.35e6 / 0xFFFF);
                }
                else
                {
                    Fans = new float?[5];

                    // min value RPM value with 13-bit fan counter
                    _minFanRpm = (int)(1.35e6 / 0x1FFF);
                }

                _fanRpmRegister = new ushort[5];
                for (int i = 0; i < _fanRpmRegister.Length; i++)
                    _fanRpmRegister[i] = (ushort)(0x656 + (i << 1));


                Voltages = new float?[9];
                _voltageRegisters = [0x020, 0x021, 0x022, 0x023, 0x024, 0x025, 0x026, 0x550, 0x551];
                _voltageVBatRegister = 0x551;
                _temperaturesSource = new TemperatureSourceData[]
                {
                    new(chip == Chip.NCT6771F ? SourceNct6771F.PECI_0 : SourceNct6776F.PECI_0, 0x027, 0, -1, 0x621),
                    new(chip == Chip.NCT6771F ? SourceNct6771F.CPUTIN : SourceNct6776F.CPUTIN, 0x073, 0x074, 7, 0x100),
                    new(chip == Chip.NCT6771F ? SourceNct6771F.AUXTIN : SourceNct6776F.AUXTIN, 0x075, 0x076, 7, 0x200),
                    new(chip == Chip.NCT6771F ? SourceNct6771F.SYSTIN : SourceNct6776F.SYSTIN, 0x077, 0x078, 7, 0x300),
                    new(null, 0x150, 0x151, 7, 0x622),
                    new(null, 0x250, 0x251, 7, 0x623),
                    new(null, 0x62B, 0x62E, 0, 0x624),
                    new(null, 0x62C, 0x62E, 1, 0x625),
                    new(null, 0x62D, 0x62E, 2, 0x626)
                };

                Temperatures = new float?[4];
                break;

            case Chip.NCT6779D: // 15 voltages
            case Chip.NCT6791D: // 15 voltages
            case Chip.NCT6792D:
            case Chip.NCT6792DA:
            case Chip.NCT6793D: // 14 voltages
            case Chip.NCT6795D:
            case Chip.NCT6796D: // 16 voltages
            case Chip.NCT6796DR: // 16 voltages
            case Chip.NCT6796DS:
            case Chip.NCT6797D:
            case Chip.NCT6798D:
            case Chip.NCT6799D:
            case Chip.NCT6701D:
            case Chip.NCT5585D:
                switch (chip)
                {
                    case Chip.NCT6779D:
                        Fans = new float?[5];
                        break;

                    case Chip.NCT6796DR:
                    case Chip.NCT6796DS:
                    case Chip.NCT6797D:
                    case Chip.NCT6798D:
                    case Chip.NCT6799D:
                    case Chip.NCT6701D:
                    case Chip.NCT5585D:
                        Fans = new float?[7];
                        break;

                    default:
                        Fans = new float?[6];
                        break;
                }

                _fanCountRegister = [0x4B0, 0x4B2, 0x4B4, 0x4B6, 0x4B8, 0x4BA, 0x4CC];

                // max value for 13-bit fan counter
                _maxFanCount = 0x1FFF;

                // min value that could be transferred to 16-bit RPM registers
                _minFanCount = 0x15;

                Voltages = new float?[16];
                _voltageRegisters = [0x480, 0x481, 0x482, 0x483, 0x484, 0x485, 0x486, 0x487, 0x488, 0x489, 0x48A, 0x48B, 0x48C, 0x48D, 0x48E, 0x48F];
                _voltageVBatRegister = 0x488;
                var temperaturesSources = new List<TemperatureSourceData>();

                switch (chip)
                {
                    case Chip.NCT6701D:
                        temperaturesSources.AddRange(new TemperatureSourceData[]
                        {
                            new(SourceNct67Xxd.PECI_0, 0x073, sourceRegister: 0x100),                                          //  0: PECI_0
                            new(SourceNct67Xxd.CPUTIN, 0x491),                                                                 //  1: CPUTIN
                            new(SourceNct67Xxd.SYSTIN, 0x490),                                                                 //  2: SYSTIN
                            new(SourceNct67Xxd.AUXTIN0, 0x492),                                                                //  3: AUXTIN0
                            new(SourceNct67Xxd.AUXTIN1, 0x493),                                                                //  4: AUXTIN1
                            new(SourceNct67Xxd.AUXTIN2, 0x494),                                                                //  5: AUXTIN2
                            new(SourceNct67Xxd.AUXTIN3, 0x495),                                                                //  6: AUXTIN3
                            new(SourceNct67Xxd.AUXTIN4, 0x027, sourceRegister: 0x621),                                         //  7: AUXTIN4
                            new(SourceNct67Xxd.PECI_1, 0x672, sourceRegister: 0xC27),                                          //  8: PECI_1
                            new(SourceNct67Xxd.PCH_CHIP_CPU_MAX_TEMP, 0x674, sourceRegister: 0xC28, alternateRegister: 0x400), //  9: PCH_CHIP_CPU_MAX_TEMP
                            new(SourceNct67Xxd.PCH_CHIP_TEMP, 0x676, sourceRegister: 0xC29, alternateRegister: 0x401),         // 10: PCH_CHIP_TEMP
                            new(SourceNct67Xxd.PCH_CPU_TEMP, 0x678, sourceRegister: 0xC2A, alternateRegister: 0x402),          // 11: PCH_CPU_TEMP
                            new(SourceNct67Xxd.PCH_MCH_TEMP, 0x67A, sourceRegister: 0xC2B, alternateRegister: 0x404),          // 12: PCH_MCH_TEMP
                            new(SourceNct67Xxd.AGENT0_DIMM0, 0x405),                                                           // 13: AGENT0_DIMM0
                            new(SourceNct67Xxd.AGENT0_DIMM1, 0x406),                                                           // 14: AGENT0_DIMM1
                            new(SourceNct67Xxd.AGENT1_DIMM0, 0x407),                                                           // 15: AGENT1_DIMM0
                            new(SourceNct67Xxd.AGENT1_DIMM1, 0x408),                                                           // 16: AGENT1_DIMM1
                            new(SourceNct67Xxd.SMBUSMASTER0, 0x150, sourceRegister: 0x622),                                    // 17: SMBUSMASTER0
                            new(SourceNct67Xxd.SMBUSMASTER1, 0x670, sourceRegister: 0xC26),                                    // 18: SMBUSMASTER1
                            new(SourceNct67Xxd.BYTE_TEMP0, 0x419),                                                             // 19: BYTE_TEMP0
                            new(SourceNct67Xxd.BYTE_TEMP1, 0x41A),                                                             // 20: BYTE_TEMP1
                            new(SourceNct67Xxd.PECI_0_CAL, 0x4F4),                                                             // 21: PECI_0_CAL
                            new(SourceNct67Xxd.PECI_1_CAL, 0x4F5),                                                             // 22: PECI_1_CAL
                            new(SourceNct67Xxd.VIRTUAL_TEMP, 0),                                                               // 23: VIRTUAL_TEMP
                            new(SourceNct67Xxd.SPARE_TEMP, 0x07B, sourceRegister: 0x900),                                      // 24: SPARE_TEMP
                            new(SourceNct67Xxd.SPARE_TEMP2, 0),                                                                // 25: SPARE_TEMP2
                            new(null, 0x409),                                                                                  // 26: CPU PACKAGE
                            new(null, 0x4A2),                                                                                  // 27: TEMP14
                            new(null, 0xC2F),                                                                                  // 28: Tracks the ASUS EC DIMM thermistor on ROG CROSSHAIR X870E APEX
                        });
                        break;

                    // --- GROUP A: NCT6793D/6795D (Common features, separated from 6796/98 by AUXTIN4/TSENSOR) ---
                    case Chip.NCT6793D:
                    case Chip.NCT6795D:
                    case Chip.NCT6791D: // Assuming 6791/92 use a similar core map but less features than 6795
                    case Chip.NCT6792D:
                        temperaturesSources.AddRange(new TemperatureSourceData[]
                        {
                            // Note: Linux labels start at index 1 (0 is empty).
                            // Indices 1-6 are consistent (SYSTIN, CPUTIN, AUXTIN0-3)
                            new(SourceNct67Xxd.PECI_0, 0x073, 0x074, 7, 0x100),         // Index 0 in your list / PECI_0 is often 0x73 or 0x027
                            new(SourceNct67Xxd.CPUTIN, 0x075, 0x076, 7, 0x200, 0x491),  // Index 2 (CPUTIN)
                            new(SourceNct67Xxd.SYSTIN, 0x077, 0x078, 7, 0x300, 0x490),  // Index 1 (SYSTIN)
                            new(SourceNct67Xxd.AUXTIN0, 0x079, 0x07A, 7, 0x800, 0x492), // Index 3
                            new(SourceNct67Xxd.AUXTIN1, 0x07B, 0x07C, 7, 0x900, 0x493), // Index 4
                            new(SourceNct67Xxd.AUXTIN2, 0x07D, 0x07E, 7, 0xA00, 0x494), // Index 5
                            new(SourceNct67Xxd.AUXTIN3, 0x4A0, 0x49E, 6, 0xB00, 0x495), // Index 6

                            // AUXTIN4 (AUXTIN4 is missing or unnamed in 6793/6795 label array)
                            // Keeping AUXTIN4 here with original register mapping for compatibility, but moving down.
                            new(SourceNct67Xxd.AUXTIN4, 0x027, 0, -1, 0x621),

                            // PECI / PCH Group (Indices 16-25 in Linux labels)
                            new(SourceNct67Xxd.PECI_1, 0x672, 0, -1, 0xC27),
                            new(SourceNct67Xxd.PCH_CHIP_CPU_MAX_TEMP, 0x674, 0, -1, 0xC28, 0x400), // Index 18 (0x400 alt reg)
                            new(SourceNct67Xxd.PCH_CHIP_TEMP, 0x676, 0, -1, 0xC29, 0x401),         // Index 19 (0x401 alt reg)
                            new(SourceNct67Xxd.PCH_CPU_TEMP, 0x678, 0, -1, 0xC2A, 0x402),          // Index 20 (0x402 alt reg)
                            new(SourceNct67Xxd.PCH_MCH_TEMP, 0x67A, 0, -1, 0xC2B, 0x404),          // Index 21 (0x404 alt reg)
                            new(SourceNct67Xxd.AGENT0_DIMM0, 0x405, 0, -1),                        // Index 22 (0x405 alt reg)
                            new(SourceNct67Xxd.AGENT0_DIMM1, 0x406, 0, -1),                        // Index 23 (0x406 alt reg)
                            new(SourceNct67Xxd.AGENT1_DIMM0, 0x407, 0, -1),                        // Index 24 (0x407 alt reg)
                            new(SourceNct67Xxd.AGENT1_DIMM1, 0x408, 0, -1),                        // Index 25 (0x408 alt reg)

                            // SMBUS Group (Indices 8-9 are consistent)
                            new(SourceNct67Xxd.SMBUSMASTER0, 0x150, 0x151, 7, 0x622),              // Index 8
                            new(SourceNct67Xxd.SMBUSMASTER1, 0x670, 0, -1, 0xC26),                 // Index 9

                            // BYTE TEMP, CALIBRATION, and VIRTUAL (Indices 26-31)
                            new(SourceNct67Xxd.BYTE_TEMP0, 0x419, 0, -1), // Index 26
                            new(SourceNct67Xxd.BYTE_TEMP1, 0x41A, 0, -1), // Index 27
                            new(SourceNct67Xxd.PECI_0_CAL, 0x4F4, 0, -1), // Index 28
                            new(SourceNct67Xxd.PECI_1_CAL, 0x4F5, 0, -1), // Index 29
                            new(SourceNct67Xxd.VIRTUAL_TEMP, 0),          // Index 31
                            new(SourceNct67Xxd.SPARE_TEMP, 0),
                            new(SourceNct67Xxd.SPARE_TEMP2, 0)
                        });
                        break;

                    // --- GROUP B: NCT6796D/6797D (Introduces AUXTIN4) ---
                    case Chip.NCT6796D:
                    case Chip.NCT6796DR:
                    case Chip.NCT6797D:
                        temperaturesSources.AddRange(new TemperatureSourceData[]
                        {
                            // Indices 1-7 are consistent with 6796 labels (AUXTIN4 is Index 7)
                            new(SourceNct67Xxd.PECI_0, 0x073, 0x074, 7, 0x100),
                            new(SourceNct67Xxd.CPUTIN, 0x075, 0x076, 7, 0x200, 0x491),
                            new(SourceNct67Xxd.SYSTIN, 0x077, 0x078, 7, 0x300, 0x490),
                            new(SourceNct67Xxd.AUXTIN0, 0x079, 0x07A, 7, 0x800, 0x492),
                            new(SourceNct67Xxd.AUXTIN1, 0x07B, 0x07C, 7, 0x900, 0x493),
                            new(SourceNct67Xxd.AUXTIN2, 0x07D, 0x07E, 7, 0xA00, 0x494),
                            new(SourceNct67Xxd.AUXTIN3, 0x4A0, 0x49E, 6, 0xB00, 0x495),
                            new(SourceNct67Xxd.AUXTIN4, 0x027, 0, -1, 0x621), // Index 7

                            // SMBUS Group (Indices 8-9 are consistent)
                            new(SourceNct67Xxd.SMBUSMASTER0, 0x150, 0x151, 7, 0x622),
                            new(SourceNct67Xxd.SMBUSMASTER1, 0x670, 0, -1, 0xC26),

                            // PECI / PCH / DIMM Group (Indices 16-25)
                            new(SourceNct67Xxd.PECI_1, 0x672, 0, -1, 0xC27),
                            new(SourceNct67Xxd.PCH_CHIP_CPU_MAX_TEMP, 0x674, 0, -1, 0xC28, 0x400),
                            new(SourceNct67Xxd.PCH_CHIP_TEMP, 0x676, 0, -1, 0xC29, 0x401),
                            new(SourceNct67Xxd.PCH_CPU_TEMP, 0x678, 0, -1, 0xC2A, 0x402),
                            new(SourceNct67Xxd.PCH_MCH_TEMP, 0x67A, 0, -1, 0xC2B, 0x404),
                            new(SourceNct67Xxd.AGENT0_DIMM0, 0x405, 0, -1),
                            new(SourceNct67Xxd.AGENT0_DIMM1, 0x406, 0, -1),
                            new(SourceNct67Xxd.AGENT1_DIMM0, 0x407, 0, -1),
                            new(SourceNct67Xxd.AGENT1_DIMM1, 0x408, 0, -1),

                            // BYTE TEMP, CALIBRATION, and VIRTUAL (Indices 26-31)
                            new(SourceNct67Xxd.BYTE_TEMP0, 0x419, 0, -1),
                            new(SourceNct67Xxd.BYTE_TEMP1, 0x41A, 0, -1),
                            new(SourceNct67Xxd.PECI_0_CAL, 0x4F4, 0, -1),
                            new(SourceNct67Xxd.PECI_1_CAL, 0x4F5, 0, -1),
                            new(SourceNct67Xxd.VIRTUAL_TEMP, 0),
                            new(SourceNct67Xxd.SPARE_TEMP, 0),
                            new(SourceNct67Xxd.SPARE_TEMP2, 0)
                        });
                        break;

                    // --- GROUP D: NCT6798D/NCT6799D (Introduces AUXTIN5) ---
                    case Chip.NCT6798D:
                    case Chip.NCT6799D:
                        temperaturesSources.AddRange(new TemperatureSourceData[]
                        {
                            // Indices 1-7 are consistent (SYSTIN through AUXTIN4)
                            new(SourceNct67Xxd.PECI_0, 0x073, 0x074, 7, 0x100),
                            new(SourceNct67Xxd.CPUTIN, 0x075, 0x076, 7, 0x200, 0x491),
                            new(SourceNct67Xxd.SYSTIN, 0x077, 0x078, 7, 0x300, 0x490),
                            new(SourceNct67Xxd.AUXTIN0, 0x079, 0x07A, 7, 0x800, 0x492),
                            new(SourceNct67Xxd.AUXTIN1, 0x07B, 0x07C, 7, 0x900, 0x493),
                            new(SourceNct67Xxd.AUXTIN2, 0x07D, 0x07E, 7, 0xA00, 0x494),
                            new(SourceNct67Xxd.AUXTIN3, 0x4A0, 0x49E, 6, 0xB00, 0x495),
                            new(SourceNct67Xxd.AUXTIN4, 0x027, 0, -1, 0x621), // Index 7

                            new(SourceNct67Xxd.TSENSOR, 0x4A2, 0x4A1, 7, 0xC00, 0x496),

                            // SMBUS Group (Indices 8-9 are consistent)
                            new(SourceNct67Xxd.SMBUSMASTER0, 0x150, 0x151, 7, 0x622),
                            new(SourceNct67Xxd.SMBUSMASTER1, 0x670, 0, -1, 0xC26),

                            // PECI / PCH / DIMM Group (Indices 16-25)
                            new(SourceNct67Xxd.PECI_1, 0x672, 0, -1, 0xC27),
                            new(SourceNct67Xxd.PCH_CHIP_CPU_MAX_TEMP, 0x674, 0, -1, 0xC28, 0x400),
                            new(SourceNct67Xxd.PCH_CHIP_TEMP, 0x676, 0, -1, 0xC29, 0x401),
                            new(SourceNct67Xxd.PCH_CPU_TEMP, 0x678, 0, -1, 0xC2A, 0x402),
                            new(SourceNct67Xxd.PCH_MCH_TEMP, 0x67A, 0, -1, 0xC2B, 0x404),
                            new(SourceNct67Xxd.AGENT0_DIMM0, 0x405, 0, -1),
                            new(SourceNct67Xxd.AGENT0_DIMM1, 0x406, 0, -1),
                            new(SourceNct67Xxd.AGENT1_DIMM0, 0x407, 0, -1),
                            new(SourceNct67Xxd.AGENT1_DIMM1, 0x408, 0, -1),

                            // BYTE TEMP, CALIBRATION, and VIRTUAL (Indices 26-31)
                            new(SourceNct67Xxd.BYTE_TEMP0, 0x419, 0, -1),
                            new(SourceNct67Xxd.BYTE_TEMP1, 0x41A, 0, -1),
                            new(SourceNct67Xxd.PECI_0_CAL, 0x4F4, 0, -1),
                            new(SourceNct67Xxd.PECI_1_CAL, 0x4F5, 0, -1),
                            new(SourceNct67Xxd.VIRTUAL_TEMP, 0),
                            new(SourceNct67Xxd.SPARE_TEMP, 0),
                            new(SourceNct67Xxd.SPARE_TEMP2, 0)
                        });
                        break;

                    case Chip.NCT6796DS:
                        temperaturesSources.AddRange(new TemperatureSourceData[]
                        {
                            //https://github.com/CapFrameX.Service.Monitoring/CapFrameX.Service.Monitoring/pull/2012
                            new(SourceNct67Xxd.CPUTIN, 0x073, 0x074, 7, 0x100, 0x491),
                            new(SourceNct67Xxd.SYSTIN, 0x075, 0x076, 7, 0x200, 0x490),
                            new(SourceNct67Xxd.AUXTIN0, 0x077, 0x078, 7, 0x300, 0x492),
                            new(SourceNct67Xxd.AUXTIN1, 0x079, 0x07A, 7, 0x800, 0x493),
                            new(SourceNct67Xxd.AUXTIN2, 0x07B, 0x07C, 7, 0x900, 0x494),
                            new(SourceNct67Xxd.AUXTIN3, 0x07D, 0x07E, 7, 0xA00, 0x495),
                            new(SourceNct67Xxd.AUXTIN4, 0x027, 0, 4, 0xC16, 0x496),
                            new(SourceNct67Xxd.AUXTIN5, 0x449, 0, 4, 0x100, 0x4A2),
                            new(SourceNct67Xxd.SMBUSMASTER0, 0x150, 0x151, 7, 0x622),
                            new(SourceNct67Xxd.PECI_0, 0x0720),
                            new(SourceNct67Xxd.VIRTUAL_TEMP, 0)
                        });

                        break;

                    case Chip.NCT5585D:
                        temperaturesSources.AddRange(new TemperatureSourceData[]
                        {
                            new(SourceNct67Xxd.PECI_0, 0x0720, 0, -1, 0x100),
                            new(SourceNct67Xxd.CPUTIN, 0x075, 0x076, 7, 0x000, 0x073),
                            new(SourceNct67Xxd.AUXTIN1, 0x07B, 0x07C, 7, 0x900, 0x493),
                            new(SourceNct67Xxd.AUXTIN3, 0x4A0, 0x49E, 6, 0xB00, 0x495),
                        });

                        break;

                    default:
                        temperaturesSources.AddRange(new TemperatureSourceData[]
                        {
                            new(SourceNct67Xxd.PECI_0, 0x027, 0, -1, 0x621),
                            new(SourceNct67Xxd.CPUTIN, 0x073, 0x074, 7, 0x100, 0x491),
                            new(SourceNct67Xxd.SYSTIN, 0x075, 0x076, 7, 0x200, 0x490),
                            new(SourceNct67Xxd.AUXTIN0, 0x077, 0x078, 7, 0x300, 0x492),
                            new(SourceNct67Xxd.AUXTIN1, 0x079, 0x07A, 7, 0x800, 0x493),
                            new(SourceNct67Xxd.AUXTIN2, 0x07B, 0x07C, 7, 0x900, 0x494),
                            new(SourceNct67Xxd.AUXTIN3, 0x150, 0x151, 7, 0x622, 0x495)
                        });

                        break;
                }

                _temperaturesSource = temperaturesSources.ToArray();
                Temperatures = new float?[_temperaturesSource.Length];

                // Read fixed-source registers first; source-selected ones like 0x073 (a fan control input) can differ from the selected sensor's own register.
                if (chip == Chip.NCT6701D)
                    _temperatureReadOrder = Enumerable.Range(0, _temperaturesSource.Length).OrderBy(i => _temperaturesSource[i].SourceRegister > 0).ToArray();

                break;

            case Chip.NCT610XD:
                Fans = new float?[3];

                _fanRpmRegister = new ushort[3];
                for (int i = 0; i < _fanRpmRegister.Length; i++)
                    _fanRpmRegister[i] = (ushort)(0x030 + (i << 1));

                // min value RPM value with 13-bit fan counter
                _minFanRpm = (int)(1.35e6 / 0x1FFF);

                Voltages = new float?[9];
                _voltageRegisters = [0x300, 0x301, 0x302, 0x303, 0x304, 0x305, 0x307, 0x308, 0x309];
                _voltageVBatRegister = 0x308;
                Temperatures = new float?[7];
                _temperaturesSource =
                [
                    new TemperatureSourceData(SourceNct610X.PECI_0, 0x06b, 0, -1, 0x621),
                    new TemperatureSourceData(SourceNct610X.AUXTIN, 0x010, 0x016, 0),
                    new TemperatureSourceData(SourceNct610X.CPUTIN, 0x011, 0x01B, 1),
                    new TemperatureSourceData(SourceNct610X.SYSTIN0, 0x012, 0x01B, 2),
                    new TemperatureSourceData(SourceNct610X.SYSTIN1, 0x013, 0x016, 3),
                    new TemperatureSourceData(SourceNct610X.SYSTIN2, 0x014, 0x01B, 4),
                    new TemperatureSourceData(SourceNct610X.SYSTIN3, 0x015, 0x01B, 5)
                ];

                break;

            case Chip.NCT6683D:
            case Chip.NCT6686D:
            case Chip.NCT6687D:
                Fans = new float?[17];
                Voltages = new float?[14];
                Temperatures = new float?[11];

                // CPU
                // System
                // MOS
                // PCH
                // CPU Socket
                // PCIE_1
                // M2_1
                // PCIE_1
                // PCIE_2
                // M2_1
                // M2_4
                _temperaturesSource =
                [
                    new TemperatureSourceData(null, 0x100),
                    new TemperatureSourceData(null, 0x102),
                    new TemperatureSourceData(null, 0x104),
                    new TemperatureSourceData(null, 0x106),
                    new TemperatureSourceData(null, 0x108),
                    new TemperatureSourceData(null, 0x10A),
                    new TemperatureSourceData(null, 0x10C),
                    new TemperatureSourceData(null, 0x10E),
                    new TemperatureSourceData(null, 0x110),
                    new TemperatureSourceData(null, 0x112),
                    new TemperatureSourceData(null, 0x114)
                ];

                // VIN0 +12V
                // VIN1 +5V
                // VIN2 VCore
                // VIN3 SIO
                // VIN4 DRAM
                // VIN5 CPU IO
                // VIN6 CPU SA
                // VIN7 SIO
                // 3VCC I/O +3.3
                // SIO VTT
                // SIO VREF
                // SIO VSB
                // SIO AVSB
                // SIO VBAT
                _voltageRegisters = [0x120, 0x122, 0x124, 0x126, 0x128, 0x12A, 0x12C, 0x12E, 0x130, 0x13A, 0x13E, 0x136, 0x138, 0x13C];

                // CPU Fan
                // PUMP Fan 1
                // SYS Fan 1 on some older NCT6687Ds, Nil on others
                // SYS Fan 2 on some older NCT6687Ds, EZConn on others
                // SYS Fan 3 on some older NCT6687Ds
                // SYS Fan 4 on some older NCT6687Ds
                // SYS Fan 5 on some older NCT6687Ds
                // SYS Fan 6 on some older NCT6687Ds
                // SYS Fan 6 on newer NCT6687Ds - PUMP Fan 2 on some NCT6687Ds (e.g. Z790 GODLIKE MAX)
                // SYS Fan 5 on newer NCT6687Ds - EZ-Connect Fan 1 (JAF) on some NCT6687Ds (e.g. Z790 GODLIKE MAX)
                // SYS Fan 4 on newer NCT6687Ds
                // SYS Fan 3 on newer NCT6687Ds
                // SYS Fan 2 on newer NCT6687Ds
                // SYS Fan 1 on newer NCT6687Ds
                // SYS Fan 7 on some NCT6687Ds - 0x852 (e.g. Z790 GODLIKE MAX)
                _fanRpmRegister = [0x140, 0x142, 0x144, 0x146, 0x148, 0x14A, 0x14C, 0x14E, 0x150, 0x152, 0x154, 0x156, 0x158, 0x15A, 0x15C, 0x15E, 0x852];

                // On some boards, there will be SYS Fan 7 (e.g. MSI MEG Z790 GODLIKE MAX)
                _fanCountRegister = [0x852];

                // max value for 13-bit fan counter
                _maxFanCount = 0x1FFF;

                // min value that could be transferred to 16-bit RPM registers
                _minFanCount = 0x15;

                // initialize
                const ushort initRegister = 0x180;
                if (_register.TryReadRegister(initRegister, out byte data) && (data & 0x80) == 0)
                {
                    WriteByte(initRegister, (byte)(data | 0x80));
                }

                _monitorSources = ReadMonitorSources();

                if (HasMixedChannels)
                {
                    _voltageRegisters = [.. _voltageRegisters, .. Enumerable.Range(0, NCT668X_MIXED_CHANNELS).Select(channel => (ushort)(0x100 + (2 * channel)))];
                    Voltages = new float?[_voltageRegisters.Length];
                }

                break;

            case Chip.NCT6687DR:
                Fans = new float?[16];
                Voltages = new float?[14];
                Temperatures = new float?[7];

                _temperaturesSource =
                [
                    new TemperatureSourceData(null, 0x100), // CPU
                    new TemperatureSourceData(null, 0x102), // System
                    new TemperatureSourceData(null, 0x104), // MOS
                    new TemperatureSourceData(null, 0x106), // PCH
                    new TemperatureSourceData(null, 0x108), // CPU Socket
                    new TemperatureSourceData(null, 0x10A), // PCIE_1
                    new TemperatureSourceData(null, 0x10C)  // M2_1
                ];

                // VIN0 +12V
                // VIN1 +5V
                // VIN2 VCore
                // VIN3 SIO
                // VIN4 DRAM
                // VIN5 CPU IO
                // VIN6 CPU SA
                // VIN7 SIO
                // 3VCC I/O +3.3
                // SIO VTT
                // SIO VREF
                // SIO VSB
                // SIO AVSB
                // SIO VBAT
                _voltageRegisters = [0x120, 0x122, 0x124, 0x126, 0x128, 0x12A, 0x12C, 0x12E, 0x130, 0x13A, 0x13E, 0x136, 0x138, 0x13C];

                // CPU Fan 0x140
                // PUMP Fan 0x142
                // Chipset Fan 0x144
                // EZ-Conn 0x146
                // NOTHING
                // NOTHING
                // NOTHING
                // NOTHING
                // NOTHING
                // SYS Fan 7 0x152
                // SYS Fan 1 0x15E
                // SYS Fan 2 0x15C
                // SYS Fan 3 0x15A
                // SYS Fan 4 0x158
                // SYS Fan 5 0x156
                // SYS Fan 6 0x154
                _fanRpmRegister = [0x140, 0x142, 0x144, 0x146, 0x148, 0x14A, 0x14C, 0x14E, 0x150, 0x152, 0x15E, 0x15C, 0x15A, 0x158, 0x156, 0x154];

                // initialize
                const ushort initRegisterNct6687DR = 0x180;
                if (_register.TryReadRegister(initRegisterNct6687DR, out byte dataNct6687DR) && (dataNct6687DR & 0x80) == 0)
                {
                    WriteByte(initRegisterNct6687DR, (byte)(dataNct6687DR | 0x80));
                }

                _monitorSources = ReadMonitorSources();
                break;
        }
    }

    public Chip Chip { get; }

    public float?[] Fans { get; } = Array.Empty<float?>();

    public float?[] Temperatures { get; } = Array.Empty<float?>();

    public float?[] Voltages { get; } = Array.Empty<float?>();

    /// <inheritdoc />
    public bool Update(SuperIoReadings readings)
    {
        if (!_isNuvotonVendor)
            return false;

        if (!Mutexes.WaitIsaBus(10))
            return false;

        try
        {
            UpdateSensors(readings);
            return true;
        }
        finally
        {
            Mutexes.ReleaseIsaBus();
        }
    }

    private void UpdateSensors(SuperIoReadings readings)
    {
        DisableIOSpaceLock();

        if (readings.HasFlag(SuperIoReadings.Voltages))
            UpdateVoltages();

        if (readings.HasFlag(SuperIoReadings.Temperatures))
            UpdateTemperatures();

        if (readings.HasFlag(SuperIoReadings.Fans))
            UpdateFans();
    }

    private void UpdateVoltages()
    {
        for (int i = 0; i < Voltages.Length; i++)
        {
            if (!IsVoltageOfItsRegister(i))
                continue;

            if (!_register.TryReadRegister(_voltageRegisters[i], out byte high))
                continue;

            if (Chip is not Chip.NCT6683D and not Chip.NCT6686D and not Chip.NCT6687D and not Chip.NCT6687DR)
            {
                float value = 0.008f * high;
                bool valid = value > 0;

                // check if battery voltage monitor is enabled
                if (_voltageRegisters[i] == _voltageVBatRegister)
                {
                    if (!_register.TryReadRegister(_vBatMonitorControlRegister, out byte batteryControl))
                        continue;

                    _isBatteryMonitored = (batteryControl & 0x01) > 0;
                    valid &= _isBatteryMonitored;
                }

                Voltages[i] = valid ? value : null;
            }
            else
            {
                if (!_register.TryReadRegister((ushort)(_voltageRegisters[i] + 1), out byte low))
                    continue;

                float value = 0.001f * ((16 * high) + (low >> 4));

                Voltages[i] = i switch
                {
                    // 12V
                    0 => value * 12.0f,
                    // 5V
                    1 => value * 5.0f,
                    // DRAM
                    4 => value * 2.0f,
                    _ => value
                };
            }
        }
    }

    private void UpdateTemperatures()
    {
        Log("Updating temperatures.");
        long temperatureSourceMask = 0;
        for (int k = 0; k < _temperaturesSource.Length; k++)
        {
            // NCT6701D reads fixed-source registers before source-selected ones; other chips keep the table order.
            int i = _temperatureReadOrder?[k] ?? k;
            TemperatureSourceData ts = _temperaturesSource[i];
            int value;
            SourceNct67Xxd source;
            float? temperature;

            switch (Chip)
            {
                case Chip.NCT6701D:
                    if (ts.Source is not SourceNct67Xxd configuredSource)
                    {
                        if (ts.Register == 0)
                            Temperatures[i] = null;
                        else if (_register.TryReadRegister(ts.Register, out byte fixedTemperature))
                            Temperatures[i] = DecodeNct6701Temperature(fixedTemperature);

                        break;
                    }

                    source = configuredSource;
                    if (ts.SourceRegister > 0)
                    {
                        if (!_register.TryReadRegister(ts.SourceRegister, out byte rawSource))
                            break;

                        source = (SourceNct67Xxd)rawSource;

                        bool sourceIsMapped = false;
                        for (int j = 0; j < _temperaturesSource.Length; j++)
                        {
                            if (_temperaturesSource[j].Source is SourceNct67Xxd mappedSource && mappedSource == source)
                            {
                                sourceIsMapped = true;
                                break;
                            }
                        }

                        if (!sourceIsMapped)
                            break;
                    }

                    long sourceMask = 1L << (byte)source;
                    if ((temperatureSourceMask & sourceMask) > 0 || ts.Register == 0 ||
                        !_register.TryReadRegister(ts.Register, out byte selectedTemperature))
                    {
                        break;
                    }

                    temperature = DecodeNct6701Temperature(selectedTemperature);
                    if (!temperature.HasValue)
                        break;

                    temperatureSourceMask |= sourceMask;
                    for (int j = 0; j < Temperatures.Length; j++)
                    {
                        if (_temperaturesSource[j].Source is SourceNct67Xxd targetSource && targetSource == source)
                            Temperatures[j] = temperature;
                    }

                    break;

                case Chip.NCT610XD:
                    if (_register.TryReadRegister(ts.Register, out byte integer610) &&
                        _register.TryReadRegister(ts.HalfRegister, out byte fractional610))
                    {
                        Temperatures[i] = (sbyte)integer610 + 0.5f * ((fractional610 >> ts.HalfBit) & 0x1);
                    }

                    break;

                case Chip.NCT6687D:
                case Chip.NCT6687DR:
                case Chip.NCT6686D:
                case Chip.NCT6683D:
                    if (!IsMixedVoltage(ts.Register) && TryReadPair(ts.Register, out byte integer668X, out byte fractional668X))
                        Temperatures[i] = (sbyte)integer668X + 0.5f * (fractional668X >> 7);

                    break;

                case Chip.NCT6791D:
                case Chip.NCT6792D:
                case Chip.NCT6793D:
                case Chip.NCT6795D:
                case Chip.NCT6796D:
                case Chip.NCT6796DR:
                case Chip.NCT6796DS:
                case Chip.NCT6797D:
                case Chip.NCT6798D:
                case Chip.NCT6799D:
                case Chip.NCT5585D:
                    if (_temperaturesSource[i].Register == 0)
                    {
                        Log("Temperature register {0} skipped, address 0.", i);
                        continue;
                    }

                    if (!_register.TryReadRegister(ts.Register, out byte integer679X))
                        break;

                    value = (sbyte)integer679X << 1;
                    Log("Temperature register {0} at 0x{1:X3} value (integer): {2}/2", i, ts.Register, value);
                    if (_temperaturesSource[i].HalfBit > 0)
                    {
                        if (!_register.TryReadRegister(ts.HalfRegister, out byte fractional679X))
                            break;

                        value |= (fractional679X >> ts.HalfBit) & 0x1;
                        Log("Temperature register {0} value updated from 0x{1:X3} (fractional): {2}/2", i, ts.HalfRegister, value);
                    }

                    if (ts.SourceRegister > 0)
                    {
                        if (!_register.TryReadRegister(ts.SourceRegister, out byte source679X))
                            break;

                        source = (SourceNct67Xxd)(source679X & 0x1F);
                        Log("Temperature register {0} source at 0x{1:X3}: {2:G} ({2:D})", i, ts.SourceRegister, source);
                    }
                    else
                    {
                        source = (SourceNct67Xxd)ts.Source;
                        Log("Temperature register {0} source register is 0, source set to: {1:G} ({1:D})", i, source);
                    }

                    // Skip reading when already filled, because later values are without fractional
                    if ((temperatureSourceMask & (1L << (byte)source)) > 0)
                    {
                        Log("Temperature register {0} discarded, because source seen before.", i);
                        continue;
                    }

                    temperature = 0.5f * value;
                    Log("Temperature register {0} final temperature: {1}.", i, temperature);
                    if (temperature is > 125 or < -55)
                    {
                        temperature = null;
                        Log("Temperature register {0} discarded: Out of range.", i);
                    }
                    else
                    {
                        temperatureSourceMask |= 1L << (byte)source;
                        Log("Temperature register {0} accepted.", i);
                    }

                    for (int j = 0; j < Temperatures.Length; j++)
                    {
                        if ((SourceNct67Xxd)_temperaturesSource[j].Source == source)
                        {
                            Temperatures[j] = temperature;
                            Log("Temperature register {0}, value from source {1:G} ({1:D}), written at position {2}.", i, _temperaturesSource[j].Source, j);
                        }
                    }

                    break;

                default:
                    if (!_register.TryReadRegister(ts.Register, out byte integer))
                        break;

                    value = (sbyte)integer << 1;
                    if (ts.HalfBit > 0)
                    {
                        if (!_register.TryReadRegister(ts.HalfRegister, out byte fractional))
                            break;

                        value |= (fractional >> ts.HalfBit) & 0x1;
                    }

                    if (!_register.TryReadRegister(ts.SourceRegister, out byte rawTemperatureSource))
                        break;

                    // Bit 7 says that the fan may stop (as in Linux' nct6775).
                    source = (SourceNct67Xxd)(rawTemperatureSource & 0x1F);
                    temperatureSourceMask |= 1L << (byte)source;

                    temperature = 0.5f * value;
                    if (temperature is > 125 or < -55)
                        temperature = null;

                    for (int j = 0; j < Temperatures.Length; j++)
                    {
                        if ((SourceNct67Xxd)_temperaturesSource[j].Source == source)
                            Temperatures[j] = temperature;
                    }

                    break;
            }
        }

        for (int i = 0; i < _temperaturesSource.Length; i++)
        {
            TemperatureSourceData ts = _temperaturesSource[i];
            if (!ts.AlternateRegister.HasValue)
            {
                Log("Alternate temperature register for temperature {0}, {1:G} ({1:D}), skipped, because address is null.", i, ts.Source);
                continue;
            }

            if ((temperatureSourceMask & (1L << (byte)(SourceNct67Xxd)ts.Source)) > 0)
            {
                Log("Alternate temperature register for temperature {0}, {1:G} ({1:D}), at 0x{2:X3} skipped, because value already set.", i, ts.Source, ts.AlternateRegister.Value);
                continue;
            }

            if (!_register.TryReadRegister(ts.AlternateRegister.Value, out byte alternateTemperature))
                continue;

            float? temperature = (sbyte)alternateTemperature;
            Log("Alternate temperature register for temperature {0}, {1:G} ({1:D}), at 0x{2:X3} final temperature: {3}.", i, ts.Source, ts.AlternateRegister.Value, temperature);

            if (temperature is > 125 or <= 0)
            {
                temperature = null;
                Log("Alternate Temperature register for temperature {0}, {1:G} ({1:D}), discarded: Out of range.", i, ts.Source);
            }

            Temperatures[i] = temperature;
        }
    }

    private void UpdateFans()
    {
        void Update13BitFan(int i, byte low, byte high)
        {
            // No fan plugged in OR fan is at 0 RPM
            if (Chip is Chip.NCT6687D && high == 0xFF && low == 0xF8)
            {
                Fans[i] = 0;
                return;
            }

            int count = (high << 5) | (low & 0x1F);
            if (count < _maxFanCount)
            {
                if (count >= _minFanCount)
                {
                    Fans[i] = 1.35e6f / count;
                }
                else
                {
                    Fans[i] = null;
                }
            }
            else
            {
                Fans[i] = 0;
            }
        }

        var fcrList = _fanCountRegister?.ToList() ?? new List<ushort>();

        for (int i = 0; i < Fans.Length; i++)
        {
            if (Chip is not Chip.NCT6683D and not Chip.NCT6686D and not Chip.NCT6687D and not Chip.NCT6687DR)
            {
                if (_fanCountRegister != null)
                {
                    if (TryReadPair(_fanCountRegister[i], out byte high, out byte low))
                        Update13BitFan(i, low, high);
                }
                else
                {
                    if (!TryReadPair(_fanRpmRegister[i], out byte high, out byte low))
                        continue;

                    int value = (high << 8) | low;

                    Fans[i] = value > _minFanRpm ? value : 0;
                }
            }
            else
            {
                if (!TryReadPair(_fanRpmRegister[i], out byte high, out byte low))
                    continue;

                //13-bit fan ?
                if (fcrList.Contains(_fanRpmRegister[i]))
                {
                    Update13BitFan(i, low, high);
                }
                else
                {
                    Fans[i] = (high << 8) | low;
                }
            }
        }
    }

    private bool IsNct668X => Chip is Chip.NCT6683D or Chip.NCT6686D or Chip.NCT6687D or Chip.NCT6687DR;

    private bool HasMixedChannels => Chip is Chip.NCT6683D or Chip.NCT6686D;

    /// <summary>
    /// Whether the firmware set one of the mixed channels to a voltage: to a supply of the chip or to one of its voltage inputs.
    /// </summary>
    private bool IsMixedVoltage(ushort register)
    {
        int channel = (register - 0x100) / 2;
        return HasMixedChannels && channel < NCT668X_MIXED_CHANNELS && _monitorSources[channel] is >= 0x60 and <= 0x76;
    }

    private byte[] ReadMonitorSources()
    {
        byte[] sources = new byte[NCT668X_MONITOR_CHANNELS];
        if (!Mutexes.WaitIsaBus(100))
            return sources;

        try
        {
            for (int i = 0; i < sources.Length; i++)
                sources[i] = _register.TryReadRegister((ushort)(NCT668X_MONITOR_CONFIG_REG + i), out byte source) ? (byte)(source & 0x7F) : (byte)0;
        }
        finally
        {
            Mutexes.ReleaseIsaBus();
        }

        return sources;
    }

    /// <summary>
    /// CapFrameX.Service.Monitoring sets the last five channels of the NCT668X to the chip's own supplies before it reads them.
    /// CapFrameX leaves the configuration of the firmware alone and reads such a channel only if it is set that way. A mixed
    /// channel is a voltage only where the firmware made it one.
    /// </summary>
    private bool IsVoltageOfItsRegister(int index)
    {
        if (!IsNct668X || index < 9)
            return true;

        if (index >= NCT668X_FIRST_MIXED_VOLTAGE)
            return IsMixedVoltage(_voltageRegisters[index]);

        int channel = (_voltageRegisters[index] - 0x100) / 2;
        return channel < _monitorSources.Length && _monitorSources[channel] == index switch
        {
            9 => 0x63, // VTT
            10 => 0x65, // VREF
            11 => 0x61, // VSB
            12 => 0x62, // AVSB
            13 => 0x64, // VBAT
            _ => 0
        };
    }

    /// <inheritdoc />
    public bool IsVoltageMeasured(int index) => IsVoltageOfItsRegister(index) && (_isBatteryMonitored || _voltageRegisters[index] != _voltageVBatRegister);

    /// <inheritdoc />
    public SuperIoSource GetTemperatureSource(int index)
    {
        if (index < 0 || index >= Temperatures.Length)
            return SuperIoSource.Unknown;

        if (IsNct668X)
        {
            int channel = (_temperaturesSource[index].Register - 0x100) / 2;
            return channel < _monitorSources.Length ? GetNct668XSource(_monitorSources[channel]) : SuperIoSource.Unknown;
        }

        return _temperaturesSource[index].Source is { } source ? GetNct67XXSource(source.ToString()) : SuperIoSource.Unknown;
    }

    private static SuperIoSource GetNct67XXSource(string name) => name switch
    {
        "PECI_0" => new SuperIoSource(name, SuperIoSourceKind.Processor),
        "CPUTIN" => new SuperIoSource(name, SuperIoSourceKind.ProcessorSocket),
        "SYSTIN" or "SYSTIN0" => new SuperIoSource(name, SuperIoSourceKind.Board),
        "TSENSOR" => new SuperIoSource(name, SuperIoSourceKind.Thermistor),
        "PCH_CHIP_TEMP" => new SuperIoSource(name, SuperIoSourceKind.Chipset),
        _ when name.StartsWith("AUXTIN", StringComparison.Ordinal) || name.StartsWith("SYSTIN", StringComparison.Ordinal) => new SuperIoSource(name, SuperIoSourceKind.Thermistor),
        _ when name.StartsWith("AGENT", StringComparison.Ordinal) => new SuperIoSource(name, SuperIoSourceKind.Memory),
        _ => new SuperIoSource(name, SuperIoSourceKind.Internal)
    };

    // The values the monitoring channels of the NCT668X can be set to.
    private static SuperIoSource GetNct668XSource(byte source) => source switch
    {
        0x01 => new SuperIoSource("Local", SuperIoSourceKind.Board),
        >= 0x02 and <= 0x07 => new SuperIoSource($"Diode {(source - 2) % 3}", SuperIoSourceKind.Thermistor),
        >= 0x08 and <= 0x0A => new SuperIoSource($"Thermistor {source - 0x08 + 14}", SuperIoSourceKind.Thermistor),
        >= 0x0B and <= 0x18 => new SuperIoSource($"Thermistor {source - 0x0B}", SuperIoSourceKind.Thermistor),
        0x20 => new SuperIoSource("PECI 0.0", SuperIoSourceKind.Processor),
        0x31 => new SuperIoSource("PCH Chip", SuperIoSourceKind.Chipset),
        >= 0x34 and <= 0x37 => new SuperIoSource($"PCH DIMM {source - 0x34}", SuperIoSourceKind.Memory),
        >= 0x3E and <= 0x41 => new SuperIoSource($"DIMM {source - 0x3E}", SuperIoSourceKind.Memory),
        0x42 => new SuperIoSource("AMD TSI", SuperIoSourceKind.Processor),
        0 => SuperIoSource.Unknown,
        _ => new SuperIoSource($"Source 0x{source:X2}", SuperIoSourceKind.Internal)
    };

    private bool TryReadPair(ushort address, out byte high, out byte low)
    {
        low = 0;
        return _register.TryReadRegister(address, out high) &&
               _register.TryReadRegister((ushort)(address + 1), out low);
    }

    /// <inheritdoc />
    public void Close()
    {
        _register.Close();
        _lpcPort.Close();
    }

    public string GetReport()
    {
        StringBuilder r = new();

        r.AppendLine("LPC " + GetType().Name);
        r.AppendLine();
        r.Append("Chip Id: 0x");
        r.AppendLine(Chip.ToString("X"));
        r.Append("Chip Revision: 0x");
        r.AppendLine(_revision.ToString("X", CultureInfo.InvariantCulture));
        r.Append("Base Address: 0x");
        r.AppendLine(_port.ToString("X4", CultureInfo.InvariantCulture));
        r.AppendLine();

        if (!Mutexes.WaitIsaBus(100))
            return r.ToString();

        ushort[] addresses =
        {
            0x000,
            0x010,
            0x020,
            0x030,
            0x040,
            0x050,
            0x060,
            0x070,
            0x0F0,
            0x100,
            0x110,
            0x120,
            0x130,
            0x140,
            0x150,
            0x200,
            0x210,
            0x220,
            0x230,
            0x240,
            0x250,
            0x260,
            0x300,
            0x320,
            0x330,
            0x340,
            0x360,
            0x400,
            0x410,
            0x420,
            0x440,
            0x450,
            0x460,
            0x480,
            0x490,
            0x4B0,
            0x4C0,
            0x4F0,
            0x500,
            0x550,
            0x560,
            0x600,
            0x610,
            0x620,
            0x630,
            0x640,
            0x650,
            0x660,
            0x670,
            0x700,
            0x710,
            0x720,
            0x730,
            0x800,
            0x820,
            0x830,
            0x840,
            0x900,
            0x920,
            0x930,
            0x940,
            0x960,
            0xA00,
            0xA10,
            0xA20,
            0xA30,
            0xA40,
            0xA50,
            0xA60,
            0xA70,
            0xB00,
            0xB10,
            0xB20,
            0xB30,
            0xB50,
            0xB60,
            0xB70,
            0xC00,
            0xC10,
            0xC20,
            0xC30,
            0xC50,
            0xC60,
            0xC70,
            0xD00,
            0xD10,
            0xD20,
            0xD30,
            0xD50,
            0xD60,
            0xE00,
            0xE10,
            0xE20,
            0xE30,
            0xF00,
            0xF10,
            0xF20,
            0xF30,
            0x8040,
            0x80F0
        };

        r.AppendLine("Hardware Monitor Registers");
        r.AppendLine();
        r.AppendLine("        00 01 02 03 04 05 06 07 08 09 0A 0B 0C 0D 0E 0F");
        r.AppendLine();

        if (Chip is not Chip.NCT6683D and not Chip.NCT6686D and not Chip.NCT6687D and not Chip.NCT6687DR)
        {
            foreach (ushort address in addresses)
            {
                r.Append(" ");
                r.Append(address.ToString("X4", CultureInfo.InvariantCulture));
                r.Append("  ");
                for (ushort j = 0; j <= 0xF; j++)
                {
                    r.Append(" ");
                    r.Append(_register.ReadRegister((ushort)(address | j)).ToString("X2", CultureInfo.InvariantCulture));
                }

                r.AppendLine();
            }
        }
        else
        {
            for (int i = 0; i <= 0xFF; i++)
            {
                r.Append(" ");
                r.Append((i << 4).ToString("X4", CultureInfo.InvariantCulture));
                r.Append("  ");
                for (int j = 0; j <= 0xF; j++)
                {
                    ushort address = (ushort)(i << 4 | j);
                    r.Append(" ");
                    r.Append(_register.ReadRegister(address).ToString("X2", CultureInfo.InvariantCulture));
                }

                r.AppendLine();
            }
        }

        r.AppendLine();

        Mutexes.ReleaseIsaBus();

        return r.ToString();
    }

    private byte ReadByte(ushort address)
    {
        if (!_register.TryReadRegister(address, out byte value))
            throw new IOException($"Could not read Super I/O register 0x{address:X4}.");

        return value;
    }

    private void WriteByte(ushort address, byte value)
    {
        _register.WriteRegister(address, value);
    }

    private bool IsNuvotonVendor()
    {
        return Chip is Chip.NCT6683D or Chip.NCT6686D or Chip.NCT6687D or Chip.NCT6687DR or Chip.NCT6701D ||
               (_register.TryReadRegister(VENDOR_ID_HIGH_REGISTER, out byte high) &&
                _register.TryReadRegister(VENDOR_ID_LOW_REGISTER, out byte low) &&
                ((high << 8) | low) == NUVOTON_VENDOR_ID);
    }

    private void DisableIOSpaceLock()
    {
        if (Chip is not Chip.NCT6791D and
            not Chip.NCT6792D and
            not Chip.NCT6792DA and
            not Chip.NCT6793D and
            not Chip.NCT6795D and
            not Chip.NCT6796D and
            not Chip.NCT6796DR and
            not Chip.NCT6796DS and
            not Chip.NCT6797D and
            not Chip.NCT6798D and
            not Chip.NCT6799D and
            not Chip.NCT6701D and
            not Chip.NCT5585D)
        {
            return;
        }

        // the lock is disabled already if the vendor ID can be read
        if (IsNuvotonVendor())
            return;

        _lpcPort.WinbondNuvotonFintekEnter();
        _lpcPort.NuvotonDisableIOSpaceLock();
        _lpcPort.WinbondNuvotonFintekExit();
    }

    private static float? DecodeNct6701Temperature(byte rawTemperature)
    {
        return rawTemperature is 0x00 or 0xA0 or (>= 0x7E and <= 0x80)
            ? null
            : (sbyte)rawTemperature;
    }

    [Conditional("DEBUG_LOG"), Conditional("NCT677X_DEBUG_LOG")]
    private static void Log(string format, params object[] args)
    {
        Debug.WriteLine(string.Format(CultureInfo.InvariantCulture, format, args));
    }

    private readonly struct TemperatureSourceData(Enum source, ushort register, ushort halfRegister = 0, int halfBit = -1, ushort sourceRegister = 0, ushort? alternateRegister = null)
    {
        public readonly Enum Source = source;
        public readonly ushort Register = register;
        public readonly ushort HalfRegister = halfRegister;
        public readonly int HalfBit = halfBit;
        public readonly ushort SourceRegister = sourceRegister;
        public readonly ushort? AlternateRegister = alternateRegister;
    }

    [SuppressMessage("ReSharper", "InconsistentNaming")]
    private enum SourceNct6771F : byte
    {
        SYSTIN = 1,
        CPUTIN = 2,
        AUXTIN = 3,
        PECI_0 = 5
    }

    [SuppressMessage("ReSharper", "InconsistentNaming")]
    private enum SourceNct6776F : byte
    {
        SYSTIN = 1,
        CPUTIN = 2,
        AUXTIN = 3,
        PECI_0 = 12
    }

    [SuppressMessage("ReSharper", "InconsistentNaming")]
    private enum SourceNct67Xxd : byte
    {
        SYSTIN = 1,
        CPUTIN = 2,
        AUXTIN0 = 3,
        AUXTIN1 = 4,
        AUXTIN2 = 5,
        AUXTIN3 = 6,
        AUXTIN4 = 7,
        TSENSOR = 10,
        SMBUSMASTER0 = 8,
        SMBUSMASTER1 = 9,
        RESERVED_1 = 10,
        RESERVED_2 = 11,
        RESERVED_3 = 12,
        RESERVED_4 = 13,
        RESERVED_5 = 14,
        RESERVED_6 = 15,
        PECI_0 = 16,
        PECI_1 = 17,
        PCH_CHIP_CPU_MAX_TEMP = 18,
        PCH_CHIP_TEMP = 19,
        PCH_CPU_TEMP = 20,
        PCH_MCH_TEMP = 21,
        AGENT0_DIMM0 = 22,
        AGENT0_DIMM1 = 23,
        AGENT1_DIMM0 = 24,
        AGENT1_DIMM1 = 25,
        BYTE_TEMP0 = 26,
        BYTE_TEMP1 = 27,
        PECI_0_CAL = 28,
        PECI_1_CAL = 29,
        RESERVED_7 = 30,
        VIRTUAL_TEMP = 31,
        SPARE_TEMP = 32,
        SPARE_TEMP2 = 33,
        AUXTIN5 = 34,
    }

    [SuppressMessage("ReSharper", "InconsistentNaming")]
    private enum SourceNct610X : byte
    {
        CPUTIN = 1,
        AUXTIN = 2,
        SYSTIN0 = 3,
        SYSTIN1 = 4,
        SYSTIN2 = 5,
        SYSTIN3 = 6,
        PECI_0 = 12
    }
}
