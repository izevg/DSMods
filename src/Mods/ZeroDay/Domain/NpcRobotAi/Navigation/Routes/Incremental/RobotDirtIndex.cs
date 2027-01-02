using System;
using System.Runtime.InteropServices;

namespace DojinshiShop.ZeroDay.Domain.NpcRobotAi;

public sealed class RobotDirtIndex(int width, int height, int blocksW, int blocksH)
{
    internal const int BlockSize = 4;

    private Block[] _blocks = new Block[blocksW * blocksH];
    private Snapshot? _snapshot;
    private readonly float[] _knownDirt = new float[width * height];
    private readonly bool[] _knownFloor = new bool[width * height];

    public bool HasFloorChanged(ReadOnlySpan<bool> floor) =>
        _snapshot is null
        || !MemoryMarshal.AsBytes(floor).SequenceEqual(MemoryMarshal.AsBytes(_knownFloor.AsSpan()));

    public Snapshot Update(DirtGridSnapshot source, int x0, int y0, int x1, int y1) =>
        Update(source, x0, y0, x1, y1, HasFloorChanged(source.Floor));

    public Snapshot Update(
        DirtGridSnapshot source,
        int x0,
        int y0,
        int x1,
        int y1,
        bool floorChanged
    )
    {
        bool initialized = _snapshot != null;
        if (floorChanged)
        {
            x0 = 0;
            y0 = 0;
            x1 = width - 1;
            y1 = height - 1;
        }

        if (
            initialized
            && !floorChanged
            && x0 <= 0
            && y0 <= 0
            && x1 >= width - 1
            && y1 >= height - 1
            && MemoryMarshal
                .AsBytes(source.Dirt)
                .SequenceEqual(MemoryMarshal.AsBytes(_knownDirt.AsSpan()))
        )
        {
            return _snapshot!;
        }

        int bx0 = initialized ? Math.Max(0, x0) / BlockSize : 0;
        int by0 = initialized ? Math.Max(0, y0) / BlockSize : 0;
        int bx1 = initialized ? Math.Min(blocksW - 1, x1 / BlockSize) : blocksW - 1;
        int by1 = initialized ? Math.Min(blocksH - 1, y1 / BlockSize) : blocksH - 1;
        Block[] next = _blocks;
        for (int by = by0; (!initialized || y1 >= y0) && by <= by1; by++)
        {
            for (int bx = bx0; (!initialized || x1 >= x0) && bx <= bx1; bx++)
            {
                int id = by * blocksW + bx;
                Block candidate = ReadBlock(source, bx, by, _blocks[id]);
                if (ReferenceEquals(_blocks[id], candidate))
                {
                    continue;
                }

                if (initialized && ReferenceEquals(next, _blocks))
                {
                    next = (Block[])_blocks.Clone();
                }

                next[id] = candidate;
            }
        }

        if (!initialized || !ReferenceEquals(next, _blocks))
        {
            _blocks = next;
            _snapshot = new Snapshot(next, blocksW, blocksH);
        }

        return _snapshot!;
    }

    private Block ReadBlock(DirtGridSnapshot source, int bx, int by, Block? previous)
    {
        Span<float> values = stackalloc float[BlockSize * BlockSize];
        values.Clear();
        int x0 = bx * BlockSize;
        int y0 = by * BlockSize;
        int floor = 0;
        int count = 0;
        float sum = 0f;
        for (int y = y0; y < Math.Min(height, y0 + BlockSize); y++)
        {
            for (int x = x0; x < Math.Min(width, x0 + BlockSize); x++)
            {
                int index = y * width + x;
                bool onFloor = source.Floor[index];
                float dirt = source.Dirt[index];
                _knownFloor[index] = onFloor;
                _knownDirt[index] = dirt;
                if (onFloor)
                {
                    int cell = (y - y0) * BlockSize + x - x0;
                    values[cell] = dirt;
                    floor |= 1 << cell;
                    count++;
                    sum += dirt;
                }
            }
        }

        return previous != null && previous.Floor == floor && values.SequenceEqual(previous.Values)
            ? previous
            : new Block(floor, count > 0 ? sum / count : 0f, values.ToArray());
    }

    public sealed class Snapshot
    {
        private readonly Block[] _blocks;

        internal Snapshot(Block[] blocks, int blocksW, int blocksH)
        {
            _blocks = blocks;
            BlocksW = blocksW;
            BlocksH = blocksH;
            foreach (Block block in blocks)
            {
                MaxMean = MathF.Max(MaxMean, block.Mean);
            }
        }

        internal int BlocksW { get; }
        internal int BlocksH { get; }
        internal int BlockCount => _blocks.Length;
        internal float MaxMean { get; }

        public float BlockMean(int id) => _blocks[id].Mean;

        internal Block GetBlock(int id) => _blocks[id];
    }

    internal sealed class Block(int floor, float mean, float[] values)
    {
        internal int Floor { get; } = floor;
        internal float Mean { get; } = mean;
        internal float[] Values { get; } = values;
    }
}
