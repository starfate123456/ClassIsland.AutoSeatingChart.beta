using System;
using System.Collections.Generic;

namespace AutoSeatingChart.Seating;

/// <summary>
/// 按点名器显示格式核对单人、双人结果。只保留本次抽中的名字，不缓存班级名单。
/// 座位表仍需在自己的当前座次中检查这几个人是否各自唯一。
/// </summary>
internal static class RollCallMatcher
{
    internal static bool TryMatch(IEnumerable<string>? roster, string? result,
        int count, out string[] picked)
    {
        picked = Array.Empty<string>();
        if (roster is null || string.IsNullOrWhiteSpace(result) || count is not (1 or 2))
            return false;

        // 最多拆出三项。若出现第三项，整次结果均无效。
        var names = result.Split('、', 3, StringSplitOptions.TrimEntries);
        if (names.Length != count) return false;
        foreach (var name in names)
            if (name.Length == 0 || name[0] == '(') return false;
        if (count == 2 && names[0] == names[1]) return false;

        // 不要对每名入选学生重复枚举 Names。即使两人都找到了，
        // 也要检查名单余下的部分，以免遗漏同名学生。
        bool first = false, second = false;
        foreach (var row in roster)
        {
            var name = row?.Trim();
            if (name == names[0])
            {
                if (first) return false;
                first = true;
            }
            else if (count == 2 && name == names[1])
            {
                if (second) return false;
                second = true;
            }
        }
        if (!first || (count == 2 && !second)) return false;

        picked = names;
        return true;
    }
}
