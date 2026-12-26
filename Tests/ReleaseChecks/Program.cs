using System;
using System.Collections.Generic;
using System.Linq;
using AutoSeatingChart.Seating;

int checks = 0;
void Check(IEnumerable<string>? roster, string? result, int count, params string[] expected)
{
    bool ok = RollCallMatcher.TryMatch(roster, result, count, out var picked);
    if (ok != (expected.Length > 0) || !picked.SequenceEqual(expected))
        throw new InvalidOperationException($"Matcher check {checks + 1} failed");
    checks++;
}

var roster = new[] { " 甲 ", "乙", "丙", "", "丁", "丁" };
Check(roster, "甲", 1, "甲");
Check(roster, " 乙 、 甲 ", 2, "乙", "甲");
Check(roster, "甲、丁", 2);
Check(roster, "丁", 1);
Check(roster, "甲、甲", 2);
Check(roster, "甲、戊", 2);
Check(roster, "甲、", 2);
Check(roster, "、乙", 2);
Check(roster, "甲、、乙", 2);
Check(roster, "甲、乙、丙", 2);
Check(roster, "甲、乙", 1);
Check(roster, "乙", 2);
Check(roster, "甲", 0);
Check(roster, "甲、乙、丙", 3);
Check(roster, "", 1);
Check(roster, null, 1);
Check(null, "甲", 1);
Check(new[] { "(空)" }, "(空)", 1);
Check(new[] { "A", "a" }, "A", 1, "A");
Check(new[] { "甲", "乙", " 甲 " }, "甲、乙", 2);
Check(new[] { "甲", "乙", "乙" }, "甲、乙", 2);

int scans = 0;
IEnumerable<string> OnePass()
{
    if (++scans > 1) throw new InvalidOperationException("Repeated enumeration");
    for (int i = 1; i <= 50; i++) yield return $"测试{i}";
}
Check(OnePass(), "测试50、测试1", 2, "测试50", "测试1");
if (scans != 1) throw new InvalidOperationException("Expected one roster scan");
Console.WriteLine($"PASS {checks} matcher checks");
