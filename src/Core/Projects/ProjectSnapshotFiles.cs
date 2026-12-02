using System.Security.Cryptography;

namespace KuroakiGimmick.Core;

/// <summary>在一个新建的歌曲目录内流式复制资源。只有显式可改写的 VSP 引用参与内容合并。</summary>
internal sealed class ProjectSnapshotFiles(string root, CancellationToken cancellation, bool resolveConflicts)
{
    readonly Dictionary<string, (string Name, string Source, string Hash)> files = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, string> imageHashes = new(StringComparer.Ordinal);
    readonly Dictionary<string, string> images = new(StringComparer.Ordinal);
    readonly byte[] buffer = new byte[128 * 1024];

    /// <summary>禁止隐式资源路径进入编辑器内部目录。迁移时从这些目录读取的显式资源另行命名。</summary>
    internal static bool WorkingName(string name) => name.Split('/').Any(part =>
        part.StartsWith('.') || part.EndsWith(".editor-assets", StringComparison.OrdinalIgnoreCase) ||
        part.EndsWith(".editor-texts", StringComparison.OrdinalIgnoreCase));

    /// <summary>确认相对路径的目标仍在歌曲目录内，所有分段均能在桌面和移动平台表示。</summary>
    internal static string Name(string name)
    {
        string portable = ChartExport.Portable(name);
        if (WorkingName(portable)) throw new InvalidDataException("SGV cannot contain an editor/cache path: " + name);
        return portable;
    }

    /// <summary>复制时计算摘要，检查取消和源文件长度变化；同一路径从不同来源收集时必须逐字节等价。</summary>
    internal string Copy(string source, string relative)
    {
        relative = Name(relative);
        source = Path.GetFullPath(source);
        if (files.TryGetValue(relative, out var existing))
        {
            if (existing.Name != relative || existing.Source != source && existing.Hash != Hash(source, null))
                throw new IOException("Conflicting project resource: " + relative);
            return relative;
        }
        string destination = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        string hash = Hash(source, output);
        files.Add(relative, (relative, source, hash));
        return relative;
    }

    /// <summary>保留首次出现的显式资源名。同名异内容仅在调用者确认处理冲突后追加序号。</summary>
    internal string Image(string source, string relative, string? expectedHash)
    {
        source = Path.GetFullPath(source);
        if (images.TryGetValue(source, out var previous)) return previous;
        relative = Name(relative);
        string hash;
        string target = relative;
        if (files.TryGetValue(target, out var occupied))
        {
            hash = source == occupied.Source ? occupied.Hash : Hash(source, null);
            if (hash == occupied.Hash) target = occupied.Name;
            else
            {
                if (!resolveConflicts) throw new Editing.ImageSaveConflictException(Path.GetFileName(relative));
                string prefix = relative[..^Path.GetExtension(relative).Length];
                for (int suffix = 2; files.ContainsKey(target); suffix++)
                    target = prefix + "_" + suffix + Path.GetExtension(relative);
            }
        }
        else hash = Hash(source, null);
        if (expectedHash != null && !hash.Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Staged image changed since import: " + source);
        // 相同后缀保证保留依赖扩展名选择解码器的行为。
        string key = hash + Path.GetExtension(target).ToLowerInvariant();
        if (!imageHashes.TryGetValue(key, out string? canonical))
        {
            canonical = Copy(source, target);
            if (files[canonical].Hash != hash) throw new IOException("Image changed while saving: " + source);
            imageHashes.Add(key, canonical);
        }
        images[source] = canonical;
        return canonical;
    }

    string Hash(string path, Stream? output)
    {
        cancellation.ThrowIfCancellationRequested();
        // 显式引用安装资源时提示作者，防止把宿主的字体、纹理或曲绘当作歌曲文件重新分发。
        if (ChartExport.Inside(path, Paths.Assets))
            throw new InvalidDataException("SGV 不包含应用内置资源 / Cannot package an application asset: " + path);
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, buffer.Length, FileOptions.SequentialScan);
        long expected = input.Length, count = 0;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        int read;
        while ((read = input.Read(buffer)) != 0)
        {
            cancellation.ThrowIfCancellationRequested();
            hash.AppendData(buffer, 0, read);
            output?.Write(buffer, 0, read);
            count += read;
        }
        if (count != expected) throw new IOException("Project resource changed while saving: " + path);
        return Convert.ToHexString(hash.GetHashAndReset());
    }
}
