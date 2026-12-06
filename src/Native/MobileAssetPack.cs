// 在暂存目录验证并安装移动端 ZIP 资源包。

#if KG_MOBILE
using System.IO.Compression;
using KuroakiGimmick.Core;

namespace KuroakiGimmick.Native;

internal static class MobileAssetPack
{
    internal static bool Ready(string directory)
    {
        if (!File.Exists(Path.Combine(directory, "Brand", "kuroaki.png"))) return false;
        try
        {
            _ = NoteSkinProfile.Load(directory);
            return true; // Shader packs accelerate startup but are not required.
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or System.Text.Json.JsonException) { return false; }
    }

    // 资源包由用户提供，暂存阶段保留已安装且可用的资源包。
    internal static string Install(string zip, string root)
    {
        string staging = Path.Combine(root, "AssetImport-" + Guid.NewGuid().ToString("N"));
        string destination = Path.Combine(root, "Assets");
        Directory.CreateDirectory(staging);
        try
        {
            using var archive = ZipFile.OpenRead(zip);
            if (archive.Entries.Count > 20000 || archive.Entries.Sum(e => e.Length) > 2L * 1024 * 1024 * 1024)
                throw new InvalidDataException("Resource ZIP exceeds the import limit.");
            foreach (var e in archive.Entries)
                if (e.FullName.Contains('\\') || e.FullName.Split('/').Contains("..") || e.FullName.StartsWith('/') ||
                    (e.ExternalAttributes >> 16 & 0xF000) == 0xA000)
                    throw new InvalidDataException("Unsafe resource ZIP path.");
            archive.ExtractToDirectory(staging);
            string assets = Directory.Exists(Path.Combine(staging, "Assets")) ? Path.Combine(staging, "Assets") : staging;
            if (!Ready(assets)) throw new InvalidDataException("ZIP must contain Assets/Brand and a complete note skin.");
            // 保留已有的不完整或用户自行创建的目录，以免丢失其中的文件。
            string backup = destination + "-previous-" + Guid.NewGuid().ToString("N");
            bool hadPrevious = Directory.Exists(destination);
            if (hadPrevious) Directory.Move(destination, backup);
            try { Directory.Move(assets, destination); }
            catch { if (hadPrevious) Directory.Move(backup, destination); throw; }
            return destination;
        }
        finally { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
    }
}
#endif
