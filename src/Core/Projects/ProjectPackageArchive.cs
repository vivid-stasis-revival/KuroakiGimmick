using System.Security.Cryptography;

namespace KuroakiGimmick.Core;

/// <summary>将不可变工程快照写入经过验证的独立 SGV，或将 SGV 解包到空的私有工作目录。</summary>
public static class ProjectPackageArchive
{
    private sealed record Parameters(int DictionaryMiB, int Nice, int Depth);

    // 完整包为 XZ，轻量包直接使用 TAR。探测后恢复位置，文件指纹仍覆盖全部字节。
    internal static bool IsCompressed(Stream source)
    {
        long position = source.Position;
        Span<byte> signature = stackalloc byte[6];
        source.ReadExactly(signature);
        source.Position = position;
        return signature.SequenceEqual(new byte[] { 0xfd, 0x37, 0x7a, 0x58, 0x5a, 0 });
    }

    /// <summary>写入、读回并校验候选包，最终在目标目录内原子替换。调用者应在后台线程执行。</summary>
    public static void Write(string snapshotDirectory, string destination, bool extreme = false,
        Action<string, double>? progress = null, CancellationToken token = default, bool lightweight = false)
    {
        token.ThrowIfCancellationRequested();
        var files = ProjectPackageTar.Inventory(Path.GetFullPath(snapshotDirectory), token);
        long bytes = files.Sum(f => f.Length);
        destination = Path.GetFullPath(destination);
        string? best = null;
        var candidates = Candidates(bytes, extreme && !lightweight);
        try
        {
            for (int index = 0; index < candidates.Count; index++)
            {
                var parameters = candidates[index];
                // Report the fraction of the entire archive job, including every extreme-mode candidate.
                void Report(string stage, double withinCandidate) =>
                    progress?.Invoke(stage, (index + withinCandidate) / candidates.Count);
                token.ThrowIfCancellationRequested();
                string candidate = Path.Combine(Path.GetDirectoryName(destination)!, $".sgv-{Guid.NewGuid():N}.tmp");
                try
                {
                    byte[] expectedHash;
                    Report("Compress", 0);
                    using (var output = new FileStream(candidate, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    using (var xz = lightweight ? null : new ProjectXzStream(output, true, parameters.DictionaryMiB, parameters.Nice, parameters.Depth, token))
                    using (var hash = SHA256.Create())
                    {
                        using var measured = new CryptoStream((Stream?)xz ?? output, hash, CryptoStreamMode.Write, leaveOpen: true);
                        ProjectPackageTar.Write(measured, files, done => Report("Compress", .75 * Fraction(done, bytes)), token);
                        measured.FlushFinalBlock();
                        expectedHash = hash.Hash!;
                        xz?.Finish();
                        output.Flush(true);
                    }
                    Report("Verify", .75);
                    using (var input = File.OpenRead(candidate))
                    using (var xz = lightweight ? null : new ProjectXzStream(input, false, token: token))
                    using (var hash = SHA256.Create())
                    using (var measured = new CryptoStream((Stream?)xz ?? input, hash, CryptoStreamMode.Read))
                    {
                        ProjectPackageTar.Read(measured, null, token, done => Report("Verify", .75 + .25 * Fraction(done, bytes)));
                        if (!expectedHash.AsSpan().SequenceEqual(hash.Hash))
                            throw new InvalidDataException("SGV snapshot verification failed.");
                    }
                    if (best == null || new FileInfo(candidate).Length < new FileInfo(best).Length)
                    {
                        if (best != null) File.Delete(best);
                        best = candidate;
                    }
                }
                catch (Exception error) when (best != null && error is OutOfMemoryException or InvalidDataException)
                {
                    // 候选字典申请或完整性检查失败，仍保有已经验证的最小包。
                }
                finally { if (candidate != best) File.Delete(candidate); }
            }
            token.ThrowIfCancellationRequested();
            File.Move(best!, destination, overwrite: true);
            best = null;
        }
        finally { if (best != null) File.Delete(best); }
    }

    private static double Fraction(long done, long total) => total == 0 ? 1 : Math.Min(1, (double)done / total);

    private static List<Parameters> Candidates(long bytes, bool extreme)
    {
        var result = new List<Parameters> { new(64, 0, 0) };
        if (!extreme) return result;
        long memory = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        // 所有平台都能用 96 MiB 预算解码。128/256 MiB 候选即使在桌面写入也无法满足该约束。
        foreach (int dictionary in new[] { 16, 32, 64, 128, 256 })
        {
            long size = (long)dictionary << 20;
            if (size + (8L << 20) > (96L << 20) || (dictionary > 16 && bytes < size / 2)) continue;
            if (memory > 0 && size * 12 > memory / 2) continue;
            result.Add(new(dictionary, 128, 256));
            if (bytes >= size) result.Add(new(dictionary, 273, 768));
        }
        return result;
    }

    /// <summary>校验并解压到专用空目录。异常时只清理本次解包生成的未打开文件。</summary>
    public static void Extract(string packagePath, string emptyDirectory, CancellationToken token = default)
    {
        using var source = File.OpenRead(packagePath);
        Extract(source, emptyDirectory, token, IsCompressed(source));
    }

    /// <summary>从调用方已经固定身份的包流解包。流从当前位置开始，所有权保留在调用方。</summary>
    internal static void Extract(Stream package, string emptyDirectory, CancellationToken token = default, bool compressed = true)
    {
        token.ThrowIfCancellationRequested();
        string root = Path.GetFullPath(emptyDirectory);
        Directory.CreateDirectory(root);
        // 外层可处于系统的符号链接目录（如 macOS 的 /tmp），但工作目录自身不能是链接。
        if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0 || Directory.EnumerateFileSystemEntries(root).Any())
            throw new IOException("SGV extraction requires an empty private directory.");
        try
        {
            using var xz = compressed ? new ProjectXzStream(package, false, token: token) : null;
            ProjectPackageTar.Read(xz ?? package, root, token);
        }
        catch
        {
            // 入口检查时此目录为空。仅删除解析器能创建的两个顶层名称，保留调用方拥有的根目录。
            File.Delete(Path.Combine(root, "project.sgv.json"));
            string song = Path.Combine(root, "song");
            if (Directory.Exists(song)) Directory.Delete(song, recursive: true);
            throw;
        }
    }
}
