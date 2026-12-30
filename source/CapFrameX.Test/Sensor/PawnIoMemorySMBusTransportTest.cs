using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using BlackSharp.Hardware.Memory.Access;
using BlackSharp.Hardware.Memory.Enums;
using BlackSharp.Hardware.Memory.Hardware;
using BlackSharp.Hardware.Memory.Models;
using LibreHardwareMonitor.Hardware.Memory;
using LibreHardwareMonitor.PawnIo.Memory;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MemoryType = BlackSharp.Hardware.Memory.Enums.MemoryType;

namespace CapFrameX.Test.Sensor
{
    /// <summary>
    /// The PawnIO SMBus transport against a simulated bus: an i801 controller with two DDR4 modules whose
    /// EE1004 EEPROMs share one SPD page, in slots 1 and 3, and an NCT6798 beside it; and an AMD PIIX4
    /// controller, which reads the SPD without block reads. Every full SPD read ends on page 1; until the transport offered the receive
    /// byte, the library could not select page 0 again, and only the first start after a power cycle found
    /// the modules.
    /// </summary>
    [TestClass]
    public class PawnIoMemorySMBusTransportTest
    {
        private const string PartNumber = "CP32G4DFRA32A.C16FF";

        [TestMethod]
        public void ReceiveByteIsAReadWithoutACommandByteAndANackIsAMissingDevice()
        {
            var i801 = SimulatedModule.I801(0x51);
            var nct = SimulatedModule.Nct6798();
            var transport = Transport(i801, nct);

            Assert.IsTrue(transport.TryReceiveByte(0, 0x36, out _, out MemoryAccessError error), error.ToString());
            CollectionAssert.AreEqual(new long[] { 0x36, 1, 0, 1 }, i801.Transfers.Last());

            // The Read Page Address does not acknowledge while page 1 is selected.
            i801.Page = 1;
            Assert.IsFalse(transport.TryReceiveByte(0, 0x36, out _, out error));
            Assert.AreEqual(MemoryAccessErrorKind.DeviceMissing, error.Kind);

            // The NCT6793 module refuses the protocol.
            Assert.IsFalse(transport.TryReceiveByte(1, 0x36, out _, out error));
            Assert.AreEqual(MemoryAccessErrorKind.Unsupported, error.Kind);

            Assert.IsFalse(transport.TryReceiveByte(2, 0x36, out _, out error));
            Assert.AreEqual(MemoryAccessErrorKind.InvalidRequest, error.Kind);
            Assert.IsFalse(transport.TryReceiveByte(0, 0x80, out _, out error));
            Assert.AreEqual(MemoryAccessErrorKind.InvalidRequest, error.Kind);
        }

        [TestMethod]
        public void Ddr4ModulesLeftOnTheUpperSpdPageAreFound()
        {
            var i801 = SimulatedModule.I801(0x51, 0x53);
            i801.Page = 1;

            AssertFindsBothModules(Discover(i801, SimulatedModule.Nct6798()));
            Assert.AreEqual(0, i801.Page);
            Assert.AreEqual(0, i801.SpdWrites, "the discovery must never write an SPD EEPROM");
        }

        [TestMethod]
        public void EveryLaterStartFindsTheDdr4ModulesAgain()
        {
            // The first start after a power cycle: page 0.
            var i801 = SimulatedModule.I801(0x51, 0x53);
            var nct = SimulatedModule.Nct6798();

            AssertFindsBothModules(Discover(i801, nct));

            // The library reads the part number on page 1 and leaves it selected; the group selects page 0
            // again, as other programs that read the SPD expect it until the next power cycle.
            Assert.AreEqual(0, i801.Page);

            // The next start builds a new transport and provider on the same bus.
            AssertFindsBothModules(Discover(i801, nct));
            Assert.AreEqual(0, i801.Page);
            Assert.AreEqual(0, i801.SpdWrites, "the discovery must never write an SPD EEPROM");
        }

        [TestMethod]
        public void OnAnAmdPiix4EveryStartFindsTheDdr4ModulesWithoutBlockReads()
        {
            // AM4 systems: the PIIX4 module transfers at most a word, so the library reads the SPD through
            // byte and word reads instead of I2C block reads. A start on page 1, then the next start.
            var piix4 = SimulatedModule.Piix4(0x51, 0x53);
            piix4.Page = 1;

            AssertFindsBothModules(Discover(piix4));
            Assert.AreEqual(0, piix4.Page);
            AssertFindsBothModules(Discover(piix4));
            Assert.AreEqual(0, piix4.Page);

            Assert.IsTrue(piix4.Transfers.Any(transfer => transfer[3] == 1), "the page is read through a receive byte");
            Assert.IsFalse(piix4.Transfers.Any(transfer => transfer[3] == 8), "PIIX4 has no I2C block read");
            Assert.AreEqual(0, piix4.SpdWrites, "the discovery must never write an SPD EEPROM");
        }

