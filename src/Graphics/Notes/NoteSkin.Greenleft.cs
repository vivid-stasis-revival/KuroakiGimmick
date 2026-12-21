using KenomaGMK.Graphics.Notes;
using KuroakiGimmick.Core;
using StbImageSharp;

namespace KuroakiGimmick.Graphics;

public sealed partial class NoteSkin
{
    readonly Dictionary<string,SkinPixels> greenleftSources=[];
    readonly SkinFrame?[] greenleftFrames=new SkinFrame?[4];
    readonly byte[] greenleftPixels=new byte[PartialSkinMix.AtlasWidth*PartialSkinMix.AtlasHeight*4];
    GimmickDefinition? greenleftDefinition;
    Session? greenleftOwner;
    Texture? greenleftTexture;
    bool greenleftActive, greenleftDirect;
    double greenleftAmount=-1;
    int greenleftBaseSkin;

    // CGM bakes the first frame of each selected left-side sprite, retaining
    // its untrimmed canvas and pivot even when the disk pack stores a crop.
    SkinPixels? LoadCustomBlendBase(Session session, int skin, string part)
    {
        if (skin == 0) return LoadBlendFrame(session, "sp_note_" + part + "_normal");
        if (skin == LegacyIndex)
        {
            // The legacy body remains procedural during a partial blend.
            if (part == "hold") return null;
            string sprite = "sp_lg_" + part;
            if (greenleftSources.TryGetValue(sprite, out var cached)) return cached;
            using var stream = Legacy200Assets.Open(sprite);
            var image = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
            int w = image.Width, h = image.Height;
            if (w != (part == "chip" ? 22 : 107) || h != 7)
                throw new InvalidDataException("Incorrect legacy200 sprite dimensions: " + sprite);
            return greenleftSources[sprite] = new(w,h,w/2,3,0,0,w,h,w,h,image.Data);
        }
        var frame = part switch
        {
            "chip" => profile.Chip(0,skin),
            "hold" => profile.HoldBody(0,skin),
            "bumper" => profile.Bumper(0,skin),
            _ => profile.JudgeBumper(0,skin)
        };
        if (frame == null) return null;
        if (greenleftSources.TryGetValue(frame.File,out var basis)) return basis;
        // Left bumper crops in the exact-lane pack omit the padding on either
        // side. The output canvas, unlike TargetWidth, is the full sprite.
        int width = frame.SourceSprite switch
        {
            "sp_note_bumper_stopmotion" => 43,
            "sp_note_bumper_stargazers" or "sp_note_bumper_timing_stargazers" => 59,
            "sp_note_bumper_extendnova" or "sp_note_bumper_timing_normal" => 107,
            _ => (int)frame.Width
        };
        int height = (int)frame.Height;
        if (width is <= 0 or > PartialSkinMix.AtlasWidth || height is <= 0 or > 7)
            return LoadBlendFrame(session,"sp_note_"+part+"_normal");
        using var input = File.OpenRead(frame.File);
        var pixels = ImageResult.FromStream(input, ColorComponents.RedGreenBlueAlpha);
        int ox = width / 2, oy = height / 2;
        return greenleftSources[frame.File] = new(width,height,ox,oy,ox+(int)frame.LocalX,oy+(int)frame.LocalY,
            (int)frame.Width,(int)frame.Height,pixels.Width,pixels.Height,pixels.Data);
    }

    SkinPixels? LoadBlendFrame(Session session,string name)
    {
        GimmickSprite? spec;
        string file;
        if (session.Timeline.IsCustomGimmick)
        {
            string root=Path.Combine(Paths.Assets,"Gimmicks","obj_starcrashers_gimmick");
            greenleftDefinition??=GimmickDefinitionReader.Read(File.ReadAllText(Path.Combine(root,"manifest.json")));
            if(!greenleftDefinition.Sprites.TryGetValue(name,out spec)||spec.Frames.Count==0)
                throw new InvalidDataException("Missing CGMK partial skin sprite: "+name);
            file=ResourcePaths.ContainedFile(root,spec.Frames[0]);
        }
        else
        {
            if (!session.NativeGimmick.Sprites.TryGetValue(name,out spec)||spec.Frames.Count==0) return null;
            file=spec.Frames[0];
        }
        if(greenleftSources.TryGetValue(file,out var cached))return cached;
        HostAssets.ImageBudget().Check(file);
        using var stream=File.OpenRead(file);
        var image=ImageResult.FromStream(stream,ColorComponents.RedGreenBlueAlpha);
        if(image.Width!=spec.Width||image.Height!=spec.Height)throw new InvalidDataException("Partial skin dimensions differ from manifest: "+name);
        return greenleftSources[file]=new(spec.Width,spec.Height,spec.OriginX,spec.OriginY,0,0,spec.Width,spec.Height,
            image.Width,image.Height,image.Data);
    }

