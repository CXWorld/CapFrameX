namespace CapFrameX.Service.Monitoring.Hardware.Motherboard;

/// <summary>
/// The mainboard as its firmware names it. Stands in for the record of the same name in the hardware library, which also reads the
/// SMBIOS itself; on Linux the kernel has done that (<c>/sys/class/dmi/id</c>).
/// </summary>
/// <param name="Manufacturer">The maker, Unknown if the tables do not know it.</param>
/// <param name="Model">The model, Unknown if the tables do not know it.</param>
/// <param name="ProductName">The model as the board reports it, never null.</param>
internal sealed record MainboardIdentity(Manufacturer Manufacturer, Model Model, string ProductName)
{
    public static MainboardIdentity Create(string manufacturerName, string productName)
    {
        manufacturerName ??= string.Empty;
        productName ??= string.Empty;

        return new MainboardIdentity(Identification.GetManufacturer(manufacturerName), Identification.GetModel(productName), productName);
    }
}
