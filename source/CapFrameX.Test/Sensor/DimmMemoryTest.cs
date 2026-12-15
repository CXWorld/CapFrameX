using System;
using System.Collections.Generic;
using System.Linq;
using BlackSharp.Driver.Models;
using BlackSharp.Hardware.Memory.Access;
using BlackSharp.Hardware.Memory.Enums;
using BlackSharp.Hardware.Memory.Models;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Memory;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MemoryType = BlackSharp.Hardware.Memory.Enums.MemoryType;

namespace CapFrameX.Test.Sensor
{
    [TestClass]
    public class DimmMemoryTest
    {
        [TestMethod]
        public void Ddr5TemperatureIsOneWordReadOfTheHubWithoutPageSelection()
        {
            var transport = new FakeTransport { Reply = _ => Word(0x025C) };
            var reader = DimmTemperatureReader.Create(transport, Snapshot(MemoryType.DDR5, slot: 1));

            Assert.AreEqual(37.75f, reader.Read());
            Assert.AreEqual(37.75f, reader.Read());

            // One transfer per read, at the hub's SPD address, MR49/MR50, no page register write.
            Assert.AreEqual(2, transport.Reads.Count);
            Assert.AreEqual(0, transport.Writes);
            Assert.IsTrue(transport.Reads.All(read => read == (0u, (ushort)0x51, (ushort)0x31, (ushort)2, MemorySMBusTransferFlags.None)));
            Assert.AreEqual(2, transport.ExclusiveAccesses);
        }

        [TestMethod]
        public void Ddr4TemperatureReadsTheBigEndianSensorRegisterAndDropsItsStatusBits()
        {
            // The transport swaps the bytes for WordSwap: the reader sees the register value, its top
            // three bits are alarm flags.
            var transport = new FakeTransport { Reply = _ => Word(0xE000 | 0x0190) };
            var reader = DimmTemperatureReader.Create(transport, Snapshot(MemoryType.DDR4, slot: 2));

            Assert.AreEqual(25f, reader.Read());
            Assert.AreEqual((0u, (ushort)0x1A, (ushort)0x05, (ushort)2, MemorySMBusTransferFlags.WordSwap), transport.Reads.Single());
        }

        [TestMethod]
        public void ABusyBusIsRetriedAndAnyOtherErrorIsNot()
        {
            int sleeps = 0;
            var busy = new FakeTransport { Reply = attempt => attempt < 3 ? Error(MemoryAccessErrorKind.Busy) : Word(0x0200) };
            var reader = DimmTemperatureReader.Create(busy, Snapshot(MemoryType.DDR5), _ => sleeps++);

            Assert.AreEqual(32f, reader.Read());
            Assert.AreEqual(4, busy.Reads.Count);
            Assert.AreEqual(3, sleeps);

            var missing = new FakeTransport { Reply = _ => Error(MemoryAccessErrorKind.DeviceMissing) };
            Assert.IsNull(DimmTemperatureReader.Create(missing, Snapshot(MemoryType.DDR5), _ => { }).Read());
            Assert.AreEqual(1, missing.Reads.Count);

            var stuck = new FakeTransport { Reply = _ => Error(MemoryAccessErrorKind.Timeout) };
            Assert.IsNull(DimmTemperatureReader.Create(stuck, Snapshot(MemoryType.DDR5), _ => { }).Read());
            Assert.AreEqual(DimmTemperatureReader.BusBusyRetries + 1, stuck.Reads.Count);
        }

        [TestMethod]
        public void AHeldSmbusMutexCountsAsABusyBus()
        {
            var transport = new FakeTransport { Reply = _ => Word(0x0200), MutexTimeouts = 2 };
            var reader = DimmTemperatureReader.Create(transport, Snapshot(MemoryType.DDR5), _ => { });

            Assert.AreEqual(32f, reader.Read());
            Assert.AreEqual(1, transport.Reads.Count);
            Assert.AreEqual(3, reader.Transfers);
        }

