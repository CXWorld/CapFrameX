using System.Collections.Generic;
using LibreHardwareMonitor.KernelDriver;

namespace CapFrameX.Test.Sensor.Mainboard
{
    /// <summary>
    /// A hardware monitoring chip with its registers. It keeps what is read and written.
    /// </summary>
    internal sealed class SimulatedSuperIoChip(ushort id, SuperIoConfigurationMode mode)
    {
        private const int IteBankRegister = 0x06;

        /// <summary>The registers by address; those of another bank of an ITE chip behind (bank &lt;&lt; 8).</summary>
        public Dictionary<int, byte> Registers { get; } = new();

        public HashSet<int> Reads { get; } = new();

        public List<(int Register, byte Value)> Writes { get; } = new();

        public ushort Id => id;

        public SuperIoConfigurationMode Mode => mode;

        /// <summary>Whether the ITE bridge IT8883 answers instead of the chip until it is made transparent.</summary>
        public bool IsBehindBridge { get; set; }

        public int IteBank => (Registers.GetValueOrDefault(IteBankRegister) >> 5) & 0x3;

        public SimulatedSuperIoChip With(int register, params byte[] values)
        {
            for (int i = 0; i < values.Length; i++)
                Registers[register + i] = values[i];
            return this;
        }

        public byte Read(int register)
        {
            int address = AddressOf(register);
            Reads.Add(address);
            return Registers.GetValueOrDefault(address);
        }

        public void Write(int register, byte value)
        {
            Writes.Add((register, value));
            Registers[AddressOf(register)] = value;
        }

        private int AddressOf(int register) => Mode == SuperIoConfigurationMode.IteLegacy && register is >= 0x10 and <= 0xAF ? (IteBank << 8) | register : register;
    }

    /// <summary>
    /// The configuration ports 0x2E and 0x4E of a board with a chip of any maker behind each of them.
    /// </summary>
    internal sealed class SimulatedSuperIoBoard(SimulatedSuperIoChip first, SimulatedSuperIoChip second = null) : ILpcPort
    {
        private SimulatedSuperIoChip _chip;
        private bool _isOpen;

        /// <summary>What was written to the configuration registers of the chips and of the bridge.</summary>
        public List<(byte Register, byte Value)> ConfigurationWrites { get; private init; } = new();

        /// <summary>The same board through another handle, as detection opens one per configuration port.</summary>
        public ILpcPort Open() => new SimulatedSuperIoBoard(first, second) { ConfigurationWrites = ConfigurationWrites };

        public void SelectSlot(int slot)
        {
            _chip = slot == 0 ? first : second;
            // The BIOS leaves the chip behind the bridge in configuration mode.
            _isOpen = _chip?.IsBehindBridge == true;
        }

        public void EnterConfigurationMode(SuperIoConfigurationMode mode) => _isOpen |= _chip?.Mode == mode;

        public void ExitConfigurationMode(SuperIoConfigurationMode mode) => _isOpen &= _chip?.Mode != mode;

        public byte ReadByte(byte register)
        {
            if (!_isOpen)
                return 0xFF;

            ushort id = _chip.IsBehindBridge ? (ushort)0x8883 : _chip.Id;
            return register switch
            {
                0x20 => (byte)(id >> 8),
                0x21 => (byte)id,
                0x60 or 0x62 => 0x0A,
                0x61 => 0x40,
                _ => 0
            };
        }

        public ushort ReadWord(byte register) => (ushort)((ReadByte(register) << 8) | ReadByte((byte)(register + 1)));

        public void WriteByte(byte register, byte value)
        {
            ConfigurationWrites.Add((register, value));
            if (register == 0x22 && value == 0x80 && _isOpen)
                _chip.IsBehindBridge = false;
        }

        public ISuperIoRegister CreateSuperIoRegister(SuperIoRuntimeRegistration registration) => new Register(_chip);

        public void SelectLogicalDevice(byte logicalDeviceNumber) { }

        public void DisableNuvotonHardwareMonitorIoSpaceLock(ushort expectedChipId) { }

        public void FindBars() { }

        public byte ReadPort(ushort port) => 0xFF;

        public void WritePort(ushort port, byte value) { }

        public void Close() { }

        public void Dispose() { }

        private sealed class Register(SimulatedSuperIoChip chip) : ISuperIoRegister
        {
            public byte ReadRegister(ushort address) => chip.Read(address);

            public bool TryReadRegister(ushort address, out byte value)
            {
                value = chip.Read(address);
                return true;
            }

            public void WriteRegister(ushort address, byte value) => chip.Write(address, value);

            public byte ReadRegister(byte bank, byte register) => ReadRegister((ushort)((bank << 8) | register));

            public bool TryReadRegister(byte bank, byte register, out byte value) => TryReadRegister((ushort)((bank << 8) | register), out value);

            public void WriteRegister(byte bank, byte register, byte value) => WriteRegister((ushort)((bank << 8) | register), value);

            public void Close() { }

            public void Dispose() { }
        }
    }
}
