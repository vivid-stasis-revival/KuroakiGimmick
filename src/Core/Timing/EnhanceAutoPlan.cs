namespace KuroakiGimmick.Core;

/// <summary>
/// 以谱面时间（秒）离线编排四键输入。先按 6222 的七条判定队列排队，再按实际占键
/// 和雷区选取最接近标称时刻的合法按键；没有随机误差、疲劳或依据 BPM 调整的手速上限。
/// </summary>
internal sealed partial class EnhanceAutoPlan
{
    internal readonly record struct Press(double Start, double End)
    {
        internal bool Down(double time) => Start <= time && time < End;
    }

    // 22ms 是光柱的常规点按时长，不是连打限制。必要时缩短，只保留按下、松开各 1ms。
    const double Tap = .022, Step = .001, MineWindow = .035, TailGrace = .150, Epsilon = 1e-9;
    readonly List<Press>[] keys = [[], [], [], []];
    internal readonly record struct NoteWindow(double Start, double End, double DimAt = double.PositiveInfinity);
    readonly Dictionary<int, NoteWindow> shifted = [];
    internal int PressCount => keys.Sum(k => k.Count);

    internal Press Key(int lane, double time)
    {
        var list = keys[lane];
        int next = SortedSearch.UpperBound(list, time, static p => p.Start);
        return next == 0 ? new Press(double.NegativeInfinity, double.NegativeInfinity) : list[next - 1];
    }

    internal int Mask(double time)
    {
        int mask = 0;
        for (int key = 0; key < 4; key++) if (Key(key, time).Down(time)) mask |= 1 << key;
        return mask;
    }

    internal NoteWindow Visibility(int order, Note n) =>
        shifted.TryGetValue(order, out var p) ? p : new(n.Time, n.JudgementEnd);

    // cc.timings=[35,70,110,150,200]。Step 先结算超时、再处理按下，所以迟到边界不含 200ms。
    // 普通 Bumper(1) 与 Hold 头(2) 只判命中；Timing Bumper(8) 和 Chip 一样按偏差分档。
    internal static int Grade(int type, double offset)
    {
        if (type == 2) return offset >= -.150 - Epsilon && offset < .150 - Epsilon ? 0 : 4;
        if (offset >= .200 - Epsilon || offset < -.200 - Epsilon) return 4;
        if (type == 1) return 0;
        if (offset < -.150 - Epsilon) return 4;
        double d = Math.Abs(offset);
        return d <= .035 + Epsilon ? 0 : d <= .070 + Epsilon ? 1 : d <= .110 + Epsilon ? 2 : 3;
    }

    readonly record struct Target(Note Note, int Order)
    {
        internal bool Wide => Note.Type is 1 or 7 or 8;
        internal bool Mine => Note.Type is 6 or 7;
        internal bool ValidLane => (uint)Note.Lane < (Wide ? 3u : 4u);
        internal int Channel => Note.Lane + (Wide ? 4 : 0);
        internal int Blocks => Wide ? (1 << Channel) | (3 << Note.Lane) :
            (1 << Channel) | ((3 << (Note.Lane + 3)) & 0x70);
        internal double Expiry => Note.Time + (Note.Type == 2 ? .150 : .200);
    }

    // 原版 lanes_blocked：宽键排在相邻两条普通轨的同拍音符前面。不同宽轨不互相阻塞。
    static double ReadyAt(double[] times, int mask)
    {
        double result = double.NegativeInfinity;
        for (int i = 0; i < times.Length; i++)
            if ((mask & (1 << i)) != 0)
                result = Math.Max(result, times[i]);
        return result;
    }

    readonly record struct Choice(int Key, double At, double Release, double Cost);

