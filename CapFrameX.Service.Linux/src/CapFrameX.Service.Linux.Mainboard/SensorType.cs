namespace CapFrameX.Service.Monitoring.Hardware;

/// <summary>
/// What an input of a monitoring chip measures. The hardware library has more types, in a file that brings its whole object model along; these are the
/// ones its tables and names speak of.
/// </summary>
internal enum SensorType
{
    Voltage,
    Current,
    Power,
    Temperature,
    Fan,
    Flow,
}