        [TestMethod]
        public void PageZeroCountsAsSelectedWhenTheEepromSwitchesButRefusesTheDataByte()
        {
            var i801 = SimulatedModule.I801(0x51, 0x53);
            i801.Page = 1;
            i801.NacksSelectorData = true;
            var nct = SimulatedModule.Nct6798();
            PawnIoMemorySMBusTransport transport = Transport(i801, nct);

            Assert.IsTrue(transport.SelectFirstSpdPage(0, out MemoryAccessError error), error.ToString());
            Assert.AreEqual(0, i801.Page);
            Assert.AreEqual(0, i801.SpdWrites);

            // No EEPROM answers on the NCT6798, and it has no receive byte to check a page with.
            Assert.IsFalse(transport.SelectFirstSpdPage(1, out _));
        }

        [TestMethod]
        public void ABusTheFirmwareLeftLockedIsFreedAndTheModulesAreFound()
        {
            // ASUS boards with Arrow Lake: every transfer times out from the start of the PC on.
            var i801 = SimulatedModule.I801(0x51, 0x53);
            i801.IsLocked = true;
            Assert.AreEqual(0, Discover(i801).Count, "DDR4 modules found on the locked bus");

            var unlock = new UnlockModule(i801);
            var waits = new List<TimeSpan>();

            Assert.AreEqual(I801FirmwareLockResult.Released, I801FirmwareLock.Release(i801, () => unlock, waits.Add));
            Assert.AreEqual(1, unlock.Transfers);
            Assert.IsTrue(unlock.IsClosed);
            Assert.AreEqual(I801FirmwareLock.ProbeCount - 1, waits.Count);

            AssertFindsBothModules(Discover(i801));
            Assert.AreEqual(0, i801.SpdWrites, "nothing may write an SPD EEPROM");
        }

        [TestMethod]
        public void AFreeBusCostsOneTransferAndNeverLoadsTheUnlockModule()
        {
            // No module answers at the address of the check in the first case, one does in the second.
            foreach (SimulatedModule i801 in new[] { SimulatedModule.I801(0x51, 0x53), SimulatedModule.I801(0x50) })
            {
                Assert.AreEqual(I801FirmwareLockResult.NotLocked, I801FirmwareLock.Release(i801, FailUnlock, FailWait));
                Assert.AreEqual(1, i801.Transfers.Count);
                CollectionAssert.AreEqual(new long[] { 0x50, 1, 0, 2 }, i801.Transfers[0].Take(4).ToArray(), "a byte read of the first SPD address");
            }
        }

        [TestMethod]
        public void ALockTheFirmwareReleasesItselfIsLeftAlone()
        {
            var i801 = SimulatedModule.I801(0x51, 0x53);
            i801.IsLocked = true;

            Assert.AreEqual(I801FirmwareLockResult.NotLocked, I801FirmwareLock.Release(i801, FailUnlock, _ => i801.IsLocked = false));
            Assert.AreEqual(2, i801.Transfers.Count);
        }

        [TestMethod]
        public void ALockThatCannotBeReleasedIsReported()
        {
            var i801 = SimulatedModule.I801(0x51, 0x53);
            i801.IsLocked = true;

            Assert.AreEqual(I801FirmwareLockResult.StillLocked, I801FirmwareLock.Release(i801, () => null, _ => { }), "the module does not load");

            var unlock = new UnlockModule(i801) { ReleasesLock = false };
            Assert.AreEqual(I801FirmwareLockResult.StillLocked, I801FirmwareLock.Release(i801, () => unlock, _ => { }));
            Assert.IsTrue(unlock.IsClosed);

            unlock = new UnlockModule(i801) { Throws = true };
            Assert.ThrowsExactly<InvalidOperationException>(() => I801FirmwareLock.Release(i801, () => unlock, _ => { }));
            Assert.IsTrue(unlock.IsClosed, "the module is closed after a failure as well");
        }

        [TestMethod]
        public void TheUnlockModuleIsEmbeddedAndNotTheCurrentOne()
        {
            byte[] current = ReadModule("SmbusI801.bin");
            byte[] unlock = ReadModule("SmbusI801Unlock.bin");

            // An update of the PawnIO modules must not replace it: newer releases no longer free the bus.
            Assert.AreEqual("C561FD4A2669EC4E52676FDC6905F54EDF70C7308EFC93B4126AD644AC00A319", Convert.ToHexString(SHA256.HashData(unlock)));
            CollectionAssert.AreNotEqual(current, unlock);
        }

