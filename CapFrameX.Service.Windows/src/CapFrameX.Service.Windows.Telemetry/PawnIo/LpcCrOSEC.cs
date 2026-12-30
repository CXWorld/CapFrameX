using System;
using CapFrameX.Service.Monitoring.KernelDriver;

namespace CapFrameX.Service.Monitoring.PawnIo;

internal class LpcCrOSEc : IChromeOsEc
{
    private readonly PawnIo _pawnIO = PawnIo.LoadModuleFromResource(typeof(LpcCrOSEc).Assembly, "CapFrameX.Service.Monitoring.Resources.PawnIO.LpcCrOSEC.bin");

    public bool TryEcCommand(int version, int command, int outsize, int insize, byte[] data, out byte[] response)
    {
        response = [];

        long[] inArray = new long[38];
        inArray[0] = version;
        inArray[1] = command;
        inArray[2] = outsize;
        inArray[3] = insize;

        // Start packing data into inArray at the 4th long (8 bytes)
        Buffer.BlockCopy(data, 0, inArray, 4 * 8, data.Length);

        try
        {
            long[] outArray = _pawnIO.Execute("ioctl_ec_command", inArray, 1 + (int)Math.Ceiling(insize / 8.0));
            if (outArray[0] < 0)
            {
                return false;
            }

            response = new byte[insize];
            Buffer.BlockCopy(outArray, 8, response, 0, insize);

            return true;
        }
        catch
        {
            return false;
        }
    }

    public bool TryReadMemmap(byte offset, byte bytes, out byte[] data)
    {
        data = [];

        try
        {
            long[] inArray = [offset, bytes];
            long[] outArray = new long[(int)Math.Ceiling(bytes / 8.0)];

            // Execute returns zeros without an error, which would be 16 sensors of -73 °C.
            if (_pawnIO.ExecuteHr("ioctl_ec_readmem", inArray, 2, outArray, (uint)outArray.Length, out uint count) != 0 || count != outArray.Length)
                return false;

            data = new byte[bytes];
            Buffer.BlockCopy(outArray, 0, data, 0, bytes);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void Close() => _pawnIO.Close();

    public void Dispose() => Close();
}
