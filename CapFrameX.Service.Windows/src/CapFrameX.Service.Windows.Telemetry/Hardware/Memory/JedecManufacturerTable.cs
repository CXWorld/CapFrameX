// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

using System;
using System.Collections.Generic;
using System.Reflection;
using BlackSharp.Hardware.Memory.Hardware;

namespace CapFrameX.Service.Monitoring.Hardware.Memory;

/// <summary>
/// The JEP106 vendor table the DIMM names are decoded with, shared with the brand resolution of
/// SMBIOS module IDs, so both name a vendor alike. It is BlackSharp.Hardware.Memory's generated table,
/// which the library keeps internal (<c>BlackSharp.Hardware.Memory.Generated.JEP106ManufacturerMapping</c>)
/// and which is therefore bound once by name, plus the entries the library lost (<see cref="Supplement"/>).
/// </summary>
public static class JedecManufacturerTable
{
    private const string MappingTypeName = "BlackSharp.Hardware.Memory.Generated.JEP106ManufacturerMapping";

    private delegate bool TryGetBankNameHandler(int bank, byte code, out string name);

    private static readonly TryGetBankNameHandler LibraryTable = Bind();

    /// <summary>
    /// JEP106 entries that the table of BlackSharp.Hardware.Memory 1.0.4 (generated from JEP106BP) lacks
    /// although RAMSPDToolkit 1.6.4 (JEP106BN) had them. All have long names, presumably wrapped in the
    /// PDF the table is generated from. JedecManufacturerTableTest fails once the library knows one of
    /// them; remove it here then.
    /// </summary>
    internal static readonly IReadOnlyDictionary<(int Bank, byte Code), string> Supplement = new Dictionary<(int Bank, byte Code), string>
    {
        [(7, 0xD3)] = "Silicon Power Computer & Communications",
        [(8, 0xE9)] = "High Bridge Solutions Industria Eletronica",
        [(9, 0x6D)] = "Guangzhou Si Nuo Electronic Technology.",
        [(9, 0xCE)] = "Cal-Comp Industria de Semicondutores",
        [(10, 0x1F)] = "Shenzhen City Futian District Qing Xuan Tong Computer Trading Firm",
        [(11, 0x25)] = "Shenzhen Qianhai Weishengda Electronic Commerce Company Ltd",
        [(11, 0x92)] = "Guangzhou Xinyi Heng Computer Trading Firm",
    };

    /// <summary>
    /// Gets whether the library's table was found. False after a library update renamed it; every lookup
    /// then finds only the supplement.
    /// </summary>
    internal static bool IsLibraryTableBound => LibraryTable != null;

    /// <summary>
    /// Looks up the vendor of a manufacturer code in its bank. Banks are numbered from 1, the code
    /// includes its odd parity bit, as SPD stores it.
    /// </summary>
    public static bool TryGetName(int bank, byte code, out string name)
    {
        name = null;

        if (TryGetLibraryName(bank, code, out name))
            return true;

        return Supplement.TryGetValue((bank, code), out name);
    }

    /// <summary>
    /// Looks up a JEDEC module manufacturer ID as SPD and SMBIOS store it: the number of continuation
    /// codes in the low byte, the manufacturer code in the high byte, both with their odd parity bit.
    /// </summary>
    public static bool TryGetName(ushort moduleManufacturerId, out string name)
    {
        name = null;

        return moduleManufacturerId != 0
            && TryGetName((moduleManufacturerId & 0x7F) + 1, (byte)(moduleManufacturerId >> 8), out name);
    }

    internal static bool TryGetLibraryName(int bank, byte code, out string name)
    {
        name = null;

        try
        {
            return LibraryTable != null && LibraryTable(bank, code, out name) && !string.IsNullOrWhiteSpace(name);
        }
        catch (Exception)
        {
            name = null;
            return false;
        }
    }

    private static TryGetBankNameHandler Bind()
    {
        try
        {
            MethodInfo method = typeof(MemoryHardware).Assembly
                .GetType(MappingTypeName, throwOnError: false)?
                .GetMethod("TryGetBankName", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                    null, [typeof(int), typeof(byte), typeof(string).MakeByRefType()], null);

            return method == null || method.ReturnType != typeof(bool)
                ? null
                : (TryGetBankNameHandler)Delegate.CreateDelegate(typeof(TryGetBankNameHandler), method, throwOnBindFailure: false);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
