namespace KuroakiGimmick.Core;

/// <summary>设备上的打击音只按文件名选择，绝不从谱面或 SGV 中解析任意音频路径。</summary>
internal sealed record NoteHitSound(AudioData Clip, double Gain, bool HoldTicks)
{
    internal static string Folder => Path.Combine(Paths.Assets, "HitSound");

    internal static string[] Files(string folder) => !Directory.Exists(folder) ? [] :
        Directory.EnumerateFiles(folder)
            .Where(file => Path.GetExtension(file).ToLowerInvariant() is ".ogg" or ".wav")
            .Where(file => (File.GetAttributes(file) & FileAttributes.ReparsePoint) == 0)
            .Select(file => Path.GetFileName(file)!)
            .Order(StringComparer.OrdinalIgnoreCase).ThenBy(n => n, StringComparer.Ordinal).ToArray();

    internal static AudioData Load(string folder, string name)
    {
        if (!Files(folder).Contains(name, StringComparer.Ordinal))
            throw new FileNotFoundException("Hit sound not found: " + name);
        string path = Path.Combine(folder, name);
        if (new FileInfo(path).Length > 16 * 1024 * 1024)
            throw new InvalidDataException("Hit sound exceeds 16 MiB.");
        // 即使设备没有 FFmpeg，也可通过随包的解码器读取 WAV/PCM 和 Ogg Vorbis。
        var audio = AudioData.Decode(path, "optimization", cache: false);
        if (audio.Channels is < 1 or > 2 || audio.Duration is <= 0 or > 10 ||
            audio.Samples.Any(x => !float.IsFinite(x)))
            throw new InvalidDataException("Expected a mono/stereo hit sound up to 10 seconds long.");
        return audio;
    }
}

/// <summary>预览和视频共用的单声部混音。每次命中从头播放，和弦不叠加，地雷不触发。</summary>
internal sealed class NoteHitMixer(PlayedHits score, NativeInterludeRoute? route, double offset, NoteHitSound sound)
{
    long? voiceStart;
    long? nextFrame;

    internal bool TryUpdate(PlayedHits other, NativeInterludeRoute? otherRoute, double otherOffset, NoteHitSound otherSound)
    {
        if (score != other || !ReferenceEquals(route, otherRoute) || offset != otherOffset ||
            !ReferenceEquals(sound.Clip, otherSound.Clip)) return false;
        // 同一份采样只改增益或长条开关时，下一块音频直接使用新值，不反复清空歌曲队列。
        sound = otherSound;
        return true;
    }

    internal void Reset() => voiceStart = nextFrame = null;

    // 仅查询本次入队的采样区间。跳转可以再次命中同一音符；剧情暂停不反复触发冻结点。
    IEnumerable<long> Triggers(long start, long end, int rate)
    {
        double lo = (start - .5) / rate - offset, hi = (end + .5) / rate - offset;
        if (route == null)
        {
            foreach (var (hit, _) in score.HitsBetween(lo, hi, sound.HoldTicks))
                if (hit.Kind != ScoreState.HitKind.Mine) yield return (long)Math.Round((hit.Time + offset) * rate);
            yield break;
        }
        foreach (var leg in route.Legs)
        {
            if (leg.Hold || leg.PresentationStart > hi || leg.PresentationStart + leg.Duration < lo) continue;
            double shift = leg.PresentationStart - leg.SongStart;
            foreach (var (hit, _) in score.HitsBetween(Math.Max(lo - shift, leg.SongStart), Math.Min(hi - shift, leg.SongEnd), sound.HoldTicks))
                if (hit.Kind != ScoreState.HitKind.Mine && hit.Time < leg.SongEnd)
                    yield return (long)Math.Round((hit.Time + shift + offset) * rate);
        }
    }

    internal void Mix(Span<float> pcm, long start, int rate, int channels)
    {
        if (start != nextFrame) Reset();
        long end = start + pcm.Length / channels, cursor = start;
        foreach (long frame in Triggers(start, end, rate))
        {
            if (frame < start || frame >= end || voiceStart == frame) continue;
            AddVoice(pcm, start, cursor, frame, rate, channels);
            voiceStart = cursor = frame;
        }
        AddVoice(pcm, start, cursor, end, rate, channels);
        nextFrame = end;
    }

    void AddVoice(Span<float> pcm, long start, long from, long until, int rate, int channels)
    {
        if (voiceStart is not long trigger) return;
        var clip = sound.Clip;
        int count = clip.Samples.Length / clip.Channels;
        float Sample(int i, int c) => clip.Channels == 1 ? clip.Samples[i] :
            channels == 1 ? (clip.Samples[i * 2] + clip.Samples[i * 2 + 1]) * .5f : clip.Samples[i * 2 + c];
        for (long frame = from; frame < until; frame++)
        {
            double position = (frame - trigger) * (double)clip.Rate / rate;
            if (position >= count) { voiceStart = null; break; }
            int left = (int)position, right = Math.Min(count - 1, left + 1);
            double fraction = position - left;
            for (int c = 0; c < Math.Min(2, channels); c++)
            {
                int index = (int)(frame - start) * channels + c;
                double value = Sample(left, c) * (1 - fraction) + Sample(right, c) * fraction;
                pcm[index] = (float)Math.Clamp(pcm[index] + value * sound.Gain, -1, 1);
            }
        }
    }
}
