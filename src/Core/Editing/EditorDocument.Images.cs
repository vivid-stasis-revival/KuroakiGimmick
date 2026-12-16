// 将图片声明与 VSM 事件作为同一次可撤销编辑写入。

namespace KuroakiGimmick.Core.Editing;

public sealed partial class EditorDocument
{
    /// <summary>
    /// 把一批图片声明与初始属性作为一次撤销操作加入。任一张导入失败，整批连同已写入的 VSP 文本一起回滚。
    /// beat 单位是拍；position 是 320×180 逻辑空间里的落点，省略时放在画面中心 (160, 90)。
    /// </summary>
    /// <param name="batch">已准备好的图片批次，至少包含一项。</param>
    /// <param name="beat">显示图片的谱面拍数。</param>
    /// <param name="switchObject">是否允许将谱面对象改为 obj_custom_gimmick。</param>
    /// <param name="position">320×180 逻辑画布上的落点，null 表示中央。</param>
    /// <returns>与批次顺序对应的新图片 ID 列表。</returns>
    /// <exception cref="FormatException">插入拍数或落点非有限，或超出允许范围。</exception>
    /// <exception cref="ArgumentException">批次不含图片。</exception>
    /// <exception cref="InvalidOperationException">当前对象不支持图片且调用方未允许切换对象。</exception>
    public IReadOnlyList<string> ImportImages(ImageImportBatch batch, double beat, bool switchObject, System.Numerics.Vector2? position = null)
    {
        // 1. 检查落点、插入拍和批次，再从当前 VSM 确认对象类型。
        if (!double.IsFinite(beat) || Math.Abs(beat) > 1e8) throw new FormatException("Invalid image insertion beat.");
        if (position is { } point && (!float.IsFinite(point.X + point.Y) || Math.Abs(point.X) > 1e7 || Math.Abs(point.Y) > 1e7))
            throw new FormatException("Invalid drop position.");
        if (batch.Images.Count == 0) throw new ArgumentException("No images to import.");
        var chart = new Chart();
        HostCharts.ReplaceModsText(chart, Vsm.Text, "image-import.vsm");
        // 自定义图片只在 obj_custom_gimmick 下生效。改 obj 会影响整份谱面的表现，必须由调用方先拿到用户确认。
        if (chart.ObjectName != "obj_custom_gimmick" && !switchObject)
            throw new InvalidOperationException("Confirm switching to obj_custom_gimmick before importing images.");
        var names = new List<string>();
        // 2. 事件里提到过的 ID 一律预留，哪怕 VSP 中已经没有对应声明——新导入的图片若占用同名 ID，会被那些遗留事件意外驱动。
        var reserved = ImageEventIds().ToList();
        // 3. 在一次可撤销的修改中登记每张图片，并写入显示前后的姿态和透明度。
        Change("Import " + batch.Images.Count + " image(s)", () =>
        {
            if (chart.ObjectName != "obj_custom_gimmick") Vsm.SetHeader("obj", "obj_custom_gimmick");
            foreach (var image in batch.Images)
            {
                string id = Images.UniqueId(image.OriginalPath, reserved.Concat(names));
                Images.Add(id, image);
                names.Add(id);
                // 初始缩放让图片最多占到 192×108（320×180 的六成），大图导进来不会一上来就糊满整个画面；不放大小图。
                double scale = Math.Min(1, Math.Min(192.0 / image.Width, 108.0 / image.Height));
                AddImagePose(id, beat, new(position?.X ?? 160, position?.Y ?? 90, scale, scale, 0, 1));
            }
        });
        return names;
    }

    IEnumerable<string> ImageEventIds() => Vsm.Clips.Select(c =>
        CustomImages.TryMod(c.Name, out _, out var id) ? id : "").Where(id => id.Length > 0);

    void AddImagePose(string id, double beat, ImageEditPose pose)
    {
        void Add(string property, double at, double value) => Vsm.Add(new(Guid.NewGuid(), at, 0, "linear",
            VsmDocument.N(value), VsmDocument.N(value), property + "_" + id, -1));
        // 图片默认可见，插入拍之前先隐藏。
        Add("imgalp", Math.Min(0, beat - 1), 0);
        foreach (string property in ImageEditPose.Properties(ImageChannels.All)) Add(property, beat, pose.Get(property));
    }

    /// <summary>在插入拍创建共享图片的新实例，只取该拍的姿态，不绑定原实例的动画。</summary>
    public string ReuseImage(CustomImages.Item item, double beat, BpmMap map)
    {
        RequireImage(item.Id);
        CheckBeat(beat);
        string id = Images.UniqueId(item.Id + ".png", ImageEventIds());
        var pose = new ImageValueSampler(Vsm, map).Pose(item.Id, beat);
        Change("Reuse image: " + id, () =>
        {
            Images.Reuse(item, id);
            AddImagePose(id, beat, pose.Alpha > 0 ? pose : pose with { Alpha = 1 });
        });
        return id;
    }

    /// <summary>修改图片所在 VSP layer 的绘制深度。共享同一 layer 的图片遵循源格式语义一起移动。</summary>
    /// <param name="item">用于定位 VSP 层的图片记录。</param>
    /// <param name="priority">该层的新绘制优先级。</param>
    public void SetImageLayerPriority(CustomImages.Item item, double priority)
    {
        RequireImage(item.Id);
        Change("Set image layer: " + item.Id, () => Images.SetLayerPriority(item, priority));
    }

    /// <summary>修改图片声明自身的 priority，用于同一 VSP layer 内的相对顺序。</summary>
    /// <param name="item">要修改的 VSP 图片记录。</param>
    /// <param name="priority">图片在所属层内的优先级。</param>
    public void SetImagePriority(CustomImages.Item item, double priority)
    {
        RequireImage(item.Id);
        Change("Set image priority: " + item.Id, () => Images.SetImagePriority(item, priority));
    }

    /// <summary>删除图片声明以及所有明确属于该图片的 VSM 事件。一次 Change 完成，因此 Undo 会把两边一起恢复。</summary>
    /// <param name="id">要连同关联事件一并删除的图片 ID。</param>
    public void DeleteImage(string id)
    {
        Change("Delete image: " + id, () =>
        {
            Images.Remove(id);
            Vsm.DeleteImageEvents(id);
        });
    }
}
