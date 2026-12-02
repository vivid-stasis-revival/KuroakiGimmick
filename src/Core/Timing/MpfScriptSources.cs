namespace KuroakiGimmick.Core;

/// <summary>播放和导出共用的 CGMK 脚本查找规则，独立于编辑器工作副本的文件名。</summary>
internal static class MpfScriptSources
{
    internal sealed record Result(string? Root, string Difficulty,
        IReadOnlyDictionary<string, string> Files, IReadOnlyList<string> Errors);

    internal static string? Root(ViewerProject project) => project.MpfSourceRoot ?? SongFiles.Root(project);
    internal static string Difficulty(ViewerProject project) => project.MpfSourceDifficulty
        ?? SongFiles.Difficulty(project.Chart ?? project.Gimmick ?? project.Images ?? "ENCORE.vsm");

    // SaveCopy 将 Gimmick 替换为工作文件前须保存原歌曲身份。
    internal static void Preserve(ViewerProject project)
    {
        project.MpfSourceRoot ??= Root(project);
        project.MpfSourceDifficulty ??= Difficulty(project);
    }

    /// <summary>工程同时保留同名的难度和 GLOBAL 源；分别调用运行时目录解析，避免丢失被难度覆盖的 GLOBAL 文件。</summary>
    internal static IEnumerable<string> ProjectFiles(string root, string difficulty)
    {
        var specific = FindFiles(root, difficulty);
        var global = FindFiles(root, "GLOBAL");
        if (specific.Errors.Concat(global.Errors).FirstOrDefault() is { } error) throw new IOException(error);
        return specific.Files.Values.Concat(global.Files.Values).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
    }

    internal static Result Resolve(ViewerProject project) => FindFiles(Root(project), Difficulty(project));

    internal static Result FindFiles(string? root, string difficulty)
    {
        var catalog = KenomaGMK.Runtime.Mpf.MpfSourceCatalog.FindFiles(root, difficulty);
        return new(catalog.Root, catalog.Difficulty, catalog.Files, catalog.Errors);
    }
}
