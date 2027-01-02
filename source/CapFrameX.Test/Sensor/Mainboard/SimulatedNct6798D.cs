using System.Collections.Generic;
using LibreHardwareMonitor.KernelDriver;

namespace CapFrameX.Test.Sensor.Mainboard
{
    /// <summary>
    /// The ports of a board with a Nuvoton NCT6798D at 0x2E, down to the single port access. It counts the accesses and
    /// keeps what is written, so a test sees when the chip is touched at all.
    /// </summary>
    internal sealed class SimulatedNct6798D : ILpcPort, ILpcPortIo
    {
        private const ushort BaseAddress = 0x0290;
        private const byte BankSelect = 0x4E;

        private readonly State _state;
        private bool _isFirstSlot = true;

        /// <param name="revision">The low byte of the chip ID: 0x2A is an NCT6796D-R, with the same registers for what is simulated here.</param>
        /// <param name="id">The high byte: 0xD1 with 0x21 is an NCT6793D, 0xC5 with 0x62 an NCT6779D.</param>
        public SimulatedNct6798D(byte revision = 0x2B, byte id = 0xD4) : this(new State { Id = id, Revision = revision }) { }

        private SimulatedNct6798D(State state) => _state = state;

        /// <summary>Accesses to any port since the last reset.</summary>
        public int Accesses { get => _state.Accesses; set => _state.Accesses = value; }

        /// <summary>The registers read since the last <see cref="ClearLog"/>.</summary>
        public IReadOnlyCollection<int> Reads => _state.Reads;

        /// <summary>The registers written, bank selects excluded.</summary>
        public IReadOnlyList<(int Register, byte Value)> Writes => _state.Writes;

        /// <summary>The same chip through another handle, as detection opens one per configuration port.</summary>
        public ILpcPort Open() => new SimulatedNct6798D(_state);

        public void ClearLog()
        {
            _state.Accesses = 0;
            _state.Reads.Clear();
        }

        /// <param name="source">The number of the source the register shows, e.g. 2 for CPUTIN.</param>
        public SimulatedNct6798D Temperature(int register, int sourceRegister, byte source, byte celsius)
        {
            _state.Registers[register] = celsius;
            _state.Registers[sourceRegister] = source;
            return this;
        }

        /// <summary>PECI_0_CAL, the calibrated temperature of the processor.</summary>
        public SimulatedNct6798D Calibrated(byte celsius)
        {
            _state.Registers[0x4F4] = celsius;
            return this;
        }

        /// <summary>A single register, for what has no method here.</summary>
        public SimulatedNct6798D Register(int register, byte value)
        {
            _state.Registers[register] = value;
            return this;
        }

        public SimulatedNct6798D Fan(int index, int rpm)
        {
            int register = new[] { 0x4B0, 0x4B2, 0x4B4, 0x4B6, 0x4B8, 0x4BA, 0x4CC }[index];
            int count = rpm == 0 ? 0x1FFF : 1350000 / rpm;
            _state.Registers[register] = (byte)(count >> 5);
            _state.Registers[register + 1] = (byte)(count & 0x1F);
            return this;
        }

        public SimulatedNct6798D Voltage(int index, double volt)
        {
            _state.Registers[0x480 + index] = (byte)(volt / 0.008);
            return this;
        }

        public void SelectSlot(int slot) => _isFirstSlot = slot == 0;

        public void FindBars() { }

        public ISuperIoRegister CreateSuperIoRegister(SuperIoRuntimeRegistration registration) => new RawSuperIoRegister(this, registration);

        public void EnterConfigurationMode(SuperIoConfigurationMode mode) => _state.Accesses++;

        public void ExitConfigurationMode(SuperIoConfigurationMode mode) => _state.Accesses++;

        public void SelectLogicalDevice(byte logicalDeviceNumber) => _state.Accesses++;

        public void DisableNuvotonHardwareMonitorIoSpaceLock(ushort expectedChipId) => _state.Accesses++;

        public byte ReadPort(ushort port) => TryReadPort(port, out byte value) ? value : (byte)0;

        public void WritePort(ushort port, byte value) => TryWritePort(port, value);

        public byte ReadByte(byte register)
        {
            _state.Accesses++;
            if (!_isFirstSlot)
                return 0xFF;

            return register switch { 0x20 => _state.Id, 0x21 => _state.Revision, 0x60 => BaseAddress >> 8, 0x61 => BaseAddress & 0xFF, _ => 0 };
        }

        public ushort ReadWord(byte register) => (ushort)((ReadByte(register) << 8) | ReadByte((byte)(register + 1)));

        public void WriteByte(byte register, byte value) => _state.Accesses++;

        public bool TryReadPort(ushort port, out byte value)
        {
            _state.Accesses++;
            value = 0;
            if (port != BaseAddress + 6)
                return true;

            int register = (_state.Bank << 8) | _state.Index;
            _state.Reads.Add(register);
            value = _state.Registers.GetValueOrDefault(register);
            return true;
        }

        public bool TryWritePort(ushort port, byte value)
        {
            _state.Accesses++;
            if (port == BaseAddress + 5)
                _state.Index = value;
            else if (port == BaseAddress + 6 && _state.Index == BankSelect)
                _state.Bank = value;
            else
                _state.Writes.Add(((_state.Bank << 8) | _state.Index, value));
            return true;
        }

        public void Close() { }

        public void Dispose() { }

        private sealed class State
        {
            public int Accesses;
            public byte Bank;
            public byte Index;
            public byte Id;
            public byte Revision;
            public readonly HashSet<int> Reads = new();
            public readonly List<(int, byte)> Writes = new();
            // Nuvoton's vendor ID, in two banks.
            public readonly Dictionary<int, byte> Registers = new() { [0x804F] = 0x5C, [0x004F] = 0xA3 };
        }
    }
}
