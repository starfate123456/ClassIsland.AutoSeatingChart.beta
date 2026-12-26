namespace AutoSeatingChart.Seating;

/// <summary>先做循环配对，再在不拆散同桌的前提下全局优化桌位。</summary>
public static partial class RotationPlanner
{
    public static RotationSchedule Generate(Classroom room, DateOnly start, int interval, int periods,
        int seed, CancellationToken cancel = default)
    {
        cancel.ThrowIfCancellationRequested();
        if (room.Validate() is { } error) throw new ArgumentException(error);
        if (room.Students.Count == 0) throw new ArgumentException("请先粘贴学生名单。");
        if (periods is < 1 or > RotationSchedule.MaxPeriods || interval is not (1 or 2) ||
            start.DayNumber > DateOnly.MaxValue.DayNumber - periods * interval * 7)
            throw new ArgumentException("请核对起始日期、间隔和期数。");
        var rng = new Random(seed);
        var n = room.Students.Count;
        var templates = room.FixedSeats.Count == 0 ? new[] { Template(room, false), Template(room, true) } : null;
        var weeks = new Week[periods];
        var solo = new int[n];
        int cycle = n % 2 == 0 ? Math.Max(1, n - 1) : n;
        var order = Enumerable.Range(0, n).ToArray();
        var prior = room.Rotation?.Schedule;
        bool continuing = prior?.CanContinue(room, start) == true;
        if (continuing)
        {
            var byId = order.ToDictionary(i => room.Students[i].Id);
            order = prior!.NextPairing!.Select(id => byId[id]).ToArray();
        }
        // 偶数班将最后一人作为固定配对点。奇数班的固定点为空位。
        var ring = order[..cycle];
        var last = room.CurrentPlan?.Assignments.ToDictionary(a => a.Seat, a => a.StudentId) ?? [];
        var lastMate = new Dictionary<Guid, Guid>();
        foreach (var (pos, person) in last)
            if (last.TryGetValue(new SeatId(pos.Row, pos.Col ^ 1), out var mate)) lastMate[person] = mate;
        if (templates == null) order = PlanWithPins(room, weeks, order, rng, continuing, lastMate, cancel);
        else for (int w = 0; w < periods; w++)
        {
            cancel.ThrowIfCancellationRequested();
            var (slots, tables) = templates[w % 2];
            int t = w % cycle;
            if (w == 0 && !continuing)
            {
                // 首次编排时，尽量避免首期与当前座位重复同桌。
                for (int attempt = 0; attempt < 32; attempt++)
                {
                    rng.Shuffle(ring);
                    if (Pairs().All(p => !lastMate.TryGetValue(room.Students[p.A].Id, out var mate) ||
                                         mate != room.Students[p.B].Id)) break;
                }
            }
            IEnumerable<(int A, int B)> Pairs()
            {
                if (n % 2 == 0) yield return (order[^1], ring[t]);
                for (int d = 1; d <= cycle / 2; d++)
                    yield return (ring[(t + d) % cycle], ring[(t + cycle - d) % cycle]);
            }
            var pairs = Pairs().ToArray();
            rng.Shuffle(pairs);
            // 物理缺座导致的额外单座，优先分给之前较少单坐的两人。
            if (tables < pairs.Length)
                pairs = pairs.OrderByDescending(p => solo[p.A] + solo[p.B]).ToArray();
            int[] people = new int[n];
            int at = 0;
            lastMate.Clear();
            foreach (var (a,b) in pairs)
            {
                if (at < tables * 2)
                {
                    lastMate[room.Students[a].Id] = room.Students[b].Id;
                    lastMate[room.Students[b].Id] = room.Students[a].Id;
                }
                people[at++] = a;
                people[at++] = b;
            }
            if (n % 2 != 0) people[at] = ring[t];
            for (int j = tables * 2; j < n; j++) solo[people[j]]++;
            weeks[w] = new Week(slots, people, tables);
        }
        // 全部固定或只有一个可调位置时不存在交换组合。
        if (weeks.Any(week => n - week.Locked >= 2))
            new Placement(room, weeks).Improve(rng, cancel);
        cancel.ThrowIfCancellationRequested();
        var now = DateTimeOffset.Now;
        var plans = weeks.Select((week, w) =>
            new SeatingPlan(Guid.NewGuid(), $"轮换 · 第 {w + 1} 期", now, "auto",
                week.Slots.Select((seat, i) => new SeatAssignment(new SeatId(seat / room.Cols, seat % room.Cols),
                    room.Students[week.People[i]].Id)).ToList(), "rotation")).ToList();
        // 仅保存续排起点，取用时仍以老师确认好的逐期分配为准。
        if (templates != null) for (int i = 0; i < cycle; i++) order[i] = ring[(periods + i) % cycle];
        return new RotationSchedule(Guid.NewGuid(), start, interval, seed, room.Rows, room.Cols,
            [.. room.UnavailableSeats], plans, order.Select(i => room.Students[i].Id).ToList(), [..room.FixedSeats]);
    }

