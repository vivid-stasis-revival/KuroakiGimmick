// UndertaleModCli load -s, without -o: only read Data. Request keys come from files.tsv.
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UndertaleModLib.Models;
using UndertaleModLib.Util;

EnsureDataLoaded();
var root = Environment.GetEnvironmentVariable("KG_DUMP") ?? throw new Exception("KG_DUMP required");
var sprites = Data.Sprites.Where(s => s != null).ToDictionary(s => s.Name.Content);
var fonts = Data.Fonts.Where(s => s != null).ToDictionary(s => s.Name.Content);
var sounds = Data.Sounds.Where(s => s != null).ToDictionary(s => s.Name.Content);
var shaders = Data.Shaders.Where(s => s != null).ToDictionary(s => s.Name.Content);
var images = new List<(UndertaleTexturePageItem item, string path, bool pad)>();

foreach (var key in File.ReadLines(Path.Combine(root, "requests.txt")))
{
    var parts = key.Split('/');
    var name = parts[1];
    var path = Path.Combine(root, key);
    Directory.CreateDirectory(Path.GetDirectoryName(path));
    switch (parts[0])
    {
        case "sprite":
        case "trim":
            var item = sprites[name].Textures[int.Parse(parts[2])].Texture;
            images.Add((item, path, parts[0] == "sprite"));
            break;
        case "font":
            images.Add((fonts[name].Texture, path, false));
            break;
        case "sound":
            File.WriteAllBytes(path, sounds[name].AudioFile.Data);
            break;
        case "shader":
            var sh = shaders[name];
            switch (parts[2])
            {
                case "GLSL_ES_Fragment.frag": File.WriteAllText(path, sh.GLSL_ES_Fragment?.Content ?? ""); break;
                case "GLSL_ES_Vertex.vert": File.WriteAllText(path, sh.GLSL_ES_Vertex?.Content ?? ""); break;
                case "GLSL_Fragment.frag": File.WriteAllText(path, sh.GLSL_Fragment?.Content ?? ""); break;
                case "GLSL_Vertex.vert": File.WriteAllText(path, sh.GLSL_Vertex?.Content ?? ""); break;
                case "HLSL9_Fragment.frag": File.WriteAllText(path, sh.HLSL9_Fragment?.Content ?? ""); break;
                case "HLSL9_Vertex.vert": File.WriteAllText(path, sh.HLSL9_Vertex?.Content ?? ""); break;
                case "HLSL11_VertexData.bin": File.WriteAllBytes(path, sh.HLSL11_VertexData.Data); break;
                case "HLSL11_PixelData.bin": File.WriteAllBytes(path, sh.HLSL11_PixelData.Data); break;
                default: throw new Exception(key);
            }
            break;
        default: throw new Exception(key);
    }
}

// Decode each atlas once, then release it before moving on to the next page.
int count = 0;
foreach (var page in images.GroupBy(x => x.item.TexturePage))
{
    using var worker = new TextureWorker();
    foreach (var image in page)
        worker.ExportAsPNG(image.item, image.path, null, image.pad);
    if (++count % 25 == 0) ScriptMessage($"Exported {count} texture pages");
}
ScriptMessage($"Exported {images.Count} images from {count} pages");
File.WriteAllText(Path.Combine(root, "done"), "OK");
