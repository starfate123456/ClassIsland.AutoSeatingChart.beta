namespace AutoSeatingChart.Seating;

public static partial class RotationPlanner
{
    // 每期依次放可交换的整桌、单人座、固定同学的同桌和固定学生。
    // 最后两类在位置优化时保持不动，以免打乱本期的配对。
    private static int[] PlanWithPins(Classroom room, Week[] weeks, int[] order, Random rng, bool continuing,
        Dictionary<Guid, Guid> previous, CancellationToken cancel)
    {
        var students = room.Students;
        var ids = order.ToDictionary(i => students[i].Id);
        var pins = room.FixedSeats.OrderBy(x => x.Seat.Row).ThenBy(x => x.Seat.Col).ToArray();
        var occupied = pins.Select(p => p.Seat).ToHashSet();
        int Flat(SeatId seat) => seat.Row * room.Cols + seat.Col;
        var anchored = pins.Select(x => ids[x.StudentId]).ToArray();
        var moving = order.Except(anchored).ToArray();
        int m = moving.Length;
        int cycle = Math.Max(1, m % 2 == 0 ? m - 1 : m);
        if (!continuing) rng.Shuffle(moving);
        var sides = pins.Select(p => (Seat: new SeatId(p.Seat.Row, p.Seat.Col ^ 1), Person: ids[p.StudentId]))
            .Where(p => room.Contains(p.Seat) && !occupied.Contains(p.Seat) && !room.UnavailableSeats.Contains(p.Seat)).ToArray();
        var free = room with
        {
            Students = students.Take(Math.Max(0, m - sides.Length)).ToList(),
            UnavailableSeats = [..room.UnavailableSeats, ..occupied, ..sides.Select(x=>x.Seat)]
        };
        var patterns = new[] { Template(free, false), Template(free, true) };
        int n = students.Count;
        var times = new int[n,n];
        var solo = new int[n];
        var beside = new int[n];
        var last = Enumerable.Repeat(-1,n).ToArray();
        foreach (var (a,b) in previous) last[ids[a]] = ids[b];
        for (int w = 0; w < weeks.Length; w++)
        {
            cancel.ThrowIfCancellationRequested();
            var (slots, tables) = patterns[w%2];
            int t = w % cycle;
            var pairs = new List<(int A,int B)>();
            if (m >= 2 && m % 2 == 0) pairs.Add((moving[^1], moving[t]));
            for (int d = 1; d <= cycle/2; d++)
                pairs.Add((moving[(t+d)%cycle], moving[(t+cycle-d)%cycle]));
            var shuffled = pairs.ToArray();
            rng.Shuffle(shuffled);
            var people = new List<int>(n);
            var rest = new List<int>();
            if (m%2 == 1) rest.Add(moving[t]);
            foreach (var (a,b) in shuffled.OrderByDescending(p =>
                beside[p.A]+beside[p.B]+solo[p.A]+solo[p.B] - (last[p.A]==p.B ? 1000 : 0)))
            {
                var bucket = people.Count < tables*2 ? people : rest;
                bucket.Add(a); bucket.Add(b);
            }
            while (people.Count < slots.Length)
            {
                var a = rest.MinBy(i => solo[i]);
                people.Add(a); rest.Remove(a); solo[a]++;
            }
            var chairs = slots.ToList();
            var neighbors = sides.Skip(w % Math.Max(1,sides.Length)).Concat(sides.Take(w % Math.Max(1,sides.Length)))
                .Take(rest.Count).ToArray();
            foreach (var (seat,pin) in neighbors)
            {
                var person = rest.MinBy(i => 100 * times[i,pin] + (last[i]==pin ? 1000 : 0) + beside[i]);
                rest.Remove(person);
                times[person,pin]++;
                beside[person]++;
                chairs.Add(Flat(seat)); people.Add(person);
            }
            chairs.AddRange(pins.Select(p => Flat(p.Seat)));
            people.AddRange(anchored);
            weeks[w] = new Week(chairs.ToArray(), people.ToArray(), tables, n - slots.Length);
            Array.Fill(last,-1);
            for (int j = 0; j < 2*tables; j++) last[people[j]]=people[j^1];
            for (int j = 0; j < neighbors.Length; j++) last[people[slots.Length+j]]=neighbors[j].Person;
        }
        var next = moving.ToArray();
        if (m > 0) for (int i=0; i<cycle; i++) next[i]=moving[(weeks.Length+i)%cycle];
        return [.. next, .. anchored];
    }
}
