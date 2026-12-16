// 处理最近打开项的来源路径与用于界面的显示文字。

using System.Text.Json;

namespace KuroakiGimmick.Core;

/// <summary>
/// 最近打开列表一行的标题。谱面文件名就是难度（ENCORE.vsc、BACKSTAGE.vsb），直接把文件名当标题，
/// 列表里看到的是一排难度名而不是歌；这里按歌曲目录的 info.json / shatterinfo.json 还原成
/// "曲名 / 曲师 @ 难度  LV.等级"，与左栏难度条取自同一套歌曲信息。
/// 只负责算文字，不缓存：读盘由调用方按自己的绘制节奏决定，Draw 里不该每帧读 JSON。
/// </summary>
public static class RecentSource
{
    /// <summary>
    /// 最近列表的一行：<c>Path</c> 决定点什么、能不能点，<c>Title</c> 只决定怎么显示。
    /// 欢迎页与原生菜单共用它，两处入口不会各显示各的。
    /// </summary>
    /// <param name="Path">打开时使用的路径。</param>
    /// <param name="Title">列表中使用的标题。</param>
    public sealed record Item(string Path, string Title);

    /// <summary>
    /// 一行标题。歌曲信息读不到（没有信息文件、只有一张散落的谱面、路径已经不存在）时退回原来的
    /// 文件名写法，不因为缺一份 info.json 就让整行消失；读取失败同样只退回文件名。
    /// </summary>
    /// <param name="path">最近打开项的路径。</param>
    /// <returns>用于最近列表的显示标题。</returns>
    public static string Title(string path, CancellationToken token = default)
    {
        string fallback = FileName(path);
        try
        {
            if (path.EndsWith(".sgv", StringComparison.OrdinalIgnoreCase))
                return ArchiveTitle(path, fallback, token);
            if (path.EndsWith(".sgv.json", StringComparison.OrdinalIgnoreCase))
            {
                if (new FileInfo(path).Length > 32L << 20) return fallback;
                using var stream = File.OpenRead(path);
                var project = AppJson.Deserialize<ViewerProject>(stream, ViewerProject.Json);
                if (project == null || project.Version is not (1 or 2)) return fallback;
                string dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
                string? basis = project.Chart ?? project.Gimmick ?? project.Images;
                SongInfo? info = basis == null ? null : SongInfo.Read(Path.GetDirectoryName(Path.GetFullPath(basis, dir))!);
                if (info == null && project.MpfSourceRoot is { Length: > 0 } root)
                    info = SongInfo.Read(Path.GetFullPath(root, dir));
                return ProjectTitle(project, info, fallback);
            }
            if (!TrySong(path, out string directory, out string difficulty))
            {
                return fallback;
            }
            var view = SongInfo.Read(directory)?.Effective(difficulty);
            if (view == null)
            {
                return fallback;
            }
            // 信息文件里连曲名都没有（有谱包只写难度槽）时用目录名——文件名在这里等于难度名，拿它当曲名
            // 会写出 "ENCORE @ BACKSTAGE" 这种读不通的标题。
            string name = view.Name ?? view.FormattedName ?? new DirectoryInfo(directory).Name;
            return Compose(name, view.Artist, view.DisplayDifficulty, SongInfo.Level(view));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException or JsonException or NotSupportedException or DllNotFoundException or EntryPointNotFoundException)
        {
            return fallback;
        }
    }

    static string? Difficulty(ViewerProject p) => p.Chart != null ? SongFiles.Difficulty(p.Chart) :
        p.MpfSourceDifficulty ?? ((p.Gimmick ?? p.Images) is string source ? SongFiles.Difficulty(source) : null);

    static string ProjectTitle(ViewerProject project, SongInfo? info, string fallback)
    {
        string? diff = Difficulty(project);
        var view = diff == null ? null : info?.Effective(diff);
        string? name = project.SongName ?? view?.Name ?? view?.FormattedName;
        if (string.IsNullOrWhiteSpace(name)) return string.IsNullOrWhiteSpace(project.Title) ? fallback : project.Title;
        return Compose(name, project.SongArtist ?? view?.Artist, view?.DisplayDifficulty ?? diff,
            project.SongLevel ?? (view == null ? null : SongInfo.Level(view)));
    }

