using System.Collections.Generic;
using ClassIsland.Core.Abstractions.Controls;
using ClassIsland.Core.Attributes;

namespace AutoSeatingChart.Components;

/// <summary>
/// 一个座位格子。M1 只是骨架，座位内容全部是写死的占位数据。
/// </summary>
public class SeatCell
{
    public int Row { get; init; }
    public int Col { get; init; }
    public string Name { get; init; } = "";
}

/// <summary>
/// 座位表组件。M1 骨架：固定 5 行 8 列，显示占位姓名。
/// </summary>
[ComponentInfo("3C1F5A72-9E42-4B6D-8A17-5D2B0C9E4F61", "座位表", "", "在大屏上显示班级座位表。")]
public partial class SeatingChartComponent : ComponentBase
{
    private const int Rows = 5;
    private const int Cols = 8;

    public List<SeatCell> Seats { get; } = BuildPlaceholder();

    public SeatingChartComponent()
    {
        InitializeComponent();
        // 不能用 $parent[local:SeatingChartComponent] 这类带类型的绑定：
        // 插件由 PluginLoadContext 单独加载，Avalonia 运行时的 XamlTypeResolver
        // 会用 Assembly.Load("AutoSeatingChart") 去找类型，而该程序集不在默认加载上下文中，
        // 结果是 FileNotFoundException 并导致整个组件构造失败。直接在代码里赋值最稳。
        SeatGrid.ItemsSource = Seats;
    }

    private static List<SeatCell> BuildPlaceholder()
    {
        var seats = new List<SeatCell>();
        for (var r = 0; r < Rows; r++)
        {
            for (var c = 0; c < Cols; c++)
            {
                seats.Add(new SeatCell
                {
                    Row = r,
                    Col = c,
                    Name = $"学生{r * Cols + c + 1:00}"
                });
            }
        }

        return seats;
    }
}
