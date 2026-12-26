#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace CapFrameX.Service.Windows.Overlay.Rtss;

/// <summary>What became of a text for RTSS.</summary>
internal enum RtssWriting
{
    /// <summary>RTSS does not run.</summary>
    NotRunning = 0,

    /// <summary>It is there.</summary>
    Written,

    /// <summary>RTSS has not the room a text of today needs.</summary>
    TooOld,

    /// <summary>Other programs have every place for a text.</summary>
    NoPlace,
}

/// <summary>A program RTSS draws in.</summary>
/// <param name="Width">The width of its picture; 0 while unknown.</param>
/// <param name="Height">Its height.</param>
internal readonly record struct RtssGame(int Width, int Height);

/// <summary>
/// RTSS' shared memory (<c>RTSSSharedMemory.h</c> of its SDK, version 2.20 and later): a place for the text of each program that has one, and what
/// RTSS knows of the games it is in.
/// </summary>
/// <remarks>
/// <para>
/// Its name is one of the session, so while RTSS does not run any program of the user can make a memory of that name, and this service is an
/// administrator. So nothing in it is believed: what it says about where things are is read once, and nothing is touched that does not lie within what is
/// mapped (<see cref="At"/>).
/// </para>
/// <para>
/// It is opened for each question and closed after it. RTSS makes it when it starts, and one that somebody keeps open outlives it.
/// </para>
/// <para>
/// A place belongs to whoever has his name in it. Ours has the number of the process too, so that what a service left behind that was killed can be told
/// from what another one shows. Nobody else's place is touched, nor RTSS' own settings, nor its switch for all of them.
/// </para>
/// </remarks>
/// <param name="name">The name of the memory.</param>
/// <param name="processId">Whose places are ours.</param>
internal sealed unsafe class RtssMemory(string name, int processId)
{
    /// <summary>RTSS' own name for it.</summary>
    public const string LiveName = "RTSSSharedMemoryV2";

    /// <summary>How long a text may be, in bytes, with its end.</summary>
    public const int TextBytes = 32768;

    /// <summary>How much room there is for graphs, in bytes.</summary>
    public const int ObjectBytes = 262144;

    /// <summary>How long a program may keep the memory to itself. RTSS' own editor takes it for abandoned after that, and so does this.</summary>
    internal static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(100);

    private const string OwnerName = "CapFrameX 2.0";

    // 'RTSS', and the version whose places have the long text.
    internal const uint Signature = 0x52545353;
    internal const uint OldestVersion = 0x00020014;

    // The head.
    internal const int HeadBytes = 40;
    private const int FrameAt = 32;
    private const int BusyAt = 36;

    // A place for a text.
    internal const int OwnerAt = 256;
    internal const int OwnerBytes = 256;
    internal const int ObjectsAt = 4608;
    internal const int TextAt = 266752;
    internal const int PlaceBytes = TextAt + TextBytes;

    // What RTSS knows of a game.
    internal const int WidthAt = 9224;
    internal const int GameBytes = WidthAt + 8;

    // More than there ever were of either: 8 and 256.
    private const uint Many = 4096;

    /// <summary>The name in our place.</summary>
    public string Owner { get; } = $"{OwnerName} ({processId})";

    /// <summary>Whether RTSS runs: it signs the memory when it starts and takes that back when it ends.</summary>
    public bool IsThere() => Open(static memory => memory.IsSigned);

    /// <summary>Shows a text.</summary>
    /// <param name="text">The text, in the letters of Windows' code page.</param>
    /// <param name="objects">The graphs it speaks of.</param>
    public RtssWriting Write(ReadOnlySpan<byte> text, ReadOnlySpan<byte> objects)
    {
        // Spans do not go into a lambda.
        var (words, graphs) = (text[..Math.Min(text.Length, TextBytes - 1)].ToArray(), objects[..Math.Min(objects.Length, ObjectBytes)].ToArray());

        return Open(memory =>
        {
            if (!memory.IsSigned)
            {
                return RtssWriting.NotRunning;
            }

            if (memory.Version < OldestVersion || memory.Places.Size < PlaceBytes)
            {
                return RtssWriting.TooOld;
            }

            if (memory.FindPlace(Owner) is not { } place)
            {
                return RtssWriting.NoPlace;
            }

            using (memory.Lock())
            {
                graphs.CopyTo(memory.At(place + ObjectsAt, ObjectBytes));

                var there = memory.At(place + TextAt, TextBytes);
                words.CopyTo(there);
                there[words.Length] = 0;
            }

            memory.Redraw();

            return RtssWriting.Written;
        });
    }

    /// <summary>Takes our text away and gives its place back.</summary>
    public void Clear() => Clear(owner => owner == Owner);

    /// <summary>Takes away what services left behind that are gone.</summary>
    /// <param name="isRunning">Whether a process is there.</param>
    public void ClearAbandoned(Func<int, bool> isRunning) => Clear(owner =>
        owner.StartsWith(OwnerName + " (", StringComparison.Ordinal) && owner.EndsWith(')')
        && int.TryParse(owner.AsSpan(OwnerName.Length + 2)[..^1], out var process) && (process == processId || !isRunning(process)));