        private static byte[] ReadModule(string fileName)
        {
            using Stream stream = typeof(PawnIoMemoryModuleSet).Assembly.GetManifestResourceStream($"LibreHardwareMonitor.Resources.PawnIO.{fileName}");
            Assert.IsNotNull(stream, fileName);

            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            return memory.ToArray();
        }

        private static IPawnIoModuleDevice FailUnlock() => throw new AssertFailedException("the unlock module was loaded");

        private static void FailWait(TimeSpan _) => throw new AssertFailedException("waited for a second attempt");

        private static void AssertFindsBothModules(IReadOnlyList<MemoryHardware> modules)
        {
            Assert.AreEqual(2, modules.Count, "DDR4 modules found");

            CollectionAssert.AreEqual(new[] { 1, 3 }, modules.Select(module => module.Snapshot.Location.SlotIndex).ToArray());
            CollectionAssert.AreEqual(new ushort[] { 0x51, 0x53 }, modules.Select(module => module.Snapshot.Location.SPDAddress).ToArray());

            foreach (MemoryHardware module in modules)
            {
                Assert.AreEqual(MemoryType.DDR4, module.Snapshot.MemoryType);
                Assert.AreEqual(0u, module.Snapshot.Location.SMBusControllerIndex);
                Assert.AreEqual(PartNumber, module.Snapshot.StaticData.ModulePartNumber?.Trim());
                Assert.AreEqual(32d, module.Snapshot.StaticData.CapacityGB);
                Assert.AreNotEqual(true, module.Snapshot.Location.HasThermalSensor);
            }
        }

        private static IReadOnlyList<MemoryHardware> Discover(params SimulatedModule[] modules)
        {
            PawnIoMemorySMBusTransport transport = Transport(modules);
            return MemoryGroup.Discover(MemoryGroup.CreateProvider(transport), transport);
        }

        private static PawnIoMemorySMBusTransport Transport(params SimulatedModule[] modules)
        {
            var transport = new PawnIoMemorySMBusTransport(modules.Select(module => new PawnIoMemoryModule(module.Kind, module)).ToList());
            Assert.AreEqual(modules.Length, transport.Controllers.Count);
            return transport;
        }

        /// <summary>
        /// The i801 module as it was before release 0.2.10: its transfer times out on a locked bus too, and it
        /// clears the lock afterwards.
        /// </summary>
        private sealed class UnlockModule(SimulatedModule bus) : IPawnIoModuleDevice
        {
            public bool ReleasesLock { get; init; } = true;

            public bool Throws { get; init; }

            public int Transfers { get; private set; }

            public bool IsClosed { get; private set; }

            public int ExecuteHr(string name, long[] inBuffer, uint inSize, long[] outBuffer, uint outSize, out uint returnSize)
            {
                if (Throws)
                    throw new InvalidOperationException();

                Transfers++;
                int result = bus.ExecuteHr(name, inBuffer, inSize, outBuffer, outSize, out returnSize);

                if (ReleasesLock)
                    bus.IsLocked = false;

                return result;
            }

            public void Close() => IsClosed = true;
        }

        /// <summary>
        /// A PawnIO SMBus module and the bus behind it. The EE1004 EEPROMs of DDR4 modules share one page:
        /// a write to SPA0 (0x36) selects page 0, to SPA1 (0x37) page 1; a receive byte from RPA (0x36) is
        /// acknowledged on page 0 only. The modules carry no thermal sensor.
        /// </summary>
        private sealed class SimulatedModule : IPawnIoModuleDevice
        {
            // HRESULT_FROM_WIN32 of what the driver's STATUS_NO_SUCH_DEVICE and STATUS_NOT_SUPPORTED become.
            private const int NoSuchDevice = unchecked((int)0x80070002);
            private const int NotSupported = unchecked((int)0x80070032);
            // STATUS_IO_TIMEOUT.
            private const int SemaphoreTimeout = unchecked((int)0x80070079);

            private readonly string _name;
            private readonly bool _supportsReceiveByte;
            private readonly bool _supportsBlockRead;
            private readonly Dictionary<long, byte[]> _spd;

            private SimulatedModule(PawnIoMemoryModuleKind kind, string name, bool supportsReceiveByte, bool supportsBlockRead, Dictionary<long, byte[]> spd)
            {
                Kind = kind;
                _name = name;
                _supportsReceiveByte = supportsReceiveByte;
                _supportsBlockRead = supportsBlockRead;
                _spd = spd;
            }

            public PawnIoMemoryModuleKind Kind { get; }

            public int Page { get; set; }

            /// <summary>An EE1004 may switch pages and NACK the trailing byte of the selector command.</summary>
            public bool NacksSelectorData { get; set; }

            /// <summary>The firmware holds the controller: every transfer times out, whatever the address.</summary>
            public bool IsLocked { get; set; }

            public int SpdWrites { get; private set; }

            public List<long[]> Transfers { get; } = new();

