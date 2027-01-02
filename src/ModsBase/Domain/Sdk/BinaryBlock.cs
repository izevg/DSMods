using System;

namespace DojinshiShop.ModsBase.Domain.Sdk;

public sealed class BinaryBlock
{
    private readonly byte[] _bytes;

    public BinaryBlock(ReadOnlySpan<byte> bytes) => _bytes = bytes.ToArray();

    public int Length => _bytes.Length;

    public ReadOnlySpan<byte> Bytes => _bytes;
}
