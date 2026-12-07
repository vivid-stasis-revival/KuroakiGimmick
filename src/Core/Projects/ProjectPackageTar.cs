// 只实现 SGV 使用的 POSIX 普通文件、目录和本地 PAX 头；在读取任何变长记录前检查预算。
using System.Globalization;
using System.Text;

namespace KuroakiGimmick.Core;

/// <summary>生成确定性的 USTAR/PAX 流，并按可移植路径规则验证及提取文件。</summary>
internal static class ProjectPackageTar
{
    private const int Block = 512;
    internal const int MaxEntries = 32768;
    internal const long MaxBytes = 128L << 30;
    private const int MaxPaxBytes = 64 * 1024;
    private const int MaxManifestBytes = 32 << 20;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly byte[] Zero = new byte[Block * 2];
    internal sealed record Source(string Name, string File, long Length);

    /// <summary>拒绝平台特殊路径，并检查隐式父目录、文件、显式目录之间的冲突。</summary>
    private sealed class Names
    {
        private readonly Dictionary<string, (string Spelling, bool Directory, bool Declared)> seen = new(StringComparer.OrdinalIgnoreCase);
        internal bool Manifest { get; private set; }

        internal void Add(string name, bool directory)
        {
            if (name.Length is 0 or > 2048 ||
                !(name == "project.sgv.json" || name.StartsWith("song/", StringComparison.Ordinal) || (directory && name == "song")))
                throw new InvalidDataException($"Invalid SGV entry: {name}");
            if (name == "project.sgv.json")
            {
                if (directory) throw new InvalidDataException("SGV manifest is a directory.");
                Manifest = true;
            }
            string current = "";
            var parts = name.Split('/');
            if (parts.Length > 32) throw new InvalidDataException("SGV directory nesting limit exceeded.");
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i];
                string stem = part.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
                if (part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ') || Utf8.GetByteCount(part) > 255 ||
                    part.Any(c => char.IsControl(c) || "<>:\"\\|?*".Contains(c)) ||
                    stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
                    (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)) &&
                     "0123456789¹²³".Contains(stem[3])))
                    throw new InvalidDataException($"Nonportable SGV path: {name}");
                current = i == 0 ? part : current + "/" + part;
                string key = current.Normalize(NormalizationForm.FormC);
                bool leaf = i == parts.Length - 1;
                bool isDir = !leaf || directory;
                if (seen.TryGetValue(key, out var other))
                {
                    if (other.Spelling != current || other.Directory != isDir || (leaf && other.Declared))
                        throw new InvalidDataException($"Conflicting SGV paths: {name}");
                    if (leaf) seen[key] = (current, isDir, true);
                }
                else
                {
                    if (seen.Count >= MaxEntries) throw new InvalidDataException("SGV entry limit exceeded.");
                    seen.Add(key, (current, isDir, leaf));
                }
            }
        }
    }

    /// <summary>快照只允许普通文件与真实目录。按扩展名及相对路径排序使相似内容相邻。</summary>
    internal static List<Source> Inventory(string root, CancellationToken token = default)
    {
        var result = new List<Source>();
        var names = new Names();
        var pending = new Stack<string>();
        CheckPlain(root);
        pending.Push(root);
        long bytes = 0;
        while (pending.TryPop(out var dir))
        {
            foreach (string path in Directory.EnumerateFileSystemEntries(dir))
            {
                token.ThrowIfCancellationRequested();
                bool directory = (CheckPlain(path) & FileAttributes.Directory) != 0;
                // Unix 的反斜线是文件名字符，不能将它静默映射成目录。
                string name = Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/');
                names.Add(name, directory);
                if (directory) { pending.Push(path); continue; }
                long size = new FileInfo(path).Length;
                CheckSize(name, size, bytes);
                bytes += size;
                result.Add(new(name, path, size));
            }
        }
        if (!names.Manifest) throw new InvalidDataException("Missing project.sgv.json.");
        return result.OrderBy(x => Path.GetExtension(x.Name), StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Name, StringComparer.Ordinal).ToList();
    }

    private static FileAttributes CheckPlain(string path)
    {
        var attr = File.GetAttributes(path);
        if ((attr & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
            throw new InvalidDataException($"Link or device in SGV workspace: {path}");
        return attr;
    }

    private static void CheckSize(string name, long size, long previous)
    {
        if (size < 0 || size > MaxBytes - previous || (name == "project.sgv.json" && size > MaxManifestBytes))
            throw new InvalidDataException($"SGV size limit exceeded by {name}.");
    }

    /// <summary>将快照流式写入 TAR；超出标准八进制长度或名称字段时写入 PAX 覆盖值。</summary>
    internal static void Write(Stream tar, List<Source> files, Action<long> progress, CancellationToken token)
    {
        var buffer = new byte[128 * 1024];
        long done = 0;
        foreach (var file in files)
        {
            token.ThrowIfCancellationRequested();
            bool longName = Utf8.GetByteCount(file.Name) > 100;
            bool longSize = file.Length >= 1L << 33;
            if (longName || longSize)
            {
                string attrs = (longName ? PaxRecord("path", file.Name) : "") +
                    (longSize ? PaxRecord("size", file.Length.ToString(CultureInfo.InvariantCulture)) : "");
                byte[] pax = Utf8.GetBytes(attrs);
                Header(tar, "PaxHeader", pax.Length, (byte)'x');
                tar.Write(pax);
                Pad(tar, pax.Length);
            }
            Header(tar, longName ? "PaxFile" : file.Name, longSize ? 0 : file.Length, (byte)'0');
            using var source = File.OpenRead(file.File);
            if (source.Length != file.Length) throw new IOException("SGV snapshot changed.");
            long left = file.Length;
            while (left > 0)
            {
                token.ThrowIfCancellationRequested();
                int count = source.Read(buffer, 0, (int)Math.Min(left, buffer.Length));
                if (count == 0) throw new EndOfStreamException(file.File);
                tar.Write(buffer, 0, count);
                left -= count;
                done += count;
                progress(done);
            }
            Pad(tar, file.Length);
        }
        tar.Write(Zero);
    }

    private static string PaxRecord(string key, string value)
    {
        string suffix = $" {key}={value}\n";
        int bytes = Utf8.GetByteCount(suffix);
        int n = bytes + 1;
        while (true)
        {
            string digits = n.ToString(CultureInfo.InvariantCulture);
            if (n == bytes + digits.Length) return digits + suffix;
            n = bytes + digits.Length;
        }
    }

    private static void Header(Stream tar, string name, long size, byte type)
    {
        var h = new byte[Block];
        Utf8.GetBytes(name, h);
        // 统一权限、所有者、时间、设备号及 padding，保证跨平台快照顺序与头部一致。
        Octal(h.AsSpan(100, 8), 420);
        Octal(h.AsSpan(108, 8), 0);
        Octal(h.AsSpan(116, 8), 0);
        Octal(h.AsSpan(124, 12), size);
        Octal(h.AsSpan(136, 12), 0);
        h.AsSpan(148, 8).Fill(32);
        h[156] = type;
        "ustar\0"u8.CopyTo(h.AsSpan(257));
        "00"u8.CopyTo(h.AsSpan(263));
        Octal(h.AsSpan(148, 7), h.Sum(b => (int)b));
        tar.Write(h);
    }

    private static void Octal(Span<byte> field, long n)
    {
        field[..^1].Fill((byte)'0');
        field[^1] = 0;
        for (int i = field.Length - 2; n != 0; i--, n >>= 3)
            field[i] = (byte)('0' + (n & 7));
    }

    private static int Padding(long size) => (int)((-size) & (Block - 1));
    private static void Pad(Stream stream, long size) => stream.Write(Zero, 0, Padding(size));

    private static long ReadOctal(ReadOnlySpan<byte> field)
    {
        long value = 0;
        var trimmed = field.Trim((byte)0).Trim((byte)' ').Trim((byte)0);
        foreach (byte b in trimmed)
        {
            if (b < '0' || b > '7') throw new InvalidDataException("Invalid TAR octal field.");
            value = checked(value * 8 + b - '0');
        }
        return value;
    }

    private static string Field(ReadOnlySpan<byte> bytes)
    {
        int end = bytes.IndexOf((byte)0);
        if (end >= 0 && bytes[end..].ContainsAnyExcept((byte)0)) throw new InvalidDataException("Invalid TAR string.");
        return Utf8.GetString(end < 0 ? bytes : bytes[..end]);
    }

    /// <summary>读取本地 PAX 属性时严格限制头的大小和合法字段，拒绝链接与稀疏文件等特殊语义。</summary>
    private static Dictionary<string, string> Pax(ReadOnlySpan<byte> data)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        while (!data.IsEmpty)
        {
            int space = data.IndexOf((byte)' ');
            if (space is < 1 or > 6 || !int.TryParse(data[..space], NumberStyles.None, CultureInfo.InvariantCulture, out int size) ||
                size <= space + 3 || size > data.Length || data[size - 1] != '\n')
                throw new InvalidDataException("Invalid TAR PAX record.");
            var pair = data[(space + 1)..(size - 1)];
            int eq = pair.IndexOf((byte)'=');
            if (eq < 1) throw new InvalidDataException("Invalid TAR PAX key.");
            string key = Utf8.GetString(pair[..eq]);
            if (key is not ("path" or "size" or "mtime" or "ctime" or "atime" or "uid" or "gid" or "uname" or "gname" or "comment" or "charset"))
                throw new InvalidDataException($"Unsupported TAR PAX attribute: {key}");
            if (!fields.TryAdd(key, Utf8.GetString(pair[(eq + 1)..])))
                throw new InvalidDataException("Duplicate TAR PAX attribute.");
            data = data[size..];
        }
        return fields;
    }

    /// <summary>验证 TAR 校验和、长度、类型、路径及尾部。root 为空时只做验证，不创建文件。</summary>
    internal static void Read(Stream tar, string? root, CancellationToken token, Action<long>? progress = null) =>
        ReadCore(tar, root, token, progress, null);

    // A preview may stop after the requested metadata. Extraction and integrity verification
    // always use Read(), which consumes the complete archive and validates its trailer.
    internal static void ReadMetadata(Stream tar, CancellationToken token, Func<string, long, bool> select,
        Func<string, byte[], bool> accept) =>
        ReadCore(tar, null, token, null, (name, size) => select(name, size) ? bytes => accept(name, bytes) : null);

    static void ReadCore(Stream tar, string? root, CancellationToken token, Action<long>? progress,
        Func<string, long, Func<byte[], bool>?>? metadata)
    {
        var header = new byte[Block];
        var buffer = new byte[128 * 1024];
        var names = new Names();
        Dictionary<string, string>? pax = null;
        long total = 0, metadataBytes = 0;
        // 同时约束归档上限和工作卷的实际剩余空间。保留少量空间供系统与编辑器恢复日志使用。
        long budget = MaxBytes;
        if (root != null)
        {
            try
            {
                string path = Path.GetFullPath(root + Path.DirectorySeparatorChar);
                var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                var drive = DriveInfo.GetDrives().Where(d => path.StartsWith(d.RootDirectory.FullName, comparison))
                    .MaxBy(d => d.RootDirectory.FullName.Length);
                if (drive != null)
                {
                    long free = drive.AvailableFreeSpace;
                    budget = Math.Min(budget, free - Math.Min(free / 20, 512L << 20));
                }
            }
            catch (Exception error) when (error is NotSupportedException or IOException or UnauthorizedAccessException)
            {
                // 某些移动沙盒隐藏挂载表，仍使用固定上限并让实际写入报告空间不足。
            }
        }
        int entries = 0;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            tar.ReadExactly(header);
            if (!header.AsSpan().ContainsAnyExcept((byte)0)) break;
            if (++entries > MaxEntries * 2) throw new InvalidDataException("Too many TAR records.");
            long sum = ReadOctal(header.AsSpan(148, 8));
            header.AsSpan(148, 8).Fill(32);
            if (header.Sum(b => (int)b) != sum || !header.AsSpan(257, 6).SequenceEqual("ustar\0"u8))
                throw new InvalidDataException("Invalid USTAR/PAX header.");
            byte type = header[156];
            long size = ReadOctal(header.AsSpan(124, 12));
            if (type is (byte)'x' or (byte)'g')
            {
                if (pax != null || size <= 0 || size > MaxPaxBytes || (metadataBytes += size) > (16 << 20))
                    throw new InvalidDataException("Invalid or excessive PAX metadata.");
                tar.ReadExactly(buffer, 0, (int)size);
                var attributes = Pax(buffer.AsSpan(0, (int)size));
                if (type == 'x') pax = attributes;
                // 全局头仅接受无路径语义的元数据，不能用它覆盖随后所有成员的名称或长度。
                else if (attributes.ContainsKey("path") || attributes.ContainsKey("size"))
                    throw new InvalidDataException("Invalid global PAX path or size.");
            }
            else
            {
                bool directory = type == '5';
                if (!directory && type != '0' && type != 0) throw new InvalidDataException("SGV only permits files and directories.");
                string name = Field(header.AsSpan(0, 100));
                string prefix = Field(header.AsSpan(345, 155));
                if (prefix.Length != 0) name = prefix + "/" + name;
                if (pax != null)
                {
                    if (pax.TryGetValue("path", out var path)) name = path;
                    if (pax.TryGetValue("size", out var length) &&
                        !long.TryParse(length, NumberStyles.None, CultureInfo.InvariantCulture, out size))
                        throw new InvalidDataException("Invalid PAX file length.");
                    pax = null;
                }
                if (directory && name.EndsWith('/')) name = name[..^1];
                names.Add(name, directory);
                CheckSize(name, size, total);
                total += size;
                if (total > budget) throw new IOException("Insufficient disk space for SGV extraction.");
                if (directory && size != 0) throw new InvalidDataException("TAR directory contains data.");
                string? output = root == null ? null : Path.Combine(root, name);
                if (output != null) Directory.CreateDirectory(directory ? output : Path.GetDirectoryName(output)!);
                using var file = output == null || directory ? null : new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                var accept = directory ? null : metadata?.Invoke(name, size);
                using var selected = accept == null ? null : new MemoryStream(checked((int)size));
                long left = size;
                while (left > 0)
                {
                    token.ThrowIfCancellationRequested();
                    int count = (int)Math.Min(left, buffer.Length);
                    tar.ReadExactly(buffer, 0, count);
                    file?.Write(buffer, 0, count);
                    selected?.Write(buffer, 0, count);
                    left -= count;
                    progress?.Invoke(total - left);
                }
                if (selected != null && accept!(selected.GetBuffer())) return;
            }
            int pad = Padding(size);
            tar.ReadExactly(buffer, 0, pad);
            if (buffer.AsSpan(0, pad).ContainsAnyExcept((byte)0)) throw new InvalidDataException("Invalid TAR padding.");
        }
        if (pax != null || !names.Manifest) throw new InvalidDataException("Incomplete SGV archive.");
        // 要求两个连续终止块。继续读取直至 XZ 尾部，CRC/索引/截断错误不会被 TAR 提前结束所掩盖。
        tar.ReadExactly(header);
        if (header.AsSpan().ContainsAnyExcept((byte)0)) throw new InvalidDataException("Invalid TAR end.");
        int trailing = 0, read;
        while ((read = tar.Read(buffer)) != 0)
        {
            trailing += read;
            if (trailing > 1024 * 1024 || buffer.AsSpan(0, read).ContainsAnyExcept((byte)0))
                throw new InvalidDataException("Excess data after TAR end.");
        }
        if (trailing % Block != 0) throw new InvalidDataException("Invalid TAR record padding.");
    }
}
