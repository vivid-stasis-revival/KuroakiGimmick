using System.Security.Cryptography;

namespace KuroakiGimmick.Core;

/// <summary>每次打开或另存分配独立可写目录。工作目录随用户数据保存，进程退出不会清空待恢复的源文件。</summary>
internal static class ProjectWorkspace
{
    static readonly object State = new();
    static readonly HashSet<string> owned = new(StringComparer.Ordinal);
    static readonly Dictionary<Guid, HashSet<string>> drafts = [];

    static ProjectWorkspace()
    {
        // 只有正常退出才回收本进程建立的干净目录。崩溃后留下的快照可通过其清单重新打开。
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            string[] removable;
            lock (State) removable = owned.Except(drafts.Values.SelectMany(paths => paths)).ToArray();
            foreach (string path in removable)
                try { if (Directory.Exists(path)) Directory.Delete(path, true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { Console.Error.WriteLine("[workspace] " + ex.Message); }
        };
    }

    internal static void Protect(Guid owner, params string?[] paths)
    {
        lock (State)
        {
            if (!drafts.TryGetValue(owner, out var keep)) drafts.Add(owner, keep = []);
            foreach (string? path in paths)
                if (path != null)
                    for (var dir = new DirectoryInfo(path); dir != null; dir = dir.Parent)
                        if (owned.Contains(dir.FullName)) { keep.Add(dir.FullName); break; }
        }
    }

    internal static void Release(Guid owner)
    {
        lock (State) drafts.Remove(owner);
    }

    internal static string Create()
    {
        string directory = Path.Combine(ProjectBackups.UserDirectory, "ProjectWorkspaces", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        lock (State) owned.Add(directory);
        return directory;
    }

    internal static void RemoveUnopened(string directory)
    {
        try
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
            lock (State) owned.Remove(directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Console.Error.WriteLine("[workspace] " + ex.Message); }
    }

    /// <summary>仅失败的全新解包目录可以删除，已经进入编辑流程的目录可能含有未提交的草稿。</summary>
    internal static ViewerProject Open(string path)
    {
        string directory = Create();
        try
        {
            // 锁住同一文件身份直到解包和记录指纹完成，防止用新包的指纹覆盖别人提交的更改。
            using var source = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            bool compressed = ProjectPackageArchive.IsCompressed(source);
            using var hash = SHA256.Create();
            using var measured = new CryptoStream(source, hash, CryptoStreamMode.Read);
            ProjectPackageArchive.Extract(measured, directory, compressed: compressed);
            string digest = Convert.ToHexString(hash.Hash!);
            var project = ProjectSnapshot.ReadManifest(directory, compressed ? null : path);
            project.PackageDirectory = directory;
            project.PackageHash = digest;
            return project;
        }
        catch
        {
            RemoveUnopened(directory);
            throw;
        }
    }
}
