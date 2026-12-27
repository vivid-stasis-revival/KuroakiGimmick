// 场景合成协调器。判定视觉规则与粒子轨迹由 KenomaGMK.Runtime.Particles.JudgmentEffectEmitter 求值，
// 宿主仅负责会话数据适配、纹理/字宽解析与 GPU 实例模板批处理。

using KuroakiGimmick.Core;

namespace KuroakiGimmick.Graphics;

public sealed partial class SceneRenderer
{
    readonly List<(ScoreState.Hit Hit, int Tier)> judgmentHits = [];
    readonly struct JudgmentSink(SceneRenderer renderer, bool nativeDust = false) : IJudgmentEffectSink
    {
        public void Fill(Rect bounds, Color color) => renderer.JudgmentFill(bounds, color);

        public void Sprite(JudgmentSpriteKind kind, int frame, bool legacy, Rect bounds, Color color, float angle)
        {
            var texture = kind == JudgmentSpriteKind.NoteParticle
                ? (legacy ? renderer.LegacySprite(JudgmentEffectEmitter.LegacyNoteParticleSprite, frame) : renderer.noteParticles[frame])
                : (legacy ? renderer.LegacySprite(JudgmentEffectEmitter.LegacyDiamondDustSprite, frame) : renderer.dustTextures[frame]);
            if (nativeDust && kind == JudgmentSpriteKind.DiamondDust)
                bounds = new(JudgmentEffectEmitter.DustOrigin(bounds.X, renderer.canvas.PixelScaleX),
                    JudgmentEffectEmitter.DustOrigin(bounds.Y, renderer.canvas.PixelScaleY), bounds.W, bounds.H);
            renderer.JudgmentQuad(texture, bounds, color, angle);
        }
    }

    void DrawJudgmentEffects(Session session, double t, bool legacy, bool particlesOnly = false)
    {
        bool holdTicks = session.Project.GameUiEnabled && session.Project.GameUiHoldEffects;
        judgmentHits.Clear();
        judgmentHits.AddRange(session.Played.HitsBetween(t - JudgmentEffectEmitter.IndicatorLife, t,
            holdTicks, preview: interactivePreview, layers: previewLayers));
        if (judgmentHits.Count == 0) return;
        if (session.Timeline.IsCustomGimmick && !legacy && !particlesOnly)
        {
            // Shared 6222 particle systems: finish all squares before drawing any dust.
            DrawJudgmentPass(session, t, false, false, JudgmentPass.Indicators);
            DrawJudgmentPass(session, t, false, false, JudgmentPass.Squares);
            DrawJudgmentPass(session, t, false, false, JudgmentPass.Diamonds);
        }
        else DrawJudgmentPass(session, t, legacy, particlesOnly, JudgmentPass.Combined);
    }

    void DrawJudgmentPass(Session session, double t, bool legacy, bool particlesOnly, JudgmentPass pass)
    {
        var map = session.Timeline;
        bool holdTicks = session.Project.GameUiEnabled && session.Project.GameUiHoldEffects;
        double visualDelayMs = session.Project.VisualDelayMs;
        bool useLegacyTransitions = Legacy200Assets.Available;
        var sink = new JudgmentSink(this, pass == JudgmentPass.Diamonds);

        judgmentTemplates.Clear();
        // Equal-depth indicator instances draw newest first; the shared particle
        // systems instead traverse their arrays in insertion order.
        for (int i = 0; i < judgmentHits.Count; i++)
        {
            var (h, tier) = judgmentHits[pass == JudgmentPass.Indicators ? judgmentHits.Count - 1 - i : i];
            if (legacy || !judgmentSingleTexture || judgmentWhite == null)
            {
                JudgmentEffectEmitter.EmitHit(map, h, tier, t, visualDelayMs, holdTicks, legacy, particlesOnly, useLegacyTransitions, ref sink, pass);
                continue;
            }
            var key = (h.Time, h.Lane, h.Kind, h.Lead, tier);
            if (judgmentTemplates.TryGetValue(key, out var template))
            {
                canvas.AppendInstances(judgmentWhite, judgmentTemplateBuffers[template.Slot].AsSpan(0, template.Count));
                continue;
            }
            if (judgmentTemplates.Count >= 256)
            {
                JudgmentEffectEmitter.EmitHit(map, h, tier, t, visualDelayMs, holdTicks, legacy, particlesOnly, useLegacyTransitions, ref sink, pass);
                continue;
            }
            int slot = judgmentTemplates.Count;
            if (slot == judgmentTemplateBuffers.Count) judgmentTemplateBuffers.Add([]);
            float[] buffer = judgmentTemplateBuffers[slot];
            canvas.StartInstanceCapture(judgmentWhite);
            int count;
            try
            {
                JudgmentEffectEmitter.EmitHit(map, h, tier, t, visualDelayMs, holdTicks, legacy, particlesOnly, useLegacyTransitions, ref sink, pass);
            }
            finally
            {
                count = canvas.FinishInstanceCapture(ref buffer);
            }
            judgmentTemplateBuffers[slot] = buffer;
            judgmentTemplates[key] = (slot, count);
            canvas.AppendInstances(judgmentWhite, buffer.AsSpan(0, count));
        }
    }

    void DrawComboParticles(Session session, double t)
    {
        if (!session.Project.GameUiEnabled || session.Project.GameUiCombo <= 0) return;
        var sink = new JudgmentSink(this);
        foreach (var (hit, _) in session.Played.HitsBetween(
            t - JudgmentEffectEmitter.ComboDustWindow, t, preview: interactivePreview, layers: previewLayers))
        {
            double hitTime = hit.Time;
            if (gameUi.ComboDustOffset(session, hitTime) is not { } offset)
                continue;
            JudgmentEffectEmitter.EmitComboDustHit(session.Timeline, hitTime, t, offset, ref sink);
        }
    }
}