        [TestMethod]
        public void OnlyAPresentAndEnabledThermalSensorIsRead()
        {
            var transport = new FakeTransport();

            Assert.IsNull(DimmTemperatureReader.Create(transport, Snapshot(MemoryType.DDR5, hasThermalSensor: false)));
            Assert.IsNull(DimmTemperatureReader.Create(transport, Snapshot(MemoryType.DDR5, thermalSensorEnabled: false)));
            Assert.IsNull(DimmTemperatureReader.Create(transport, Snapshot(MemoryType.DDR5, hasThermalSensor: null)));
            Assert.IsNull(DimmTemperatureReader.Create(transport, Snapshot(MemoryType.Other)));
            Assert.IsNotNull(DimmTemperatureReader.Create(transport, Snapshot(MemoryType.DDR3)));
            Assert.AreEqual(0, transport.Reads.Count);
        }

        [TestMethod]
        public void DimmKeepsTheIdentifiersAndNamesOfTheToolkitVersion()
        {
            var transport = new FakeTransport { Reply = _ => Word(0x025C) };
            var snapshot = Snapshot(MemoryType.DDR5, slot: 1, manufacturer: "G Skill Intl", partNumber: "F5-7600J3646G16G  ", capacityGB: 16);
            var dimm = new DimmMemory(snapshot, DimmTemperatureReader.Create(transport, snapshot), TimeSpan.Zero, new TestSettings());

            try
            {
                dimm.Update();

                Assert.AreEqual("G Skill Intl - F5-7600J3646G16G (#1)", dimm.Name);
                Assert.AreEqual("/memory/dimm/1", dimm.Identifier.ToString());
                Assert.AreEqual("G Skill Intl", dimm.Properties["Manufacturer"]);
                Assert.AreEqual("F5-7600J3646G16G", dimm.Properties["PartNumber"]);

                ISensor temperature = dimm.Sensors.Single(sensor => sensor.SensorType == SensorType.Temperature);
                Assert.AreEqual("DIMM #1", temperature.Name);
                Assert.AreEqual("/memory/dimm/1/temperature/1", temperature.Identifier.ToString());
                Assert.AreEqual(37.75f, temperature.Value);

                ISensor capacity = dimm.Sensors.Single(sensor => sensor.SensorType == SensorType.Data);
                Assert.AreEqual("/memory/dimm/1/data/15", capacity.Identifier.ToString());
                Assert.AreEqual(16f, capacity.Value);
            }
            finally
            {
                dimm.Close();
            }
        }

        [TestMethod]
        public void Ddr4CapacityKeepsItsIndexAndAnUnknownManufacturerIdIsNoName()
        {
            // The library names an ID its table lacks by the ID; that is no manufacturer.
            var snapshot = Snapshot(MemoryType.DDR4, slot: 0, manufacturer: "JEP106(Bank 9, Code 0x7F)", manufacturerId: "JEP106(Bank 9, Code 0x7F)", partNumber: "CMK16GX4M2B3200C16", capacityGB: 8);
            var dimm = new DimmMemory(snapshot, null, TimeSpan.Zero, new TestSettings());

            try
            {
                Assert.AreEqual("CMK16GX4M2B3200C16 (#0)", dimm.Name);
                Assert.IsFalse(dimm.Properties.ContainsKey("Manufacturer"));
                Assert.IsFalse(dimm.Sensors.Any(sensor => sensor.SensorType == SensorType.Temperature));
                Assert.AreEqual("/memory/dimm/0/data/18", dimm.Sensors.Single().Identifier.ToString());
            }
            finally
            {
                dimm.Close();
            }

            Assert.AreEqual("DIMM #3", DimmMemory.DisplayName(3, null, " "));
        }

        [TestMethod]
        public void AManufacturerTheLibraryTableLacksIsNamedFromTheSpd()
        {
            // Silicon Power (bank 7, code 0xD3) is missing from the library's table, which then names the ID.
            var spd = new byte[1024];
            spd[512] = 0x86;
            spd[513] = 0xD3;
            var snapshot = Snapshot(MemoryType.DDR5, manufacturer: "JEP106(Bank 7, Code 0xD3)", manufacturerId: "JEP106(Bank 7, Code 0xD3)", partNumber: "SP016GXLWU560FSE", spd: spd);

            Assert.AreEqual("Silicon Power Computer & Communications", DimmMemory.ManufacturerName(snapshot));

            // DDR4 keeps the ID at bytes 320-321; a code no table knows stays unnamed.
            var ddr4 = new byte[512];
            ddr4[320] = 0x04;
            ddr4[321] = 0xFF;
            Assert.IsNull(DimmMemory.ManufacturerName(Snapshot(MemoryType.DDR4, manufacturer: "JEP106(Bank 5, Code 0xFF)", manufacturerId: "JEP106(Bank 5, Code 0xFF)", spd: ddr4)));

            // A name the library decoded wins.
            Assert.AreEqual("G Skill Intl", DimmMemory.ManufacturerName(Snapshot(MemoryType.DDR5, manufacturer: "G Skill Intl", spd: spd)));
        }

