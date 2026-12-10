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
        var state=custom||session.NativeGimmick.HasBehavior("masked-starfield")?PartialSkinBlendState.At(session.Timeline,time):default;
        if(!state.Active){greenleftActive=false;return;}
        if(greenleftActive&&greenleftAmount==state.Alpha&&greenleftDirect==state.Direct)return;
        Array.Clear(greenleftPixels);
        Array.Clear(greenleftFrames);
        int y=0, index=0;
        var layout=new (SkinPixels? Basis,int Y)[4];
        foreach(string part in PartialSkinMix.Bands)
        {
            var overlay=LoadBlendFrame(session,"sp_note_"+part+"_allison");
            var normal=state.Direct?overlay:LoadBlendFrame(session,"sp_note_"+part+"_normal");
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
        greenleftActive=true;greenleftAmount=state.Alpha;greenleftDirect=state.Direct;
    }

    internal bool OverridesNativeTimingBumper(int lane) => greenleftActive && lane==0;
}
