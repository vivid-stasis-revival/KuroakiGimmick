// SGV 的 TAR 读写通过固定大小的缓冲区直接进入 liblzma，不生成中间 TAR 文件。
using System.Runtime.InteropServices;

namespace KuroakiGimmick.Core;

/// <summary>拥有一个单线程 liblzma 流。调用方拥有底层文件，在成功编码后显式调用 Finish。</summary>
internal sealed unsafe partial class ProjectXzStream : Stream
{
#if KG_IOS
    private const string Library = "__Internal";
#else
    private const string Library = "kg_native_core";
#endif
    [LibraryImport(Library, EntryPoint = "kg_sgv_xz_create")]
    private static partial int Create(int encode, uint dictionary, uint nice, uint depth, out nint handle);

    [LibraryImport(Library, EntryPoint = "kg_sgv_xz_process")]
    private static partial int Process(nint handle, byte* input, nuint inputSize, byte* output, nuint outputSize,
        int finish, out nuint consumed, out nuint produced);

    [LibraryImport(Library, EntryPoint = "kg_sgv_xz_free")]
    private static partial void Free(nint handle);

    private readonly Stream compressed;
    private readonly CancellationToken token;
    private readonly bool encode;
    private readonly byte[] buffer = new byte[128 * 1024];
    private int start, end;
    private nint handle;
    private bool finished;

    /// <summary>创建 SGV 编解码流。默认编码参数是 64 MiB 字典的 9e。</summary>
    internal ProjectXzStream(Stream compressed, bool encode, int dictionaryMiB = 64, int nice = 0,
        int depth = 0, CancellationToken token = default)
    {
        this.compressed = compressed;
        this.encode = encode;
        this.token = token;
        if (!encode)
        {
            compressed.ReadExactly(buffer, 0, 12);
            if (!buffer.AsSpan(0, 8).SequenceEqual(new byte[] { 0xfd, 0x37, 0x7a, 0x58, 0x5a, 0, 0, 4 }))
                throw new InvalidDataException("SGV requires XZ with CRC64.");
            end = 12;
        }
        Check(Create(encode ? 1 : 0, checked((uint)dictionaryMiB * 1024 * 1024),
            checked((uint)nice), checked((uint)depth), out handle));
    }

    private static void Check(int status)
    {
        if (status == -2) throw new OutOfMemoryException("Unable to allocate the SGV compression dictionary.");
        if (status == -3) throw new InvalidDataException("SGV exceeds the portable decoder memory budget.");
        if (status < 0) throw new InvalidDataException("Invalid or truncated SGV XZ stream.");
    }

    public override int Read(Span<byte> destination)
    {
        ObjectDisposedException.ThrowIf(handle == 0, this);
        if (encode) throw new NotSupportedException();
        if (destination.Length == 0 || finished) return 0;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (start == end)
            {
                end = compressed.Read(buffer);
                start = 0;
            }
            fixed (byte* input = buffer)
            fixed (byte* output = destination)
            {
                int result = Process(handle, input + start, (nuint)(end - start), output, (nuint)destination.Length,
                    end == 0 ? 1 : 0, out var consumed, out var produced);
                Check(result);
                start += (int)consumed;
                if (result == 1)
                {
                    if (start != end || compressed.ReadByte() != -1)
                        throw new InvalidDataException("Trailing bytes after SGV XZ stream.");
                    finished = true;
                }
                if (finished || produced != 0) return checked((int)produced);
                if (consumed == 0) throw new InvalidDataException("Incomplete SGV XZ stream.");
            }
        }
    }

    public override void Write(ReadOnlySpan<byte> source)
    {
        ObjectDisposedException.ThrowIf(handle == 0, this);
        if (!encode || finished) throw new NotSupportedException();
        while (!source.IsEmpty)
        {
            Pump(source[..Math.Min(source.Length, buffer.Length)], false, out int consumed);
            source = source[consumed..];
        }
    }

    /// <summary>写入索引、CRC 和流尾。释放未完成的流只回收原生内存。</summary>
    internal void Finish()
    {
        ObjectDisposedException.ThrowIf(handle == 0, this);
        if (!encode) throw new NotSupportedException();
        while (!finished) Pump([], true, out _);
    }

    private void Pump(ReadOnlySpan<byte> source, bool finish, out int consumedBytes)
    {
        token.ThrowIfCancellationRequested();
        fixed (byte* input = source)
        fixed (byte* output = buffer)
        {
            int result = Process(handle, input, (nuint)source.Length, output, (nuint)buffer.Length,
                finish ? 1 : 0, out var consumed, out var produced);
            Check(result);
            compressed.Write(buffer, 0, checked((int)produced));
            finished = result == 1;
            consumedBytes = checked((int)consumed);
            if (!finished && consumed == 0 && produced == 0)
                throw new InvalidDataException("SGV encoder made no progress.");
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (handle != 0) { Free(handle); handle = 0; }
        base.Dispose(disposing);
    }

    public override bool CanRead => !encode;
    public override bool CanWrite => encode;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override int Read(byte[] bytes, int offset, int count) => Read(bytes.AsSpan(offset, count));
    public override void Write(byte[] bytes, int offset, int count) => Write(bytes.AsSpan(offset, count));
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}