    internal EnhanceAutoPlan(NoteIndex index, IBeatClock bpm, ScoreState perfect)
    {
        noteValue = perfect.NoteValue;
        rollRate = perfect.NoteCount == 0 ? 0 : 60 * 359800d / perfect.NoteCount;
        var targets = index.Visible(double.NegativeInfinity, double.PositiveInfinity)
            .Select(e => new Target(e.Value.Note, e.Order))
            .Where(t => t.Note.Type is 0 or 1 or 2 or 6 or 7 or 8)
            .OrderBy(t => t.Note.Time).ThenByDescending(t => t.Wide).ToArray();
        var deadlines = new double[targets.Length];
        var preferred = new double[targets.Length];
        var mines = new List<double>[] { [], [], [], [] };
        var upcoming = new List<double>[] { [], [], [], [] };
        foreach (var t in targets)
        {
            if (!t.ValidLane) continue;
            if (t.Mine)
            {
                mines[t.Note.Lane].Add(t.Note.Time);
                if (t.Wide) mines[t.Note.Lane + 1].Add(t.Note.Time);
            }
            else if (!t.Wide) upcoming[t.Note.Lane].Add(t.Note.Time);
        }

        // 反向传递截止时间。若后面是同轨雷区/密集叠键，要给它们留出位置，不能只向后挤。
        var latest = Enumerable.Repeat(double.PositiveInfinity, 7).ToArray();
        var ideal = (double[])latest.Clone();
        for (int i = targets.Length - 1; i >= 0; i--)
        {
            var t = targets[i];
            if (!t.ValidLane) continue;
            int channel = t.Channel;
            if (t.Mine)
            {
                // 相邻宽键可以借另一键避雷，只有本判定队列必须在雷区之前出队。
                ideal[channel] = latest[channel] = t.Note.Time - MineWindow - Step;
                continue;
            }
            double earliest = t.Note.Time - (t.Note.Type == 1 ? .200 : .150);
            double perfectEnd = t.Note.Time + (t.Note.Type is 0 or 8 ? .035 : 0);
            double gap = t.Wide ? Step : 2 * Step;
            deadlines[i] = Math.Min(t.Expiry - Step, latest[channel]);
            preferred[i] = Math.Min(perfectEnd, ideal[channel]);
            latest[channel] = Math.Max(earliest, deadlines[i] - gap);
            ideal[channel] = Math.Max(t.Note.Time - .035, preferred[i] - gap);
        }

        var ready = Enumerable.Repeat(double.NegativeInfinity, 7).ToArray();
        var occupied = new Target?[4];
        // occupied 只管尚未给出尾判的 Hold；断掉的 Hold 仍可用同一物理键接后续节拍。
        var sustainUntil = Enumerable.Repeat(double.NegativeInfinity, 4).ToArray();
        var events = new List<Result>(checked((int)perfect.NoteCount));
        for (int i = 0; i < targets.Length;)
        {
            var t = targets[i];
            var n = t.Note;
            if (!t.ValidLane)
            {
                Commit(t, null);
                i++;
                continue;
            }
            if (t.Mine)
            {
                // 雷在判定区结束时通过。遗留的长条若必须穿雷，记录实际冲突。
                double contact = double.PositiveInfinity;
                for (int k = n.Lane; k <= n.Lane + (t.Wide ? 1 : 0); k++)
                    if (keys[k].Count > 0 && keys[k][^1].End > n.Time - MineWindow + Epsilon)
                        contact = Math.Min(contact, Math.Max(n.Time - MineWindow, keys[k][^1].Start));
                double at = Math.Min(contact, n.Time + MineWindow);
                Add(t, at, double.IsFinite(contact) ? 4 : 0, -1, ScoreState.HitKind.Mine);
                ready[t.Channel] = Math.Max(ready[t.Channel], at + Step);
                for (int k = n.Lane; k <= n.Lane + (t.Wide ? 1 : 0); k++)
                    ResumeAfterMine(k, n.Time);
                i++;
                continue;
            }
            if (!t.Wide)
            {
                Commit(t, Candidate(i, n.Lane));
                i++;
                continue;
            }

            // 对同拍的不同宽轨一起匹配，先保命中数，再保判定档位，最后比较偏差和下一固定键。
            int count = 1, channels = 1 << t.Channel;
            while (i + count < targets.Length)
            {
                var b = targets[i + count];
                if (!b.ValidLane || !b.Wide || b.Mine || b.Note.Time != n.Time || (channels & (1 << b.Channel)) != 0) break;
                channels |= 1 << b.Channel;
                count++;
            }
            Match(i, count);
            i += count;
        }
        for (int k = 0; k < 4; k++) FinishHold(k);
        // 等所有按键的截断和续按都确定后，再按 obj_pressed_holds.Step 的 pressed 判定 piece。
        foreach (var target in targets)
            if (target.Note.Type == 2) AddTicks(target);
        if (events.Count != perfect.NoteCount)
            throw new InvalidDataException("EnhanceAuto judgement count differs from the chart.");
        totals = BuildResults(events);
        results = events;
        foreach (var result in events)
            if (result.Tier > (Worst?.Tier ?? 0)) Worst = result;

        Choice? Candidate(int i, int k)
        {
            var t = targets[i];
            var n = t.Note;
            double earliest = Math.Max(n.Time - (n.Type == 1 ? .2 : .15), ReadyAt(ready, t.Blocks));
            double latestAt = deadlines[i];
            if (n.Type == 2 && n.End > n.Time) latestAt = Math.Min(latestAt, n.End - Step);
            var lane = keys[k];
            bool dropTail = false;
            if (lane.Count > 0)
            {
                var last = lane[^1];
                double release = last.Start + Step;
                if (occupied[k] is { } hold)
                {
                    double full = Math.Max(release, Math.Min(last.End, hold.Note.End - TailGrace));
                    // 能保尾判时先用 150ms 宽限；否则松手给一次 GOOD，重新按下可继续接 tick。
                    dropTail = full + Step > latestAt + Epsilon;
                    if (!dropTail) release = full;
                }
                earliest = Math.Max(earliest, release + Step);
            }
            if (earliest > latestAt + Epsilon) return null;
            double at = Math.Max(earliest, Math.Min(n.Time, Math.Min(preferred[i], latestAt)));
            var hazards = mines[k];
            int m = SortedSearch.LowerBound(hazards, at - MineWindow - Epsilon, static x => x);
            // 同一个物理键可能受短雷和宽雷共同约束，连续雷区不能只跳过第一颗。
            if (m < hazards.Count && hazards[m] - MineWindow < at + Step - Epsilon)
            {
                int j = m;
                double early = hazards[j] - MineWindow - Step;
                while (--j >= 0 && early <= hazards[j] + MineWindow + Epsilon)
                    early = hazards[j] - MineWindow - Step;
                double late = hazards[m] + MineWindow + Step;
                while (++m < hazards.Count && hazards[m] - MineWindow < late + Step - Epsilon)
                    late = hazards[m] + MineWindow + Step;
                if (early >= earliest - Epsilon && (late > latestAt || n.Time - early <= late - n.Time))
                {
                    at = early;
                    m = j + 1;
                }
                else if (late <= latestAt + Epsilon) at = late;
                else return null;
            }
            // 判定时尾锚已经过去：只需一次按下沿，不倒着占键。
            bool sustain = n.Type == 2 && n.End > at;
            double end = sustain ? n.End : at + Tap;
            // 尾判宽限内没有后续 tick，不额外延长借键的点按。
            if (at <= sustainUntil[k] - TailGrace + Epsilon) end = Math.Max(end, sustainUntil[k]);
            if (m < hazards.Count) end = Math.Min(end, hazards[m] - MineWindow);
            int tier = Grade(n.Type, at - n.Time);
            if (tier == 4 || end <= at) return null;
            int next = SortedSearch.LowerBound(upcoming[k], n.Time, static x => x);
            double gap = next < upcoming[k].Count ? upcoming[k][next] - at : double.PositiveInfinity;
            // 尾判宽限允许提前松键，不代表该键已经空闲。按 Commit 实际会截断的
            // 按键区间计价：同档时优先保住 Hold，另一键不可用时仍允许借用宽限。
            bool cutsHold = t.Wide && occupied[k] != null && lane[^1].End > at - Step + Epsilon;
            double tailCost = dropTail ? 4 : cutsHold ? .25 : 0;
            double cost = tailCost + tier + Math.Abs(at - n.Time) + (gap < Tap ? .0001 : 0);
            return new(k, at, end, cost);
        }

        // 同等代价时先试空闲更久的手指。复用实际按键历史，让双侧连打各自轮指，
        // 且不改变 Hold、避雷、下一固定键和同拍共享按下沿的代价。
        (Choice? First, Choice? Second) BumperChoices(int index)
        {
            int left = targets[index].Note.Lane, right = left + 1;
            double LastRelease(int k) => keys[k].Count == 0 ? double.NegativeInfinity : keys[k][^1].End;
            if (LastRelease(right) < LastRelease(left)) (left, right) = (right, left);
            return (Candidate(index, left), Candidate(index, right));
        }

        void Match(int start, int count)
        {
            if (count == 1)
            {
                var (first, second) = BumperChoices(start);
                Commit(targets[start], first == null || second?.Cost < first.Value.Cost ? second : first);
                return;
            }
            var choices = new Choice?[count, 2];
            for (int i = 0; i < count; i++)
                (choices[i, 0], choices[i, 1]) = BumperChoices(start + i);
            var current = new Choice?[count];
            var best = new Choice?[count];
            double bestCost = double.PositiveInfinity;
            Search(0, 0, 0);
            for (int i = 0; i < count; i++) Commit(targets[start + i], best[i]);

            void Search(int i, int used, double cost)
            {
                if (cost >= bestCost) return;
                if (i == count)
                {
                    bestCost = cost;
                    current.CopyTo(best, 0);
                    return;
                }
                for (int j = 0; j < 2; j++)
                {
                    if (choices[i, j] is not { } c) continue;
                    // input_bumper_check_pressed 是两个物理键的 OR。相邻宽轨同一时刻
                    // 都可响应该键的同一个按下沿，不需要凭空造出第二次按下。
                    bool shared = (used & (1 << c.Key)) != 0;
                    if (shared)
                    {
                        bool sameEdge = false;
                        for (int k = 0; k < i; k++)
                            if (current[k] is { } earlier && earlier.Key == c.Key && earlier.At == c.At) sameEdge = true;
                        if (!sameEdge) continue;
                    }
                    current[i] = c;
                    Search(i + 1, used | (1 << c.Key), cost + c.Cost + (shared ? .00001 : 0));
                }
                current[i] = null;
                Search(i + 1, used, cost + 20);
            }
        }

        void Commit(Target t, Choice? choice)
        {
            var n = t.Note;
            var kind = t.Wide ? ScoreState.HitKind.Wide : ScoreState.HitKind.Note;
            if (choice is not { } c)
            {
                Add(t, t.Expiry, 4, -1, kind);
                if (t.ValidLane) ready[t.Channel] = Math.Max(ready[t.Channel], t.Expiry);
                if (n.Type == 2)
                {
                    Add(t, t.Expiry, 4, -1, kind, tail: true);
                }
                return;
            }
            var lane = keys[c.Key];
            if (lane.Count == 0 || lane[^1].Start != c.At)
            {
                if (lane.Count > 0 && lane[^1].End > c.At - Step)
                    lane[^1] = lane[^1] with { End = c.At - Step };
                FinishHold(c.Key);
                lane.Add(new(c.At, c.Release));
            }
            ready[t.Channel] = c.At + Step;
            Add(t, c.At, Grade(n.Type, c.At - n.Time), c.Key, kind);
            if (n.Type == 2)
            {
                if (n.End <= c.At)
                {
                    Add(t, c.At, 0, c.Key, kind, tail: true);
                    return;
                }
                occupied[c.Key] = t;
                sustainUntil[c.Key] = Math.Max(sustainUntil[c.Key], n.End);
            }
        }

        void FinishHold(int k)
        {
            if (occupied[k] is not { } t) return;
            double release = Math.Min(keys[k][^1].End, t.Note.End);
            int tier = release < t.Note.End - TailGrace - Epsilon ? 3 : 0;
            Add(t, release, tier, k, ScoreState.HitKind.Note, tail: true);
            occupied[k] = null;
        }

        void ResumeAfterMine(int k, double mine)
        {
            // 雷区结束后再按住；多颗雷重叠时等最后一颗。续按不产生新头判或尾判。
            double start = mine + MineWindow + Step;
            if (mine - MineWindow > sustainUntil[k] - TailGrace || sustainUntil[k] <= start || keys[k][^1].Start >= start) return;
            var hazards = mines[k];
            int next = SortedSearch.UpperBound(hazards, mine, static x => x);
            double end = sustainUntil[k];
            if (next < hazards.Count) end = Math.Min(end, hazards[next] - MineWindow);
            if (end < start + Step) return;
            FinishHold(k);
            keys[k].Add(new(start, end));
        }

        void AddTicks(Target t)
        {
            var n = t.Note;
            double period = 60000 / bpm.BpmAtBeat(bpm.Beat(n.Time));
            int count = (int)Math.Min(100_000, Math.Floor(((n.End - n.Time) * 1000 - 150) / period));
            if (count <= 0) return;
            var window = Visibility(t.Order, n);
            var lane = t.ValidLane ? keys[n.Lane] : null;
            for (int part = 1; part <= count; part++)
            {
                double tick = n.Time + part * period / 1000;
                double due = Math.Max(window.Start, tick);
                // 物理键未按下时，piece 仍等待最多 200ms；超时只漏这一拍。
                double at = due;
                if (due >= window.DimAt && lane != null)
                {
                    int next = SortedSearch.UpperBound(lane, due, static p => p.Start);
                    if (next == 0 || !lane[next - 1].Down(due))
                        at = next < lane.Count ? lane[next].Start : double.PositiveInfinity;
                }
                if (lane == null) at = double.PositiveInfinity;
                bool hit = at <= tick + .200 + Epsilon;
                if (!hit) at = tick + .200;
                Add(t, at, hit ? 0 : 4, hit ? n.Lane : -1, ScoreState.HitKind.HoldTick, tickTime: tick);
                if (at > window.End) shifted[t.Order] = window with { End = at };
            }
        }

        void Add(Target t, double at, int tier, int key, ScoreState.HitKind kind, bool tail = false, double? tickTime = null)
        {
            var n = t.Note;
            double nominal = tail ? n.JudgementEnd : tickTime ?? n.Time;
            events.Add(new(new(at, t.Channel, kind, (n.Time - at) * 1000), tier, key, nominal, t.Order));
            if (kind == ScoreState.HitKind.HoldTick) return;
            if (tail)
            {
                // hold.held 在首次松开后永久为 false；仍绘制到尾锚且不再绘制头帽。
                var window = Visibility(t.Order, n);
                if (n.IsReversedHold && at != n.JudgementEnd)
                    shifted[t.Order] = new(window.Start, at);
                else if (at != n.JudgementEnd || key < 0)
                    shifted[t.Order] = window with { End = Math.Max(at, n.JudgementEnd), DimAt = at };
            }
            else if (at != n.Time) shifted[t.Order] = new(at, n.Type == 2 ? n.JudgementEnd : at);
        }
    }
}
