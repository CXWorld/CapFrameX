// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at http://mozilla.org/MPL/2.0/.
// Copyright (C) LibreHardwareMonitor and Contributors.
// All Rights Reserved.

namespace CapFrameX.Service.Monitoring.Hardware.Motherboard;

/// <summary>
/// The mainboard as the SMBIOS names it.
/// </summary>
/// <param name="Manufacturer">The maker, Unknown if the tables do not know it.</param>
/// <param name="Model">The model, Unknown if the tables do not know it.</param>
/// <param name="ProductName">The model as the board reports it, never null.</param>
internal sealed record MainboardIdentity(Manufacturer Manufacturer, Model Model, string ProductName)
{
    public static MainboardIdentity From(SMBios smBios)
    {
        BaseBoardInformation board = smBios?.Board;
        return Create(board?.ManufacturerName, board?.ProductName);
    }

    public static MainboardIdentity Create(string manufacturerName, string productName)
    {
        manufacturerName ??= string.Empty;
        productName ??= string.Empty;
        return new MainboardIdentity(Identification.GetManufacturer(manufacturerName), Identification.GetModel(productName), productName);
    }
}
