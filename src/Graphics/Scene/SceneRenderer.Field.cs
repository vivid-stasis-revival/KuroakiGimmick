using KenomaGMK.Graphics.Scene;
using KenomaGMK.Runtime.Effects;
using KuroakiGimmick.Core;

namespace KuroakiGimmick.Graphics;

public sealed partial class SceneRenderer
{
    // Device and asset bindings. Layer ranges, proxy ownership, HUD placement
    // and opacity come from the engine's FieldComposition.
    sealed class FieldTarget(SceneRenderer r, Session session, double time,
        PlayfieldLayerBands.PlayfieldOverlayPlan overlays) : IFieldTarget<Texture>
    {
        public void Notes()
        {
            r.canvas.Flush();
            r.DrawNotes(session, time, overlays);
        }

        public void CompositeField(bool projected) => r.CompositeField(session, time, projected);

        public void ClearField() =>
            r.canvas.Begin(r.field, r.RenderWidth, r.RenderHeight, 320, 180, new(0, 0, 0, 0));

        public void ProxyHud() => r.gameUi.DrawProxyHud(session, time);

        public void FixedHud(float opacity)
        {
            using (r.canvas.Opacity(opacity))
            {
                r.gameUi.DrawFixedHud(session, time);
                r.nativeSequence.Hud(session, time);
            }
            r.canvas.Flush();
        }

        public void CompositeHud(float opacity)
        {
            r.canvas.Flush();
            r.canvas.Begin(r.scene, r.RenderWidth, r.RenderHeight, 320, 180);
            r.canvas.Quad(r.field.Texture, new(0, 0, 320, 180), Color.White.Alpha(opacity), shader:r.fieldComposite);
            r.canvas.Flush();
        }

        public bool HasImages(LayerRange range)
        {
            foreach (var image in session.Images.Items)
                if (range.Includes(image.DrawPriority)) return true;
            return false;
        }

        public void Images(LayerRange range, bool onField)
        {
            r.DrawImages(session, time, range.Minimum, range.Maximum, onField ? r.field : null);
            if (onField) r.canvas.Flush();
        }

        public void BindWorld()
        {
            r.canvas.Begin(r.scene, r.RenderWidth, r.RenderHeight, 320, 180);
            r.canvas.Flush();
        }

        public void Subtitles()
        {
            r.sceneFont.Draw(r.canvas, session, time);
            r.canvas.Flush();
        }

        public void Capture(Texture source, bool matchAlpha) =>
            r.canvas.Pass(r.field, source, r.canvas.Basic, matchAlpha:matchAlpha);

        public Texture Project()
        {
            var proxy = r.BeginNativeProxySurface();
            r.CompositeField(session, time, true, proxy);
            r.ApplyNativeFeedback(session, time);
            return proxy.Texture;
        }

        public Texture Resolve(Texture source, bool matchAlpha)
        {
            r.canvas.Pass(r.scene, source, r.canvas.Basic, matchAlpha:matchAlpha);
            return r.scene.Texture;
        }
    }
}
