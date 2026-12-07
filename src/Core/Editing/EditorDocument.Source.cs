// 将编辑后的源文本应用到文档。

using KuroakiGimmick.Core.Windows;

namespace KuroakiGimmick.Core.Editing;

public sealed partial class EditorDocument
{
    /// <summary>一次提交源码与可选配置草稿；先解析再修改，一步撤销。</summary>
    /// <param name="vsm">新的 VSM 源文本。</param>
    /// <param name="vsp">新的 VSP 源文本。</param>
    /// <param name="config">可选的完整 CGMK 配置 JSON，null 表示保持当前配置。</param>
    /// <exception cref="InvalidDataException">源文本超过 VSM 或 VSP 的大小上限。</exception>
    public void ApplySource(string vsm, string vsp, string? config = null)
    {
        bool modsChanged = vsm != Vsm.Text, imagesChanged = vsp != Images.Text;
        var updated = config == null ? null : WindowMotionConfig.Parse(config, Windows.Path);
        if (!modsChanged && !imagesChanged && updated == null) return;
        if (ChartLoadLimits.Exceeds(vsm.Length, 64 * 1024 * 1024) || ChartLoadLimits.Exceeds(vsp.Length, 16 * 1024 * 1024))
            throw new InvalidDataException("Source exceeds the VSM/VSP size limit.");
        var parsed = modsChanged ? VsmDocument.FromText(vsm) : null;
        // 验证已识别的图片声明结构，暂时允许资源文件缺失。
        if (imagesChanged) VspDocument.Rewrite(vsp, token => token);
        Change("Edit chart source", () =>
        {
            if (parsed != null) Vsm.Restore(parsed.Lines.ToArray());
            if (imagesChanged) Images.Restore(vsp);
            if (updated != null) Windows = updated;
        });
    }
}
