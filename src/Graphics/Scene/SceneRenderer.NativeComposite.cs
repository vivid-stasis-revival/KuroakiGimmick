using KuroakiGimmick.Core;
using KenomaGMK.Graphics.Scene;

namespace KuroakiGimmick.Graphics;

public sealed partial class SceneRenderer
{
    void RenderNativeComposite(Session session,double time,Target output,Texture input,RenderPipeline.FrameImage source)
    {
        canvas.Flush();
        var grid=RenderPipeline.CompositeExtent(source,attachments.Application,new(output.Texture.Width,output.Texture.Height));
        var capture=attachments.ForPass(RenderPipeline.Attachment.ContentCapture,grid);
        canvas.Pass(capture,input,canvas.Basic);
        nativeGimmick.RenderSceneComposite(output,capture.Texture,session,time,gameUi);
    }
}