    /// <summary>What RTSS knows of a game; <c>null</c> where it is not in it.</summary>
    /// <param name="process">The game.</param>
    public RtssGame? Find(int process) => Open(memory =>
    {
        if (!memory.IsSigned || process == 0)
        {
            return (RtssGame?)null;
        }

        for (var index = 0; index < memory.Games.Count; index++)
        {
            var game = memory.Games.At(index);

            if (memory.At(game, 4) is { Length: 4 } id && BitConverter.ToInt32(id) == process)
            {
                return memory.Version >= OldestVersion && memory.Games.Size >= GameBytes && memory.At(game + WidthAt, 8) is { Length: 8 } picture
                    && BitConverter.ToInt32(picture) is > 0 and < 65536 and var width && BitConverter.ToInt32(picture[4..]) is > 0 and < 65536 and var height
                        ? new RtssGame(width, height)
                        : new RtssGame(0, 0);
            }
        }

        return null;
    });

    private void Clear(Predicate<string> isOurs) => Open(memory =>
    {
        if (!memory.IsSigned)
        {
            return false;
        }

        // Every one of them, the first too: that is for MSI Afterburner, and nobody of ours is ever in it.
        for (var index = 0; index < memory.Places.Count; index++)
        {
            var place = memory.Places.At(index);

            if (isOurs(memory.OwnerOf(place)) && memory.At(place, memory.Places.Size) is { Length: > 0 } all)
            {
                using (memory.Lock())
                {
                    all.Clear();
                }

                memory.Redraw();
            }
        }

        return true;
    });

    private T? Open<T>(Func<View, T> ask)
    {
        try
        {
            using var file = MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.ReadWrite);
            using var accessor = file.CreateViewAccessor(0, 0, MemoryMappedFileAccess.ReadWrite);
            byte* start = null;

            accessor.SafeMemoryMappedViewHandle.AcquirePointer(ref start);

            try
            {
                return ask(new View(start + accessor.PointerOffset, accessor.Capacity));
            }
            finally
            {
                accessor.SafeMemoryMappedViewHandle.ReleasePointer();
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // There is none, or it is somebody's who lets nobody in.
            return default;
        }
    }

    /// <summary>An array of the memory, as its head describes it.</summary>
    private readonly record struct Table(uint Start, uint Size, uint Count)
    {
        public long At(int index) => Start + ((long)index * Size);
    }

    private sealed class View
    {
        private readonly byte* _start;
        private readonly long _length;

        public View(byte* start, long length)
        {
            _start = start;
            _length = length;

            if (At(0, HeadBytes) is { Length: HeadBytes } head)
            {
                // Once: whoever made the memory may change it meanwhile.
                IsSigned = BitConverter.ToUInt32(head) == Signature && BitConverter.ToUInt32(head[4..]) >= 0x00020000;
                Version = BitConverter.ToUInt32(head[4..]);
                Games = Read(head[8..], 4);
                Places = Read(head[20..], OwnerAt + OwnerBytes);
            }
        }

        public bool IsSigned { get; }

        public uint Version { get; }

        public Table Games { get; }

        public Table Places { get; }

        /// <summary>A part of the memory; an empty one where it does not lie within it.</summary>
        public Span<byte> At(long offset, long length) =>
            offset >= 0 && length is > 0 and <= int.MaxValue && offset <= _length - length ? new Span<byte>(_start + offset, (int)length) : default;

        public string OwnerOf(long place)
        {
            var owner = At(place + OwnerAt, OwnerBytes);
            var end = owner.IndexOf((byte)0);

            return Encoding.Latin1.GetString(end < 0 ? owner : owner[..end]);
        }

        /// <summary>Our place, or a free one, which is ours from then on. Never the first: RTSS keeps it for MSI Afterburner.</summary>
        public long? FindPlace(string owner)
        {
            long? free = null;

            for (var index = 1; index < Places.Count; index++)
            {
                var place = Places.At(index);

                if (At(place, Places.Size).IsEmpty)
                {
                    break;
                }

                var there = OwnerOf(place);

                if (there == owner)
                {
                    return place;
                }

                free ??= there.Length == 0 ? place : null;
            }

            if (free is { } taken)
            {
                var name = At(taken + OwnerAt, OwnerBytes);
                name.Clear();
                Encoding.Latin1.GetBytes(owner, name);
            }

            return free;
        }

        /// <summary>Has RTSS read the texts again.</summary>
        public void Redraw() => Interlocked.Increment(ref *(int*)(_start + FrameAt));

        /// <summary>Keeps RTSS from reading while something is written.</summary>
        public Locked Lock()
        {
            var busy = (int*)(_start + BusyAt);
            var begun = Environment.TickCount64;

            while ((Interlocked.Or(ref *busy, 1) & 1) != 0 && Environment.TickCount64 - begun < Patience.TotalMilliseconds)
            {
                Thread.Sleep(1);
            }

            return new Locked(busy);
        }

        private static Table Read(ReadOnlySpan<byte> described, int least)
        {
            var (size, start, count) = (BitConverter.ToUInt32(described), BitConverter.ToUInt32(described[4..]), BitConverter.ToUInt32(described[8..]));

            return size >= least ? new Table(start, size, Math.Min(count, Many)) : default;
        }
    }

    private readonly struct Locked(int* busy) : IDisposable
    {
        public void Dispose() => Volatile.Write(ref *busy, 0);
    }
}
