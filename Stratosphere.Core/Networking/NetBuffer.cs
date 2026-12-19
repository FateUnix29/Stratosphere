using System.Buffers.Binary;
using System.Text;

namespace Stratosphere.Core.Networking;

public sealed class NetDecodeException : Exception
{
    public NetDecodeException(string message) : base(message) { }
    public NetDecodeException(string message, Exception inner) : base(message, inner) { }
}

public sealed class NetWriter
{
    private byte[] _buffer;
    private int _length;

    public NetWriter(int capacity = 256) { _buffer = new byte[Math.Max(16,capacity)]; }

    public int Length => _length;
    public byte[] ToArray() => _buffer.AsSpan(0,_length).ToArray();
    public ReadOnlySpan<byte> AsSpan() => _buffer.AsSpan(0,_length);
    public void Clear() => _length = 0;

    private Span<byte> Reserve(int count)
    {
        if (_length + count > _buffer.Length) Array.Resize(ref _buffer, Math.Max(_buffer.Length * 2, _length + count));
        var span = _buffer.AsSpan(_length,count); _length += count; return span;
    }

    public void WriteByte(byte value) => Reserve(1)[0] = value;
    public void WriteBool(bool value) => WriteByte(value ? (byte) 1 : (byte) 0);
    public void WriteUInt16(ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(Reserve(2), value);
    public void WriteInt32(int value) => BinaryPrimitives.WriteInt32LittleEndian(Reserve(4), value);
    public void WriteUInt32(uint value) => BinaryPrimitives.WriteUInt32LittleEndian(Reserve(4), value);
    public void WriteInt64(long value) => BinaryPrimitives.WriteInt64LittleEndian(Reserve(8), value);
    public void WriteUInt64(ulong value) => BinaryPrimitives.WriteUInt64LittleEndian(Reserve(8), value);
    public void WriteSingle(float value) => BinaryPrimitives.WriteSingleLittleEndian(Reserve(4), value);
    public void WriteDouble(double value) => BinaryPrimitives.WriteDoubleLittleEndian(Reserve(8), value);

    public void WriteVarUInt(ulong value)
    {
        while (value >= 0x80) { WriteByte((byte)(value|0x80)); value >>= 7; }
        WriteByte((byte)value);
    }

    public void WriteVarInt(long value) => WriteVarUInt((ulong)((value<<1)^(value>>63)));
    public void WriteBytes(ReadOnlySpan<byte> bytes) { WriteVarUInt((ulong)bytes.Length); bytes.CopyTo(Reserve(bytes.Length)); }
    public void WriteString(string value) { var bytes = Encoding.UTF8.GetBytes(value); WriteBytes(bytes); }
}



public sealed class NetReader
{
    private readonly ReadOnlyMemory<byte> _data;
    private int _position;

    public NetReader(ReadOnlyMemory<byte> data) { _data = data; }

    public int Remaining => _data.Length-_position;
    public bool AtEnd => Remaining == 0;

    private ReadOnlySpan<byte> Take(int count)
    {
        if (count < 0 || count > Remaining) throw new NetDecodeException($"Ran out of data to read. Wanted {count} bytes, but only {Remaining} are left.");
        var span = _data.Span.Slice(_position,count);
        _position += count;
        return span;
    }

    public byte ReadByte() => Take(1)[0];
    public bool ReadBool() => ReadByte() switch { 0 => false, 1 => true, var b => throw new NetDecodeException($"A bool was {b}.") };
    public ushort ReadUInt16() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2));
    public int ReadInt32() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));
    public uint ReadUInt32() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));
    public long ReadInt64() => BinaryPrimitives.ReadInt64LittleEndian(Take(8));
    public ulong ReadUInt64() => BinaryPrimitives.ReadUInt64LittleEndian(Take(8));
    public float ReadSingle() => BinaryPrimitives.ReadSingleLittleEndian(Take(4));
    public double ReadDouble() => BinaryPrimitives.ReadDoubleLittleEndian(Take(8));

    public ulong ReadVarUInt()
    {
        ulong result = 0;
        for (int shift = 0; shift < 70; shift += 7)
        {
            byte b = ReadByte();
            result |= (ulong)(b&0x7F) << shift;
            if ((b&0x80)==0) return result;
        }
        throw new NetDecodeException("Number went on too long.");
    }

    public long ReadVarInt() { var u = ReadVarUInt(); return (long)(u>>1)^-(long)(u&1); }
    public int ReadCount()
    {
        var count = ReadVarUInt();
        if (count > (ulong)Remaining) throw new NetDecodeException($"Count of {count} can't be right with only {Remaining} bytes left.");
        return (int)count;
    }

    public ReadOnlyMemory<byte> ReadBytes()
    {
        var length = ReadCount();
        var slice = _data.Slice(_position,length);
        _position+=length;
        return slice;
    }

    public string ReadString()
    {
        try { return Encoding.UTF8.GetString(ReadBytes().Span); }
        catch (DecoderFallbackException e) { throw new NetDecodeException("String wasn't valid text.", e); }
    }
}
