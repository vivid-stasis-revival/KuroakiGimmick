using KenomaGMK.Graphics.Scene;
using KuroakiGimmick.Core;

namespace KuroakiGimmick.Graphics;

public sealed partial class NativeGimmickRenderer
{
    Timeline? particleTimeline;
    NativeParticlePasses? particlePasses;
    Target? starcrashCheckerTarget;
    int starcrashCheckerRevision = -1;

    NativeParticlePasses? ParticlesFor(Session session)
    {
        if (!ReferenceEquals(particleTimeline, session.Timeline))
        {
            Prepare(session);
            particlePasses = NativeParticlePasses.Create(session.Timeline, session.Chart, session.Duration);
            particleTimeline = session.Timeline;
            starcrashCheckerRevision = -1;
        }
        return particlePasses;
    }

    readonly struct ParticleSink(NativeGimmickRenderer renderer, Target scene) : INativeParticleSink
    {
        public void Checker(NativeCheckerSample checker) => renderer.DrawChecker(scene, checker);

        public void Draw(SceneFrame frame, string stage, bool invert)
        {
            var canvas = renderer.canvas;
            if (invert) canvas.Blend(BlendFactor.InverseDestinationColor, BlendFactor.InverseSourceColor);
            try { renderer.ExecuteStage(frame, stage); }
            finally { if (invert) canvas.Blend(BlendFactor.SourceAlpha, BlendFactor.InverseSourceAlpha); }
            canvas.Flush();
        }
    }

    void DrawChecker(Target scene, NativeCheckerSample checker)
    {
        starcrashCheckerTarget ??= new Target(canvas.Gpu, 40, 22);
        if (starcrashCheckerRevision != checker.Revision)
        {
            canvas.Begin(starcrashCheckerTarget, 40, 22, 40, 22, new(0, 0, 0, 0));
            foreach (var (x, y) in MaskedStarFieldState.FilledCells(checker.Pixels))
                canvas.Fill(new(x, y, 1, 1), Color.Hex(0xFF0000));
            canvas.Flush();
            starcrashCheckerRevision = checker.Revision;
        }
        canvas.Begin(scene, scene.Texture.Width, scene.Texture.Height, 320, 180);
        canvas.Quad(starcrashCheckerTarget.Texture, new(0, 0, 320, 176), Color.Hex(0xFF0000).Alpha(checker.Alpha));
    }

    void DrawMaskedStarFieldMaskObjects(Session session, double time)
    {
        if (ParticlesFor(session) is not { } particles) return;
        var sink = new ParticleSink(this, mask);
        particles.DrawMask(time, ref sink);
    }
}
