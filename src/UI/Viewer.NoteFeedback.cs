using KuroakiGimmick.Core;
using KuroakiGimmick.Graphics;

namespace KuroakiGimmick.UI;

public sealed partial class Viewer
{
    string[] hitFiles = [];
    int hitPage;
    string hitError = "";
    bool feedbackActive;
    NoteHitSound? hitSound;
    Transport? audition;
    Task<AudioData>? pendingHitSound;
    string pendingHitName = "";
    string decodingHitName = "";
    bool auditionPending;

    void RefreshHitFiles()
    {
        try
        {
            hitFiles = NoteHitSound.Files(NoteHitSound.Folder);
            hitError = "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            hitFiles = [];
            hitError = ex.Message;
        }
        hitPage = 0;
    }

    void SelectHitSound(string name, bool preview)
    {
        hitError = "";
        audition?.SetPlaying(false);
        if (name.Length == 0)
        {
            preferences.HitSoundFile = "";
            hitSound = null;
            pendingHitName = "";
            auditionPending = false;
            return;
        }
        // 每次只解码一份文件。连续切换时丢弃旧请求，不覆盖用户最后一次选择。
        pendingHitName = name;
        auditionPending = preview;
        if (pendingHitSound == null) StartHitDecode(name);
    }

    void StartHitDecode(string name)
    {
        decodingHitName = name;
        pendingHitSound = Task.Run(() => NoteHitSound.Load(NoteHitSound.Folder, name));
    }

    void UpdateNoteFeedback()
    {
        if (pendingHitSound is { IsCompleted: true } done)
        {
            pendingHitSound = null;
            if (pendingHitName != decodingHitName)
            {
                _ = done.Exception;
                if (pendingHitName.Length != 0) StartHitDecode(pendingHitName);
            }
            else
            {
                try
                {
                    var clip = done.GetAwaiter().GetResult();
                    hitSound = new(clip, preferences.HitSoundVolume, preferences.HitSoundHoldTicks);
                    preferences.HitSoundFile = decodingHitName;
                    if (auditionPending)
                    {
                        SaveSettings();
                        if (settings && feedbackActive)
                        {
                            audition ??= new Transport();
                            audition.Load(clip, clip.Duration);
                            audition.SetVolume(transport.Volume * hitSound.Gain);
                            audition.SetPlaying(true);
                            if (audition.AudioError != null) hitError = audition.AudioError;
                        }
                    }
                }
                catch (Exception ex)
                {
                    if (hitSound == null) preferences.HitSoundFile = "";
                    hitError = ex.Message;
                    Console.Error.WriteLine("[HitSound] " + ex.Message);
                }
            }
        }
        if (audition?.Playing == true) audition.Update();
        if (hitSound != null && (hitSound.Gain != preferences.HitSoundVolume || hitSound.HoldTicks != preferences.HitSoundHoldTicks))
            hitSound = hitSound with { Gain = preferences.HitSoundVolume, HoldTicks = preferences.HitSoundHoldTicks };
        if (!feedbackActive) return;
        transport.SetHitSound(Current, notes && !Current.IsEmpty && hitSound?.Gain > 0 ? hitSound : null);
    }

    double FeedbackSlider(string label, float x, float y, float end, double value)
    {
        float start = x + MathF.Min(180, (end - x) * .4f);
        Text(L.Get(label), x, y + 6, 13, white, max: start - x - 5);
        var bar = new Rect(start, y, Math.Max(1, end - start - 54), 27);
        if (settings && !UiClosingOverlay && held && bar.Contains(mouseX, mouseY))
            value = Math.Round(Math.Clamp((mouseX - start) / bar.W, 0, 1) * 100) / 100;
        Canvas.Fill(new(bar.X, bar.Y + 11, bar.W, 4), line);
        Canvas.Fill(new(bar.X, bar.Y + 11, bar.W * (float)value, 4), red);
        Text($"{value * 100:0}%", end - 44, y + 6, 12, white, true);
        return value;
    }

    void DrawHitSoundList(Rect r)
    {
        float x = r.X + 14, end = r.X + r.W - 14, y = r.Y + 198;
        Divider(x, y - 9, end - x);
        Text(L.Get("Note Hit Sound"), x, y + 6, 14, white, bold: true, max: r.W - 220);
        if (Button(L.Get("OFF"), new(end - 166, y, 64, 26), active: string.IsNullOrEmpty(preferences.HitSoundFile), key: "hit-off"))
            SelectHitSound("", false);
        if (Button(L.Get("Refresh"), new(end - 96, y, 96, 26), key: "hit-refresh"))
        {
            RefreshHitFiles();
            if (hitError.Length == 0 && preferences.HitSoundFile.Length > 0)
                SelectHitSound(hitFiles.Contains(preferences.HitSoundFile) ? preferences.HitSoundFile : "", false);
        }
        y += 32;
        float half = MathF.Floor((end - x) * .62f);
        preferences.HitSoundVolume = FeedbackSlider("Hit volume", x, y, x + half, preferences.HitSoundVolume);
        if (Button(L.Get("Hold ticks") + ": " + L.Get(preferences.HitSoundHoldTicks ? "ON" : "OFF"),
            new(x + half + 6, y, end - x - half - 6, 26), active: preferences.HitSoundHoldTicks, key: "hit-ticks"))
            preferences.HitSoundHoldTicks = !preferences.HitSoundHoldTicks;
        y += 32;
        int rows = Math.Max(1, (int)((r.Y + r.H - y - 29) / 31));
        int pages = Math.Max(1, (hitFiles.Length + rows - 1) / rows);
        hitPage = Math.Clamp(hitPage, 0, pages - 1);
        if (hitFiles.Length == 0) Text(L.Get("Add .ogg or .wav files to Assets/HitSound"), x, y + 6, 12, muted, max: end - x);
        for (int row = 0; row < rows && hitPage * rows + row < hitFiles.Length; row++)
        {
            string file = hitFiles[hitPage * rows + row];
            if (Button(file, new(x, y + row * 31, end - x, 27), active: file == preferences.HitSoundFile, key: "hit:" + file))
                SelectHitSound(file, true);
        }
        y += rows * 31;
        if (pages > 1)
        {
            if (Button("<", new(end - 128, y, 30, 23), enabled: hitPage > 0, key: "hit-prev")) hitPage--;
            Text($"{hitPage + 1}/{pages}", end - 90, y + 5, 11, white, true, 56);
            if (Button(">", new(end - 30, y, 30, 23), enabled: hitPage + 1 < pages, key: "hit-next")) hitPage++;
        }
        string status = hitError.Length != 0 ? hitError : pendingHitSound != null ? pendingHitName + "…" :
            "Assets/HitSound  /  " + (preferences.HitSoundFile.Length > 0 ? preferences.HitSoundFile : L.Get("OFF"));
        Text(status, x, y + 4, 11, hitError.Length == 0 ? muted : soft, max: end - x - (pages > 1 ? 135 : 0));
    }
}
