using KuroakiGimmick.Core;

namespace KuroakiGimmick.UI;

public sealed partial class Viewer
{
    // Paired with ReVS --compare-render-fixture. Use only a synthetic session: no song assets
    // or user settings in the fixture. Every image is read through the production frame entry.
    internal void WriteRenderFixture(string directory)
    {
        directory=Path.GetFullPath(directory);
        if (Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).Any())
            throw new IOException("Render fixture destination must be empty.");
        Directory.CreateDirectory(directory);
        int saved=Renderer.PresentationWidth;
        try
        {
            foreach(var (id,seconds,amp,gray) in new[]{("neutral",1d,0d,0d),("distort",1d,.15,0d),("compound",1.125,.15,.6),("hires",1.125,.15,.6),("roomchain",1.125,.15,.6),("quantglow",1.125,.15,.6)})
            {
                string mods=FormattableString.Invariant($"!obj:obj_custom_gimmick\n0,0,linear,{amp},{amp},hdistort,-1\n0,0,linear,{gray},{gray},gray,-1\n");
                if(id is "roomchain" or "quantglow")mods+="0,0,linear,0.5,0.5,fx_glow,-1\n";
                if(id=="quantglow")mods+="0,0,linear,1,1,fx_posterize_vis,-1\n0,0,linear,5,5,fx_posterize,-1\n";
                var session=new Session(new ViewerProject{RenderWidth=id=="hires"?640:320,RoomPreset="none",Profile="core",GameUiEnabled=false},editedVsm:mods);
                if(id is "roomchain" or "quantglow")
                {
                    var layer=new GameFxProfile.Layer{Name="FX_glow",Filter="_effect_glow",Depth=-1700};
                    layer.Parameters["g_GlowRadius"]=AppJson.SerializeToElement(141d);
                    layer.Parameters["g_GlowQuality"]=AppJson.SerializeToElement(5);
                    layer.Parameters["g_GlowIntensity"]=AppJson.SerializeToElement(.5);
                    layer.Parameters["g_GlowGamma"]=AppJson.SerializeToElement(0);
                    session.Fx.Layers.Add(layer);
                }
                Renderer.Render(session,seconds,notes:false,effects:false);
                Canvas.SavePng(Renderer.Final,Path.Combine(directory,id+"-source.png"));
                var values=new MaterialUniforms();
                CustomMaterial.Evaluate(seconds,k=>session.Timeline.Get(k,seconds),values);
                File.WriteAllText(Path.Combine(directory,id+".json"),
                    System.Text.Json.JsonSerializer.Serialize((Dictionary<string,double[]>)values,FixtureJson.Default.DictionaryStringDoubleArray));
                foreach(int width in new[]{640,1280})
                {
                    Renderer.PresentationWidth=width;
                    Renderer.Render(session,seconds,notes:false);
                    Canvas.SavePng(Renderer.Final,Path.Combine(directory,$"{id}-{width}.png"));
                }
            }
            {
                string projMods="!obj:obj_custom_gimmick\n!proxies:1\n0,0,linear,1,1,pra,0\n0,0,linear,14,14,prx,0\n0,0,linear,-9,-9,pry,0\n0,0,linear,25,25,prrz,0\n0,0,linear,0.15,0.15,prsx,0\n0,0,linear,-0.12,-0.12,prsy,0\n0,0,linear,0.003,0.003,prtrX,0\n0,0,linear,0.004,0.004,prtrY,0\n0,0,linear,0.45,0.45,shcl,0\n0,0,linear,0.04,0.04,shfl,0\n";
                var projProject=new ViewerProject{RenderWidth=320,RoomPreset="none",Profile="core",GameUiEnabled=false};
                var projWorld=new Session(projProject,editedVsm:"!obj:obj_custom_gimmick\n");
                var projSession=new Session(projProject.Copy(),editedVsm:projMods);
                Renderer.Render(projWorld,1d,notes:false,effects:false);
                Canvas.SavePng(Renderer.Final,Path.Combine(directory,"proxyproj-source.png"));
                var projValues=new MaterialUniforms();
                CustomMaterial.Evaluate(1d,k=>projSession.Timeline.Get(k,1d),projValues);
                File.WriteAllText(Path.Combine(directory,"proxyproj.json"),
                    System.Text.Json.JsonSerializer.Serialize((Dictionary<string,double[]>)projValues,FixtureJson.Default.DictionaryStringDoubleArray));
                foreach(int width in new[]{640,1280})
                {
                    Renderer.PresentationWidth=width;
                    Renderer.Render(projSession,1d,notes:false);
                    Canvas.SavePng(Renderer.Final,Path.Combine(directory,$"proxyproj-{width}.png"));
                }
            }
            // Stage the unmodified world inputs first so sampling them does not interrupt
            // the subsequent contiguous proxy-history sequence on this renderer.
            var project=new ViewerProject{RenderWidth=320,RoomPreset="none",Profile="core",GameUiEnabled=false};
            var world=new Session(project,editedVsm:"!obj:obj_custom_gimmick\n");
            var trail=new Session(project.Copy(),editedVsm:"!obj:obj_custom_gimmick\n!proxies:1\n0,0,linear,1,1,pra,0\n0,0,linear,12,12,prx,0\n2.025,0,linear,0.5,0.5,hom,-1\n");
            for(int tick=0;tick<3;tick++)
            {
                Renderer.Render(world,1+tick/60.0,notes:false,effects:false);
                Canvas.SavePng(Renderer.Final,Path.Combine(directory,$"history{tick}-source.png"));
            }
            foreach(int width in new[]{640,1280})
            {
                Renderer.PresentationWidth=width;
                for(int tick=0;tick<3;tick++)
                {
                    double seconds=1+tick/60.0;
                    Renderer.Render(trail,seconds,notes:false);
                    var values=new MaterialUniforms();
                    CustomMaterial.Evaluate(seconds,k=>trail.Timeline.Get(k,seconds),values);
                    File.WriteAllText(Path.Combine(directory,$"history{tick}.json"),
                        System.Text.Json.JsonSerializer.Serialize((Dictionary<string,double[]>)values,FixtureJson.Default.DictionaryStringDoubleArray));
                    Canvas.SavePng(Renderer.Final,Path.Combine(directory,$"history{tick}-{width}.png"));
                }
            }
        }
        finally {Renderer.PresentationWidth=saved;}
    }
}

[System.Text.Json.Serialization.JsonSerializable(typeof(Dictionary<string,double[]>),TypeInfoPropertyName="DictionaryStringDoubleArray")]
internal partial class FixtureJson : System.Text.Json.Serialization.JsonSerializerContext { }
