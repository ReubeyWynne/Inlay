using System.Buffers;
using System.Text;

namespace Hyper;

/// <summary>
/// The output of a render as UTF-8 bytes. Text is encoded as it is appended, so the finished page goes to the
/// response without another encoding pass, and template text that was encoded once is copied as bytes.
/// The storage is rented from the shared array pool, which keeps large pages off the large object heap.
/// </summary>
[Inlay.StaticAssert(HtmlBuffer.MaxBytesPerChar >= 3)]
internal sealed partial class HtmlBuffer : IDisposable
{
    internal const int MaxBytesPerChar = 3;
    private byte[] buffer;
    private int length;

    public HtmlBuffer(int capacity = 4096) => buffer = ArrayPool<byte>.Shared.Rent(capacity);

    public int Length => length;

    public ReadOnlySpan<byte> Written => buffer.AsSpan(0, length);

    public HtmlBuffer Append(char c)
    {
        if (c < 0x80)
        {
            Reserve(1);
            buffer[length++] = (byte)c;
            return this;
        }
        return Append(new ReadOnlySpan<char>(in c));
    }

    public HtmlBuffer Append(string? text) => Append(text.AsSpan());

    public HtmlBuffer Append(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty) return this;
        // A UTF-16 code unit becomes at most 3 UTF-8 bytes. A surrogate pair is 2 code units and 4 bytes.
        Reserve(text.Length * MaxBytesPerChar);
        length += Encoding.UTF8.GetBytes(text, buffer.AsSpan(length));
        return this;
    }

    public HtmlBuffer AppendUtf8(ReadOnlySpan<byte> bytes)
    {
        Reserve(bytes.Length);
        bytes.CopyTo(buffer.AsSpan(length));
        length += bytes.Length;
        return this;
    }

    public byte[] ToArray(int start, int count) => buffer.AsSpan(start, count).ToArray();

    public string ToString(int start, int count) => Encoding.UTF8.GetString(buffer, start, count);

    public override string ToString() => ToString(0, length);

    private void Reserve(int extra)
    {
        if (length + extra <= buffer.Length) return;
        var larger = ArrayPool<byte>.Shared.Rent(Math.Max(buffer.Length * 2, length + extra));
        buffer.AsSpan(0, length).CopyTo(larger);
        ArrayPool<byte>.Shared.Return(buffer);
        buffer = larger;
    }

    /// <summary>Returns the storage to the pool. Call it once the output has been written.</summary>
    public void Dispose()
    {
        var old = buffer;
        buffer = [];
        length = 0;
        if (old.Length > 0) ArrayPool<byte>.Shared.Return(old);
    }

#if TEST
    public class Inline
    {
        [Test]
        public void InitiallyEmpty()
        {
            using var buf = new HtmlBuffer();
            if (buf.length != 0) throw new Exception();
        }
    }
#endif
}