    static string ArchiveTitle(string path, string fallback, CancellationToken token)
    {
        using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        using var xz = ProjectPackageArchive.IsCompressed(file) ? new ProjectXzStream(file, false, token: token) : null;
        ViewerProject? project = null;
        JsonElement? main = null, alternative = null, side = null;
        ProjectPackageTar.ReadMetadata((Stream?)xz ?? file, token,
            (name, size) => name == ProjectSnapshot.ManifestName ||
                (size <= 4L << 20 && name.StartsWith("song/", StringComparison.Ordinal) &&
                 !name.AsSpan(5).Contains('/') && SongInfo.IsInfoFile(name)),
            (name, bytes) =>
            {
                if (name == ProjectSnapshot.ManifestName)
                    project = AppJson.Deserialize<ViewerProject>(new MemoryStream(bytes), ViewerProject.Json);
                else
                {
                    using var stream = new MemoryStream(bytes);
                    using var reader = new StreamReader(stream); // accept UTF-8 BOM like SongInfo.Read
                    using var json = JsonDocument.Parse(reader.ReadToEnd());
                    var value = json.RootElement.Clone();
                    switch (Path.GetFileName(name).ToLowerInvariant())
                    {
                        case "info.json": main = value; break;
                        case "song.json": alternative = value; break;
                        case SongInfo.ShatterFile: side = value; break;
                    }
                }
                if (project == null || main == null) return false;
                if (side != null) return true;
                // 无普通等级的别名仍需等待 shatterinfo.json，不能在读到 info.json 时提前结束。
                string difficulty = Difficulty(project) ?? "";
                return SongInfo.Normalize(difficulty) != "SHATTER" &&
                    SongInfo.FromMetadata(main, null)?.Effective(difficulty) is { Level: not null } or { Constant: not null };
            });
        return project?.Version == 2 ? ProjectTitle(project, SongInfo.FromMetadata(main ?? alternative, side), fallback) : fallback;
    }

    /// <summary>
    /// 散谱与歌曲目录直接使用关联的歌曲信息。
    /// 目录取 <see cref="SongFiles.PreferredChart"/> 选中的那张谱面，与点进去真正打开的是同一个难度。
    /// </summary>
    static bool TrySong(string path, out string directory, out string difficulty)
    {
        directory = difficulty = "";
        if (Directory.Exists(path))
        {
            if (SongFiles.PreferredChart(path) is not { } chart)
            {
                return false;
            }
            directory = path;
            difficulty = SongFiles.Difficulty(chart);
            return true;
        }
        if (Path.GetExtension(path).ToLowerInvariant() is not (".vsb" or ".vsc" or ".vsm" or ".vsp"))
        {
            return false;
        }
        directory = Path.GetDirectoryName(path) ?? "";
        if (directory.Length == 0)
        {
            return false;
        }
        difficulty = SongFiles.Difficulty(path);
        return true;
    }

    /// <summary>缺项逐段省略：没有曲师就不画那一截，没有等级就不画 LV.，难度名照常显示。</summary>
    static string Compose(string name, string? artist, string? difficulty, string? level)
    {
        string text = artist is { Length: > 0 } ? name + " / " + artist : name;
        if (difficulty is { Length: > 0 })
        {
            text += " @ " + difficulty;
        }
        return level is { Length: > 0 } ? text + "  LV." + level : text;
    }

    /// <summary>原来的文件名写法：工程去掉 .sgv 或 .sgv.json 后缀，其余保留扩展名（目录给出目录名）。</summary>
    internal static string FileName(string path)
    {
        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        return name.EndsWith(".sgv.json", StringComparison.OrdinalIgnoreCase) ? name[..^9] :
            name.EndsWith(".sgv", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }
}
