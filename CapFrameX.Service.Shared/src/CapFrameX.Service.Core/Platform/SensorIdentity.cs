namespace CapFrameX.Service.Core.Platform;

/// <summary>
/// The names a sensor is found by on another machine or after an update: device, type and sensor, as CapFrameX 1.x writes
/// them into captures and designs (<c>SensorIdentifierHelper</c>).
/// </summary>
public static class SensorIdentity
{
    // The note behind the name of a mainboard sensor whose meaning is estimated. New board tables can confirm the name, and what
    // somebody chose has to find the sensor again. The names of a board are unique without the note.
    private const string EstimateNote = " (est.)";

    /// <summary>The names: <c>{device}/{type}/{sensor}</c>.</summary>
    /// <param name="hardwareName">The device.</param>
    /// <param name="type">What the sensor measures.</param>
    /// <param name="sensorName">The sensor.</param>
    public static string Names(string hardwareName, string type, string sensorName)
    {
        ArgumentNullException.ThrowIfNull(type);

        return $"{hardwareName}/{type.ToLowerInvariant()}/{WithoutNote(sensorName)}";
    }

    /// <summary>The names of a sensor of the catalogue.</summary>
    /// <param name="sensor">The sensor.</param>
    public static string Names(SensorDescriptor sensor)
    {
        ArgumentNullException.ThrowIfNull(sensor);

        return Names(sensor.HardwareName, sensor.Type, sensor.Name);
    }

    /// <summary>A sensor's name without the note that it is an estimate.</summary>
    /// <param name="sensorName">The name.</param>
    public static string WithoutNote(string sensorName)
    {
        ArgumentNullException.ThrowIfNull(sensorName);

        return sensorName.EndsWith(EstimateNote, StringComparison.Ordinal) ? sensorName[..^EstimateNote.Length] : sensorName;
    }
}