            public static SimulatedModule I801(params int[] spdAddresses) =>
                new(PawnIoMemoryModuleKind.IntelI801, "i801", true, true, spdAddresses.ToDictionary(address => (long)address, _ => Ddr4Spd()));

            public static SimulatedModule Piix4(params int[] spdAddresses) =>
                new(PawnIoMemoryModuleKind.AmdPiix4, "PIIX4", true, false, spdAddresses.ToDictionary(address => (long)address, _ => Ddr4Spd()));

            public static SimulatedModule Nct6798() =>
                new(PawnIoMemoryModuleKind.NuvotonNct679x, "NCT6798", false, false, new Dictionary<long, byte[]>());

            public int ExecuteHr(string name, long[] inBuffer, uint inSize, long[] outBuffer, uint outSize, out uint returnSize)
            {
                returnSize = 0;

                switch (name)
                {
                    case "ioctl_identity":
                        byte[] ascii = new byte[8];
                        Encoding.ASCII.GetBytes(_name, 0, Math.Min(_name.Length, 8), ascii, 0);
                        outBuffer[0] = BitConverter.ToInt64(ascii, 0);
                        outBuffer[1] = 0xEFA0;
                        outBuffer[2] = 0x7A23_8086;
                        returnSize = 3;
                        return 0;
                    case "ioctl_write_protection":
                        outBuffer[0] = 0;
                        returnSize = 1;
                        return 0;
                    case "ioctl_smbus_xfer":
                        Transfers.Add(inBuffer.Take((int)inSize).ToArray());
                        return IsLocked ? SemaphoreTimeout : Transfer(inBuffer, outBuffer, ref returnSize);
                    default:
                        return NotSupported;
                }
            }

            public void Close()
            {
            }

            private int Transfer(long[] input, long[] output, ref uint returnSize)
            {
                long address = input[0];
                bool read = input[1] == 1;
                int command = (int)input[2];
                long protocol = input[3];

                switch (protocol)
                {
                    case 1 when !_supportsReceiveByte:
                        return NotSupported;
                    case 1 when read:
                        // RPS0..RPS3 acknowledge (nothing is protected), RPA only on page 0.
                        bool acknowledged = _spd.Count > 0 && (address is >= 0x30 and <= 0x35 || address == 0x36 && Page == 0 || _spd.ContainsKey(address));
                        output[0] = 0;
                        returnSize = 1;
                        return acknowledged ? 0 : NoSuchDevice;
                    case 2 when !read && address is 0x36 or 0x37:
                        if (_spd.Count == 0)
                            return NoSuchDevice;
                        Page = (int)(address - 0x36);
                        return NacksSelectorData ? NoSuchDevice : 0;
                    case 2 or 3 when !read:
                        if (!_spd.ContainsKey(address))
                            return NoSuchDevice;
                        SpdWrites++;
                        return 0;
                    case 2 or 3:
                        if (!_spd.TryGetValue(address, out byte[] spd))
                            return NoSuchDevice;
                        output[0] = protocol == 2
                            ? Byte(spd, command)
                            : Byte(spd, command) | Byte(spd, command + 1) << 8;
                        returnSize = 1;
                        return 0;
                    case 8 when read && _supportsBlockRead:
                        if (!_spd.TryGetValue(address, out spd))
                            return NoSuchDevice;
                        int length = (int)input[4];
                        Array.Clear(output);
                        output[0] = length;
                        for (int i = 0; i < length; i++)
                            output[1 + i / 8] |= (long)Byte(spd, command + i) << (i % 8 * 8);
                        returnSize = (uint)output.Length;
                        return 0;
                    default:
                        return NotSupported;
                }
            }

            private byte Byte(byte[] spd, int offset) => spd[Page * 256 + (offset & 0xFF)];

            /// <summary>
            /// A DDR4 UDIMM of 32 GB (2 ranks of x8 16 Gb dies, 64 bit) from Crucial Technology.
            /// </summary>
            private static byte[] Ddr4Spd()
            {
                var spd = new byte[512];
                spd[0] = 0x23; // 384 bytes used, 512 total
                spd[1] = 0x11; // revision 1.1
                spd[2] = 0x0C; // DDR4 SDRAM
                spd[3] = 0x02; // UDIMM
                spd[4] = 0x86; // 4 bank groups of 4 banks, 16 Gb
                spd[5] = 0x29; // 17 row, 10 column address bits
                spd[12] = 0x09; // 2 package ranks, x8
                spd[13] = 0x03; // 64 bit primary bus
                spd[320] = 0x85; // JEP106 bank 6 (five continuation codes, odd parity)
                spd[321] = 0x9B; // Crucial Technology
                Encoding.ASCII.GetBytes(PartNumber.PadRight(20), 0, 20, spd, 329);
                return spd;
            }
        }
    }
}
