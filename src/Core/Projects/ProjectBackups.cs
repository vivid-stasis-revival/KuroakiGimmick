// 管理按工程隔离的备份历史及保存事务的恢复文件。

using System.Security.Cryptography;
using System.Text;

namespace KuroakiGimmick.Core;

internal static partial class ProjectBackups
{
    // 专项回归将工程数据定向至临时目录，避免写入真实用户的历史记录。
    internal static readonly AsyncLocal<string?> TestStorage = new();
    internal static string UserDirectory => TestStorage.Value ?? Paths.LogDirectory;

    static string ProjectKey(string path)
    {
        string full = Path.GetFullPath(path);
        if (OperatingSystem.IsWindows()) full = full.ToUpperInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(full)))[..24];
    }
    // V1 引用的是持久文件，不可放进会被回收的 V2 解包工作区或轮转的历史快照。
    internal static string WorkingRoot => Path.Combine(UserDirectory, "ProjectFiles");
    internal static string WorkingFolder(string path) => Path.Combine(WorkingRoot, ProjectKey(path));
    // 工程在移动时不能把应用目录内的工作文件一起视作相对移动的歌曲资源。
    internal static string? Reference(string directory, string? file)
    {
        if (file == null) return null;
        string full = Path.GetFullPath(file);
        return full.StartsWith(WorkingRoot + Path.DirectorySeparatorChar,
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
            ? full : Path.GetRelativePath(directory, full);
    }
    internal static string StorageRoot(string path) => Path.Combine(UserDirectory, "ProjectHistory", ProjectKey(path));
    internal static string Folder(string path) => Path.Combine(StorageRoot(path), "backup", Path.GetFileName(path));

    internal static IEnumerable<string> Files(string path) => BackupEntries(path).Select(e => e.File);

    // 伴生文件现在可能在另一个卷。只相对于各自的根计算快照内路径，绝不把 ../ 带到备份目录。
    static IEnumerable<(string File, string Name)> BackupEntries(string path)
    {
        if (File.Exists(path)) yield return (path, Path.GetFileName(path));
        if (path.EndsWith(".sgv", StringComparison.OrdinalIgnoreCase)) yield break;
        string working = WorkingFolder(path);
        // 首次迁移时，新位置可能已有预复制的资源，但旧清单仍指向原目录。只备份一套；
        // 成功保存后不再扫描旧目录，避免重复归档整份音源、曲绘和已失效的旧资源。
        if (!File.Exists(Path.Combine(working, Path.GetFileName(path)[..^9] + ".editor.vsm")) &&
            Directory.Exists(OldWorkingFolder(path)))
        {
            working = OldWorkingFolder(path);
            RejectLink(Path.GetDirectoryName(Path.GetDirectoryName(working)!)!);
            RejectLink(Path.GetDirectoryName(working)!);
        }
        if (Directory.Exists(working))
            foreach (string file in WorkingFiles(working))
                yield return (file, Path.Combine("files", Path.GetRelativePath(working, file)));
        foreach (string file in LegacyFiles(path))
            yield return (file, Path.GetRelativePath(Path.GetDirectoryName(path)!, file));
    }

    static IEnumerable<string> WorkingFiles(string directory)
    {
        RejectLink(directory);
        foreach (string entry in Directory.EnumerateFileSystemEntries(directory))
        {
            if (Directory.Exists(entry))
            {
                foreach (string child in WorkingFiles(entry)) yield return child;
            }
            else
            {
                RejectLink(entry);
                yield return entry;
            }
        }
    }

    internal static IEnumerable<string> LegacyFiles(string path)
    {
        string dir = Path.GetDirectoryName(path)!, stem = Path.GetFileName(path)[..^9];
        foreach (string suffix in new[] { ".editor.vsm", ".editor.vsp", ".editor_cgmk_config.json" })
        {
            string file = Path.Combine(dir, stem + suffix);
            if (File.Exists(file)) yield return file;
        }
        foreach (string suffix in new[] { ".editor-assets", ".editor-texts" })
        {
            string folder = Path.Combine(dir, stem + suffix);
            if (Directory.Exists(folder))
                foreach (string file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)) yield return file;
        }
    }

    internal static void ArchiveLegacy(string path)
    {
        MigrateHistory(path);
        var files = LegacyFiles(path).ToList();
        files.AddRange(files.Append(path).Select(f => f + ".bak").Where(File.Exists).ToArray());
        if (files.Count == 0) return;
        string root = Path.Combine(StorageRoot(path), "legacy", Path.GetFileName(path), Guid.NewGuid().ToString("N"));
        foreach (string file in files)
        {
            string target = Path.Combine(root, Path.GetRelativePath(Path.GetDirectoryName(path)!, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
        // 跨卷归档须在副本完整且校验通过后才能移除源文件。
        foreach (string file in files)
            VerifyFile(file, Path.Combine(root, Path.GetRelativePath(Path.GetDirectoryName(path)!, file)));
        foreach (string file in files)
        {
            VerifyFile(file, Path.Combine(root, Path.GetRelativePath(Path.GetDirectoryName(path)!, file)));
            File.Delete(file);
        }
        string stem = Path.GetFileName(path)[..^9];
        foreach (string suffix in new[] { ".editor-assets", ".editor-texts" })
        {
            string folder = Path.Combine(Path.GetDirectoryName(path)!, stem + suffix);
            if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        }
    }

    internal static void Write(string path, IReadOnlyDictionary<string, byte[]> files)
    {
        string transaction = Path.Combine(StorageRoot(path), "tmp", Guid.NewGuid().ToString("N"));
        var targets = files.Keys.ToArray();
        var originals = targets.Select(f => File.Exists(f) ? File.ReadAllBytes(f) : null).ToArray();
        int committed = 0;
        bool removable = true;
        try
        {
            Directory.CreateDirectory(transaction);
            for (int i = 0; i < targets.Length; i++)
            {
                File.WriteAllBytes(Path.Combine(transaction, i + ".new"), files[targets[i]]);
                if (originals[i] is { } bytes) File.WriteAllBytes(Path.Combine(transaction, i + ".old"), bytes);
            }
            File.WriteAllLines(Path.Combine(transaction, "targets.txt"), targets);
            Create(path);
            for (int i = 0; i < targets.Length; i++)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(targets[i])!);
                Publish(Path.Combine(transaction, i + ".new"), targets[i]);
                committed++;
            }
        }
        catch
        {
            for (int i = committed - 1; i >= 0; i--)
            {
                try
                {
                    if (originals[i] != null) Publish(Path.Combine(transaction, i + ".old"), targets[i]);
                    else File.Delete(targets[i]);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    removable = false;
                }
            }
            throw;
        }
        finally
        {
            if (removable && Directory.Exists(transaction))
            {
                try
                {
                    Directory.Delete(transaction, true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Console.Error.WriteLine("[save] " + ex.Message);
                }
            }
        }
    }

    // 清单可能在外接盘，跨卷 Move 不能保证原子替换。只在目标旁短暂创建一个文件，不建目录。
    static void Publish(string staged, string target)
    {
        string temp = Path.Combine(Path.GetDirectoryName(target)!, ".tmp-" + Guid.NewGuid().ToString("N"));
        try
        {
            File.Copy(staged, temp, false);
            File.Move(temp, target, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    internal static void Create(string path)
    {
        MigrateHistory(path);
        if (!File.Exists(path)) return;
        string root = Folder(path), token = DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffffff") + "-" + Guid.NewGuid().ToString("N");
        string temporary = Path.Combine(root, ".tmp-" + token);
        try
        {
            foreach (var (file, name) in BackupEntries(path))
            {
                string target = Path.Combine(temporary, name);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }
            Directory.Move(temporary, Path.Combine(root, token));
        }
        finally
        {
            if (Directory.Exists(temporary)) Directory.Delete(temporary, true);
        }
    }

    /// <summary>按块复制并计算包指纹，允许取消较大的覆盖备份或文件校验。</summary>
    internal static string CopyAndHash(Stream source, Stream? destination, CancellationToken token)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[128 * 1024];
        int count;
        while ((count = source.Read(buffer)) != 0)
        {
            token.ThrowIfCancellationRequested();
            hash.AppendData(buffer, 0, count);
            destination?.Write(buffer, 0, count);
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    /// <summary>单文件工程直接备份已提交的包，校验上一版指纹后才发布备份目录。</summary>
    internal static void CreatePackage(string path, string? expected, CancellationToken token)
    {
        if (expected == null) return;
        string root = Folder(path), name = DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffffff") + "-" + Guid.NewGuid().ToString("N");
        string staging = Directory.CreateDirectory(Path.Combine(root, ".tmp-" + name)).FullName;
        try
        {
            using var source = File.OpenRead(path);
            using (var copy = File.Create(Path.Combine(staging, Path.GetFileName(path))))
            {
                if (CopyAndHash(source, copy, token) != expected)
                    throw new IOException("Project changed during backup: " + path);
                copy.Flush(true);
            }
            token.ThrowIfCancellationRequested();
            Directory.Move(staging, Path.Combine(root, name));
        }
        finally
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
        }
    }

    internal static void Prune(string path)
    {
        string root = Folder(path);
        if (!Directory.Exists(root)) return;
        foreach (string folder in Directory.EnumerateDirectories(root)
            .Where(d => File.Exists(Path.Combine(d, Path.GetFileName(path))))
            .OrderByDescending(d => Path.GetFileName(d), StringComparer.Ordinal).Skip(20))
        {
            try
            {
                Directory.Delete(folder, true);
            }
            catch (IOException ex)
            {
                Console.Error.WriteLine("[backup] " + ex.Message);
            }
            catch (UnauthorizedAccessException ex)
            {
                Console.Error.WriteLine("[backup] " + ex.Message);
            }
        }
    }
}
