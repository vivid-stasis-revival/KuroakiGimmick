using System.Text.Json.Nodes;
using KuroakiGimmick.Core.Editing;

namespace KuroakiGimmick.Core;

internal sealed partial class ProjectSnapshot
{
    internal const string ManifestName = "project.sgv.json";

    /// <summary>在调用引擎前检查显式清单及能间接打开文件的 VSM、VSP、配置和歌曲元数据。</summary>
    internal static ViewerProject ReadManifest(string directory, string? lightPackagePath = null)
    {
        string manifest = Path.Combine(directory, ManifestName);
        if (new FileInfo(manifest).Length > 32L << 20) throw new InvalidDataException("SGV manifest exceeds 32 MiB.");
        using var stream = File.OpenRead(manifest);
        var p = AppJson.Deserialize<ViewerProject>(stream, Compact) ?? throw new InvalidDataException("Empty SGV manifest.");
        if (p.Version != 2 || string.IsNullOrWhiteSpace(p.CreatedWith)) throw new InvalidDataException("Expected SGV V2 with CreatedWith.");
        if ((p.LinkedFiles != null) != (lightPackagePath != null))
            throw new InvalidDataException("SGV container and linked source manifest do not match.");
        string song = Path.GetFullPath("song", directory);
        // 恢复工作副本也可以直接打开，须阻止外部在工作目录中植入链接。
        if (!Directory.Exists(song) || (File.GetAttributes(song) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Missing or linked SGV song directory.");
        string Relative(string name)
        {
            if (name.Contains('\\')) throw new InvalidDataException("SGV paths must use /: " + name);
            return ProjectSnapshotFiles.Name(name);
        }
        string SongPath(string name) => ResourcePaths.ContainedFile(song, Relative(name));
        string? Resolve(string? value)
        {
            if (value == null) return null;
            if (!value.StartsWith("song/", StringComparison.Ordinal))
                throw new InvalidDataException("SGV reference outside song/: " + value);
            return SongPath(value[5..]);
        }
        Unsupported(p, song);
        if (p.MpfSourceRoot != null && p.MpfSourceRoot != "song")
            throw new InvalidDataException("Invalid SGV MPF source root.");
        if (p.MpfSourceDifficulty != null) Component(p.MpfSourceDifficulty);
        p.MpfSourceRoot = song;
        p.Chart = Resolve(p.Chart);
        p.Gimmick = Resolve(p.Gimmick);
        p.Audio = Resolve(p.Audio);
        p.Jacket = Resolve(p.Jacket);
        p.Images = Resolve(p.Images);
        p.WindowMotion = Resolve(p.WindowMotion);
        // Session 对显式路径按其角色解析。防止伪装成普通 .txt 的 VSP 绕过下方声明检查。
        if (p.Chart != null && Path.GetExtension(p.Chart).ToLowerInvariant() is not (".vsc" or ".vsb") ||
            p.Gimmick != null && !p.Gimmick.EndsWith(".vsm", StringComparison.OrdinalIgnoreCase) ||
            p.Images != null && !p.Images.EndsWith(".vsp", StringComparison.OrdinalIgnoreCase) ||
            p.WindowMotion != null && !p.WindowMotion.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Unexpected SGV source extension.");
        if (p.TextFiles != null) p.TextFiles = p.TextFiles.ToDictionary(x => x.Key, x =>
        {
            if (x.Key.Length != 0) Component(x.Key);
            return Resolve(x.Value) ?? throw new InvalidDataException("Missing SGV subtitle reference.");
        });
        // 把直接影响隐式查找根和难度身份的三个文件固定在 song/。其余显式资源可放入子目录。
        foreach (string? basis in new[] { p.Chart, p.Gimmick, p.Images })
            if (basis != null && Path.GetDirectoryName(basis) != song) throw new InvalidDataException("SGV chart sources must be directly under song/.");
        foreach (string file in Directory.EnumerateFiles(song))
        {
            string name = Path.GetFileName(file);
            string ext = Path.GetExtension(file).ToLowerInvariant();
            if (ext == ".vsm")
            {
                if (new FileInfo(file).Length > 64L << 20) throw new InvalidDataException("SGV VSM exceeds 64 MiB.");
                foreach (string line in File.ReadLines(file))
                    if (line.TrimStart().StartsWith('!')) RewriteStories(line, token => { SongPath(token); return token; });
            }
            else if (ext == ".vsp")
            {
                if (new FileInfo(file).Length > 16L << 20) throw new InvalidDataException("SGV VSP exceeds 16 MiB.");
                VspDocument.Rewrite(File.ReadAllText(file), token => { SongPath(token); return token; });
            }
            else if (SongInfo.IsInfoFile(name))
            {
                var obj = ObjectFile(file, 4);
                foreach (var (node, key) in MetaReferences(obj)) Relative(node[key]!.ToString());
            }
            else if (name.EndsWith("_cgmk_config.json", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("cgmk_config.json", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("window_movement.json", StringComparison.OrdinalIgnoreCase) || p.WindowMotion == file)
            {
                if (ObjectFile(file, 32)["ECG_WINDOW_MOVEMENT_FILE"] is JsonValue link)
                    SongPath(link.ToString());
            }
        }
        if (p.WindowMotion != null && Path.GetDirectoryName(p.WindowMotion) != song)
            throw new InvalidDataException("SGV configuration must be directly under song/.");
        if (p.LinkedFiles is { } links)
        {
            // 只允许三种显式外部输入。VSP、剧本、配置、MPF 等均已走上面的包内边界检查。
            foreach (var (role, relative) in links)
            {
                string path = ResolveLink(lightPackagePath!, role, relative);
                switch (role)
                {
                    case nameof(p.Chart) when p.Chart == null: p.Chart = path; break;
                    case nameof(p.Audio) when p.Audio == null: p.Audio = path; break;
                    case nameof(p.Jacket) when p.Jacket == null: p.Jacket = path; break;
                    default: throw new InvalidDataException("Conflicting SGV linked source: " + role);
                }
            }
            p.ImagePathsRelativeToVsp = true;
            p.Lightweight = true;
            p.LinkedFiles = null;
        }
        p.PackageDirectory = directory;
        return p;
    }

    static string ResolveLink(string packagePath, string role, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || relative.Contains('\\') || relative.Contains(':') ||
            Path.IsPathRooted(relative) || relative.Any(char.IsControl))
            throw new InvalidDataException("Expected a relative SGV link: " + relative);
        string extension = Path.GetExtension(relative).ToLowerInvariant();
        bool allowed = role switch
        {
            nameof(ViewerProject.Chart) => extension is ".vsc" or ".vsb",
            nameof(ViewerProject.Audio) => extension is ".ogg" or ".wav" or ".mp3" or ".flac" or ".m4a" or ".opus" or ".aac",
            nameof(ViewerProject.Jacket) => extension is ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".bmp",
            _ => false
        };
        if (!allowed) throw new InvalidDataException("Invalid SGV linked source: " + role + " " + relative);
        string path = Path.GetFullPath(relative, Path.GetDirectoryName(Path.GetFullPath(packagePath))!);
        if (!File.Exists(path)) throw new FileNotFoundException("Missing linked " + role + " / 轻量工程缺少外部文件: " + path, path);
        if (ExportFiles.IsLinked(new FileInfo(path))) throw new IOException("Linked file is a symlink: " + path);
        return path;
    }

    static JsonObject ObjectFile(string path, int maxMiB)
    {
        using var input = File.OpenRead(path);
        if (input.Length > (long)maxMiB << 20) throw new InvalidDataException("SGV JSON exceeds its size limit: " + path);
        return JsonNode.Parse(input) as JsonObject ?? throw new InvalidDataException("Expected a JSON object: " + path);
    }

    /// <summary>识别由宿主发现的额外定义、资源目录和预览清单，在迁移前给出具体依赖名。</summary>
    static void Unsupported(ViewerProject p, string? root)
    {
        var external = new List<string>();
        foreach (string? path in new[] { p.FxProfile, p.GameUi, p.GimmickAssets, p.GimmickDefinition })
            if (path != null) external.Add(path);
        // 游戏 HUD 的两种选项，以及原版渲染器使用的署名/终端字体，均由宿主自带资源提供。
        string font = ViewerSettings.FontResource(p.GameUiFont ?? ViewerSettings.DefaultFont);
        if (font is not (ViewerSettings.DefaultFont or ViewerSettings.MonacoFont or "fnt_credits" or "fnt_stopmotion"))
            external.Add("GameUI font: " + font);
        if (root != null)
        {
            if ((p.Profile != "core" || p.Chart?.EndsWith(".vsb", StringComparison.OrdinalIgnoreCase) == true) &&
                SongFiles.Existing(root, "gimmick-object.json") is { } definition) external.Add(definition);
            if (GameFxProfile.NormalizePreset(p.RoomPreset ?? "auto") == "auto" && SongFiles.Existing(root, "gimmick-fx.json") is { } fx) external.Add(fx);
            if (SongFiles.Existing(root, "game-ui.gameui.json") is { } ui) external.Add(ui);
        }
        if (external.Count != 0) throw new InvalidDataException("SGV 不支持工程依赖的自定义资源 / Unsupported custom SGV dependencies: " +
            string.Join(", ", external.Distinct()));
    }
}
