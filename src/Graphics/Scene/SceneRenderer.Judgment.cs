// 场景合成协调器。判定视觉规则与粒子轨迹由 KenomaGMK.Runtime.Particles.JudgmentEffectEmitter 求值，
// 宿主仅负责会话数据适配、纹理/字宽解析与 GPU 实例模板批处理。

using KuroakiGimmick.Core;

namespace KuroakiGimmick.Graphics;

public sealed partial class SceneRenderer
{
    readonly struct JudgmentSink(SceneRenderer renderer) : IJudgmentEffectSink
    {
        public void Fill(Rect bounds, Color color) => renderer.JudgmentFill(bounds, color);

        public void Sprite(JudgmentSpriteKind kind, int frame, bool legacy, Rect bounds, Color color, float angle)
        {
            var texture = kind == JudgmentSpriteKind.NoteParticle
                ? (legacy ? renderer.LegacySprite(JudgmentEffectEmitter.LegacyNoteParticleSprite, frame) : renderer.noteParticles[frame])
                : (legacy ? renderer.LegacySprite(JudgmentEffectEmitter.LegacyDiamondDustSprite, frame) : renderer.dustTextures[frame]);
            renderer.JudgmentQuad(texture, bounds, color, angle);
        }
    }

    void DrawJudgmentEffects(Session session, double t, bool legacy, bool particlesOnly = false)
    {
        var map = session.Timeline;
        bool holdTicks = session.Project.GameUiEnabled && session.Project.GameUiHoldEffects;
        double visualDelayMs = session.Project.VisualDelayMs;
        bool useLegacyTransitions = Legacy200Assets.Available;
        var sink = new JudgmentSink(this);

        judgmentTemplates.Clear();
        foreach (var (h, tier) in session.Played.HitsBetween(
            t - JudgmentEffectEmitter.IndicatorLife, t, holdTicks, preview: interactivePreview, layers: previewLayers))
        {
            if (legacy || !judgmentSingleTexture || judgmentWhite == null)
            {
                JudgmentEffectEmitter.EmitHit(map, h, tier, t, visualDelayMs, holdTicks, legacy, particlesOnly, useLegacyTransitions, ref sink);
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
                JudgmentEffectEmitter.EmitHit(map, h, tier, t, visualDelayMs, holdTicks, legacy, particlesOnly, useLegacyTransitions, ref sink);
                continue;
            }
            int slot = judgmentTemplates.Count;
            if (slot == judgmentTemplateBuffers.Count) judgmentTemplateBuffers.Add([]);
            float[] buffer = judgmentTemplateBuffers[slot];
            canvas.StartInstanceCapture(judgmentWhite);
            int count;
            try
            {
                JudgmentEffectEmitter.EmitHit(map, h, tier, t, visualDelayMs, holdTicks, legacy, particlesOnly, useLegacyTransitions, ref sink);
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