    void DisposeGreenleftSources()
    {
        canvas.Flush();
        greenleftTexture?.Dispose();
        greenleftTexture=null;
        Array.Clear(greenleftFrames);
        greenleftSources.Clear();
        greenleftOwner=null;
        greenleftDefinition=null;
        greenleftActive=false;
    }

    public void PrepareGreenleft(Session session,double time)
    {
        if(!ReferenceEquals(greenleftOwner,session))
        {
            DisposeGreenleftSources();
            greenleftOwner=session;
        }
        bool custom=session.Timeline.IsCustomGimmick;
        int baseSkin = custom ? CustomIndex(session.Timeline,time) : 0;
        legacyHoldOverlay = baseSkin == LegacyIndex ? session.Timeline.Get("chorus_greenleft_overlay", time) : 0;
        var state=custom||session.NativeGimmick.HasBehavior("masked-starfield")?PartialSkinBlendState.At(session.Timeline,time):default;
        if(!state.Active){greenleftActive=false;return;}
        if(greenleftActive&&greenleftAmount==state.Alpha&&greenleftDirect==state.Direct&&greenleftBaseSkin==baseSkin)return;
        Array.Clear(greenleftPixels);
        Array.Clear(greenleftFrames);
        int y=0, index=0;
        var layout=new (SkinPixels? Basis,int Y)[4];
        foreach(string part in PartialSkinMix.Bands)
        {
            var overlay=LoadBlendFrame(session,"sp_note_"+part+"_allison");
            var normal=state.Direct ? overlay : custom ? LoadCustomBlendBase(session,baseSkin,part)
                : LoadBlendFrame(session,"sp_note_"+part+"_normal");
            if(overlay!=null&&normal!=null)
            {
                var basis=custom&&!state.Direct?normal:overlay;
                PartialSkinMix.WriteBand(greenleftPixels.AsSpan(y*PartialSkinMix.AtlasWidth*4),PartialSkinMix.AtlasWidth,
                    normal,overlay,state.Alpha,custom,state.Direct);
                layout[index]=(basis,y);
                y+=basis.Height;
            }
            index++;
        }
        canvas.Flush();
        if(greenleftTexture==null)
            greenleftTexture=new(canvas.Gpu,PartialSkinMix.AtlasWidth,PartialSkinMix.AtlasHeight,greenleftPixels);
        else
        {
            // Upload uses its own command buffer; queued draws must see the previous version.
            canvas.Gpu.Submit();
            canvas.Gpu.Upload(greenleftTexture,greenleftPixels);
        }
        for(int i=0;i<layout.Length;i++)if(layout[i].Basis is {} band)
        {
            var f=new NoteSkinFrame{Key=PartialSkinMix.Bands[i],File="$partial",Width=band.Width,Height=band.Height,
                LocalX=-band.OriginX,LocalY=-band.OriginY};
            greenleftFrames[i]=new(f,greenleftTexture,new(0,(float)layout[i].Y/PartialSkinMix.AtlasHeight,
                (float)band.Width/PartialSkinMix.AtlasWidth,(float)band.Height/PartialSkinMix.AtlasHeight));
        }
        greenleftActive=true;greenleftAmount=state.Alpha;greenleftDirect=state.Direct;greenleftBaseSkin=baseSkin;
    }

    internal bool OverridesNativeTimingBumper(int lane) => greenleftActive && lane==0;
}