    // 每一排至多 12 列。枚举末排可用子集，先最大化完整同桌，再居中。
    private static (int[] Slots, int Tables) Template(Classroom room, bool mirror)
    {
        var paired = new List<int>();
        var singles = new List<int>();
        int remaining = room.Students.Count;
        for (int r = 0; r < room.Rows && remaining > 0; r++)
        {
            int available = 0;
            for (int c = 0; c < room.Cols; c++)
                if (!room.UnavailableSeats.Contains(new SeatId(r, c))) available |= 1 << c;
            int need = Math.Min(remaining, System.Numerics.BitOperations.PopCount((uint)available));
            int best = available, score = int.MaxValue;
            for (int mask = available; mask > 0; mask = (mask - 1) & available)
            {
                if (System.Numerics.BitOperations.PopCount((uint)mask) != need) continue;
                int cost = 0;
                for (int c = 0; c < room.Cols; c++)
                {
                    if ((mask & (1 << c)) == 0) continue;
                    cost += Math.Abs(2 * c - room.Cols + 1);
                    if ((mask & (1 << (c ^ 1))) == 0) cost += 200;
                }
                if (cost < score || (!mirror && cost == score)) { best = mask; score = cost; }
                if (mask == available) break;
            }
            for (int c = 0; c < room.Cols; c++)
            {
                if ((best & (1 << c)) == 0) continue;
                var list = (best & (1 << (c ^ 1))) != 0 ? paired : singles;
                list.Add(r * room.Cols + c);
            }
            remaining -= need;
        }
        return ([.. paired, .. singles], paired.Count / 2);
    }

    private sealed record Week(int[] Slots, int[] People, int Tables, int Locked = 0);

    private sealed class Placement
    {
        private readonly Week[] _weeks;
        private readonly int _n, _cols;
        private readonly int[,] _at, _row, _col, _seat, _history;
        private readonly int[] _front, _left, _frontSign, _leftSign, _prior;

        public Placement(Classroom room, Week[] weeks)
        {
            _weeks = weeks;
            _n = room.Students.Count;
            _cols = room.Cols;
            int slots = room.Rows * _cols;
            _at = new int[weeks.Length, _n];
            _seat = new int[_n, slots];
            _row = new int[_n, room.Rows];
            _col = new int[_n, _cols];
            _history = new int[_n, slots];
            _front = new int[_n];
            _left = new int[_n];
            _frontSign = Enumerable.Range(0, slots).Select(s => Math.Sign(2 * (s / _cols) + 1 - room.Rows)).ToArray();
            _leftSign = Enumerable.Range(0, slots).Select(s => Math.Sign(2 * (s % _cols) + 1 - _cols)).ToArray();
            var prior = room.CurrentPlan?.Assignments.ToDictionary(a=>a.StudentId, a=>a.Seat.Row * _cols + a.Seat.Col);
            _prior = Enumerable.Repeat(-1, _n).ToArray();
            for (int i = 0; i < _n; i++)
            {
                Guid id = room.Students[i].Id;
                if (prior != null && prior.TryGetValue(id, out int seat)) _prior[i] = seat;
                if (room.RecentSeats.TryGetValue(id, out var history))
                    foreach (var h in history.Where(room.Contains)) _history[i, h.Row * _cols + h.Col]++;
            }
            for (int w = 0; w < weeks.Length; w++)
                for (int j = 0; j < _n; j++)
                {
                    int person = weeks[w].People[j], pos = weeks[w].Slots[j];
                    _at[w, person] = pos;
                    Count(person, pos, 1);
                }
        }

