using KenomaGMK.Graphics.Scene;
using KuroakiGimmick.Core;

namespace KuroakiGimmick.Graphics;

public sealed partial class Canvas
{
    // Images can be manifest sprites or project-local textures; font and surface ownership
    // also belongs to the caller. Ordering and command dispatch belong to SceneFrame.
    internal readonly struct StageSink<T>(Canvas canvas, T context, Action<T,NativeSpriteCommand> sprite,
        Action<NativeTextCommand>? text = null, Action<NativeSurfaceCommand>? surface = null) : ISceneStageSink
    {
        public void Draw(NativeSpriteCommand cmd) => sprite(context,cmd);
        public void Draw(NativeRectCommand cmd) => canvas.SceneRectangle(cmd);
        public void Draw(NativeLineCommand cmd) => canvas.SceneLine(cmd);
        public void Draw(NativeTextCommand cmd) => (text ?? throw new InvalidOperationException("Missing scene font for " + cmd.Stage))(cmd);
        public void Draw(NativeSurfaceCommand cmd) => (surface ?? throw new InvalidOperationException("Missing surface resolver for " + cmd.Stage))(cmd);
    }
}