        private static MemoryModuleSnapshot Snapshot(
            MemoryType type,
            int slot = 0,
            bool? hasThermalSensor = true,
            bool? thermalSensorEnabled = true,
            string manufacturer = "",
            string manufacturerId = "JEP106(Bank 5, Code 0xCD)",
            string partNumber = "",
            double? capacityGB = null,
            byte[] spd = null)
        {
            var location = new MemoryModuleLocation(
                0,
                slot,
                (ushort)(0x50 + slot),
                type is MemoryType.DDR3 or MemoryType.DDR4 ? (ushort)(0x18 + slot) : null,
                type == MemoryType.DDR5 ? (ushort)(0x50 + slot) : null,
                hasThermalSensor: hasThermalSensor,
                thermalSensorEnabled: thermalSensorEnabled);

            var staticData = new MemoryStaticData
            {
                MemoryType = type,
                ModuleManufacturer = manufacturer,
                ModuleManufacturerID = manufacturerId,
                ModulePartNumber = partNumber,
                CapacityGB = capacityGB,
            };

            return new MemoryModuleSnapshot(location, type, staticData, null, spd);
        }

        private static (byte[] Data, MemoryAccessError Error) Word(ushort value) =>
            (new[] { (byte)value, (byte)(value >> 8) }, MemoryAccessError.None);

        private static (byte[] Data, MemoryAccessError Error) Error(MemoryAccessErrorKind kind) =>
            (null, new MemoryAccessError(kind));

        private sealed class FakeTransport : IMemorySMBusTransport
        {
            public Func<int, (byte[] Data, MemoryAccessError Error)> Reply { get; set; } = _ => Word(0);

            public int MutexTimeouts { get; set; }

            public List<(uint Controller, ushort Address, ushort Command, ushort Length, MemorySMBusTransferFlags Flags)> Reads { get; } = new();

            public int Writes { get; private set; }

            public int ExclusiveAccesses { get; private set; }

            public IDisposable AcquireExclusiveAccess()
            {
                if (MutexTimeouts > 0)
                {
                    MutexTimeouts--;
                    throw new TimeoutException();
                }

                ExclusiveAccesses++;
                return new Release();
            }

            public bool TryGetSMBusControllers(out IReadOnlyList<MemorySMBusController> controllers, out DriverIoctlFailure? failure)
            {
                controllers = Array.Empty<MemorySMBusController>();
                failure = null;
                return true;
            }

            public bool TryRead(uint controllerIndex, ushort address, ushort command, ushort length, MemorySMBusTransferFlags flags, out byte[] data, out MemoryAccessError error)
            {
                var reply = Reply(Reads.Count);
                Reads.Add((controllerIndex, address, command, length, flags));
                data = reply.Data ?? Array.Empty<byte>();
                error = reply.Error;
                return reply.Data != null;
            }

            public bool TryWrite(uint controllerIndex, ushort address, ushort command, byte[] data, MemorySMBusTransferAccessKind accessKind, MemorySMBusTransferFlags flags, out MemoryAccessError error)
            {
                Writes++;
                error = MemoryAccessError.None;
                return true;
            }

            private sealed class Release : IDisposable
            {
                public void Dispose() { }
            }
        }

        private sealed class TestSettings : ISettings
        {
            private readonly Dictionary<string, string> _values = new();

            public bool Contains(string name) => _values.ContainsKey(name);

            public string GetValue(string name, string value) =>
                _values.TryGetValue(name, out string storedValue) ? storedValue : value;

            public void Remove(string name) => _values.Remove(name);

            public void SetValue(string name, string value) => _values[name] = value;
        }
    }
}