        private void Count(int p, int s, int d)
        {
            _seat[p,s] += d;
            _row[p,s / _cols] += d;
            _col[p,s % _cols] += d;
            _front[p] += d * _frontSign[s];
            _left[p] += d * _leftSign[s];
        }

        // 一次只改变 2 或 4 名学生，使用次数变化量计算代价，不逐次重算整张计划。
        private int Delta(int w, int p, int dst)
        {
            int src = _at[w,p], a = src / _cols, b = dst / _cols;
            int c = src % _cols, d = dst % _cols;
            int cost = 95 * (1 + _seat[p,dst] - _seat[p,src]);
            if (a != b)
            {
                cost += 10 * (1 + _row[p,b] - _row[p,a]);
                cost += (_row[p,a] == 1 ? 30 : 0) - (_row[p,b] == 0 ? 30 : 0);
            }
            if (c != d)
            {
                cost += 10 * (1 + _col[p,d] - _col[p,c]);
                cost += (_col[p,c] == 1 ? 30 : 0) - (_col[p,d] == 0 ? 30 : 0);
            }
            int df = _frontSign[dst] - _frontSign[src], dl = _leftSign[dst] - _leftSign[src];
            cost += df * (2 * _front[p] + df) + dl * (2 * _left[p] + dl);
            int before = w > 0 ? _at[w-1,p] : _prior[p];
            if (before >= 0) cost += Neighbor(dst, before) - Neighbor(src, before);
            if (w+1 < _weeks.Length)
                cost += Neighbor(dst,_at[w+1,p]) - Neighbor(src,_at[w+1,p]);
            if (w < 3) cost += (3 - w) * (_history[p,dst] - _history[p,src]);
            return cost;
        }

        private int Neighbor(int pos, int other) => (pos == other ? 100 : 0) +
            (pos / _cols == other / _cols ? 23 : 0) + (pos % _cols == other % _cols ? 4 : 0);

        private void Swap(Week week, int w, int a, int b)
        {
            int i = week.People[a], j = week.People[b], x = week.Slots[a], y = week.Slots[b];
            Count(i,x,-1); Count(j,y,-1); Count(i,y,1); Count(j,x,1);
            _at[w,i] = y; _at[w,j] = x;
            week.People[a] = j; week.People[b] = i;
        }

        public void Improve(Random rng, CancellationToken cancel)
        {
            if (_n < 2) return;
            int attempts = Math.Clamp(_weeks.Length * _n * 480, 16000, 1600000);
            for (int i = 0; i < attempts; i++)
            {
                if ((i & 1023) == 0) cancel.ThrowIfCancellationRequested();
                int w = rng.Next(_weeks.Length);
                var week = _weeks[w];
                int paired = 2 * week.Tables;
                int unlocked = _n - week.Locked;
                if (unlocked < 2) continue;
                int a = rng.Next(unlocked), b, c = -1, d = -1;
                if (a >= paired) b = rng.Next(paired, unlocked);
                else if (rng.Next(4) == 0 || paired == 2) b = a ^ 1;
                else
                {
                    b = rng.Next(paired);
                    if (a / 2 == b / 2) continue;
                    c = a ^ 1; d = b ^ 1;
                }
                if (a == b) continue;
                int cost = Delta(w,week.People[a],week.Slots[b]) + Delta(w,week.People[b],week.Slots[a]);
                if (c >= 0)
                    cost += Delta(w,week.People[c],week.Slots[d]) + Delta(w,week.People[d],week.Slots[c]);
                if (cost > 0)
                {
                    double cooldown = 1 - (double)i / attempts;
                    double temperature = 24 * cooldown * cooldown + .1;
                    if (cost > 30 * temperature || rng.NextDouble() > Math.Exp(-cost / temperature)) continue;
                }
                Swap(week,w,a,b);
                if (c >= 0) Swap(week,w,c,d);
            }
        }
    }
}
