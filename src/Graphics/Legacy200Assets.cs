using KuroakiGimmick.Core;
using StbImageSharp;

namespace KuroakiGimmick.Graphics;

/// <summary>Optional CGM sprites. Textures belong to the requesting renderer, never to static state.</summary>
internal static class Legacy200Assets
{
    const string Prefix = "KuroakiGimmick.Legacy200.";
    static readonly string Root = Path.Combine(Paths.Assets, "Legacy200");
    static readonly System.Reflection.Assembly Assembly = typeof(Legacy200Assets).Assembly;
    static readonly HashSet<string> Embedded = Assembly.GetManifestResourceNames()
        .Where(n => n.StartsWith(Prefix, StringComparison.Ordinal)).Select(n => n[Prefix.Length..]).ToHashSet(StringComparer.Ordinal);

    internal static bool Available { get; } = HasRequiredFrames();

    static bool HasRequiredFrames()
    {
        foreach (var (name, count) in new (string, int)[] {
            ("asset_frame",1), ("asset_receptors",1), ("press",2), ("chip",2), ("holdbody",2),
            ("bumper",3), ("bumper_timing",3), ("chip_mine",2), ("bumper_mine",3),
            ("noteparticle",5), ("diamonddust",4), ("combofont",95) })
            for (int i = 0; i < count; i++)
            {
                string key = $"sp_lg_{name}_{i}.png";
                if (!Embedded.Contains(key) && !File.Exists(Path.Combine(Root, key))) return false;
            }
        return true;
    }

    static Stream? TryOpen(string name, int frame)
    {
        string key = $"{name}_{frame}.png";
        if (File.Exists(Path.Combine(Root, key)))
            return File.OpenRead(ResourcePaths.ContainedFile(Root, key));
        return Embedded.Contains(key) ? Assembly.GetManifestResourceStream(Prefix + key) : null;
    }

    public static Stream Open(string name, int frame = 0) => TryOpen(name, frame)
        ?? throw new FileNotFoundException($"Missing Legacy200 sprite: {name} frame {frame}");

    public static Texture? TryLoad(GpuDevice gpu, string name, int frame = 0)
    {
        using var input = TryOpen(name, frame);
        if (input == null) return null;
        var image = ImageResult.FromStream(input, ColorComponents.RedGreenBlueAlpha);
        return new(gpu, image.Width, image.Height, image.Data);
    }

    public static Texture Load(GpuDevice gpu, string name, int frame = 0) => TryLoad(gpu, name, frame)
        ?? throw new FileNotFoundException($"Missing Legacy200 sprite: {name} frame {frame}");
}
