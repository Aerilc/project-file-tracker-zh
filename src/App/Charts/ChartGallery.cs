using System.Windows.Controls.Primitives;
using System.Windows.Documents;

namespace ProjectFileTracker.Desktop;

/// <summary>
/// Every chart of the kit with the mockups' sample numbers (docs/ui_plan.md, section 6), laid out like the Overview
/// mockups on one scrolling page, so that the Windows screen check can photograph them and put them next to the
/// mockups. Open it with <see cref="未完成"/>. The sample projects are made up.
/// </summary>
public sealed class ChartGallery : Window
{
    private static readonly DateTime Today = new(2026, 12, 20);
    private static readonly DateTime DayZero = new(2026, 9, 1); // day 0 of the sample schedule
    private readonly TextBlock _clicked;

    /// <summary>A sample project, as in the All projects mockup. Days count from 1 Sep 2026.</summary>
    private sealed record Sample(string Name, string Code, string Type, string Colour, int Start, int End, double Done,
        double Planned, int Open, int Overdue, string Week, string Next, string When, (int Day, string Name, MilestoneMark Mark)[] Milestones);

    private static readonly Sample[] Projects =
    {
        new("示例变电站升级", "SS", "工程", "Project1", 62, 143, 38, 46, 7, 1, "14 h 30", "设计审批", "今天",
            new[] { (88, "已收到输入", MilestoneMark.Reached), (110, "设计审批", MilestoneMark.DueSoon), (129, "图纸已发布", MilestoneMark.Coming), (143, "交接", MilestoneMark.Coming) }),
        new("泵站改造", "PS", "工程", "Project2", 13, 164, 72, 70, 4, 0, "9 h 15", "出厂测试", "8 Jan",
            new[] { (29, "启动", MilestoneMark.Reached), (73, "设计冻结", MilestoneMark.Reached), (129, "出厂测试", MilestoneMark.Coming), (164, "调试", MilestoneMark.Coming) }),
        new("电缆路由勘测", "CR", "勘测", "Project3", 34, 121, 91, 85, 2, 0, "5 h", "已发布报告", "23 Dec",
            new[] { (52, "路线走查", MilestoneMark.Reached), (87, "报告草稿", MilestoneMark.Reached), (113, "已发布报告", MilestoneMark.DueSoon) }),
        new("控制柜接线", "CP", "工程", "Project4", 90, 199, 15, 28, 12, 3, "3 h 30", "配电盘布局", "4 Jan",
            new[] { (101, "输入资料", MilestoneMark.Late), (125, "配电盘布局", MilestoneMark.Coming), (157, "接线图", MilestoneMark.Coming), (199, "交接", MilestoneMark.Coming) }),
        new("办公室照明研究", "OL", "研究", "Project5", 132, 178, 0, 0, 6, 0, "0 h", "启动", "11 Jan",
            new[] { (132, "启动", MilestoneMark.Coming), (178, "研究已发布", MilestoneMark.Coming) }),
    };

    public ChartGallery()
    {
        Title = "图表库";
        Width = 1400;
        Height = 940;
        Ui.Dress(this);
        _clicked = Label("点击标记：它将打开的内容会显示在此处。", 12, "Muted");

        var page = new StackPanel { Width = 1320, Margin = new Thickness(20, 16, 20, 24) };
        page.Children.Add(Header());
        page.Children.Add(Section("概览，单个项目"));
        page.Children.Add(Row(ProjectTiles()));
        page.Children.Add(Row(new[] { new GridLength(808), new GridLength(1, GridUnitType.Star) }, ProgressCard(), FoldersCard()));
        page.Children.Add(Row(new[] { new GridLength(548), new GridLength(1, GridUnitType.Star) }, TimeCard(), ExtrasCard()));
        page.Children.Add(Section("概览，全部项目"));
        page.Children.Add(Row(PortfolioTiles()));
        page.Children.Add(Row(Projects.Select(ProjectCard).ToArray()));
        page.Children.Add(Row(new[] { new GridLength(1, GridUnitType.Star) }, ScheduleCard()));
        page.Children.Add(Row(new[] { new GridLength(420), new GridLength(400), new GridLength(1, GridUnitType.Star) },
            WorkloadCard(), ActivityCard(), OpenEndedCard()));
        Content = new ScrollViewer
        {
            Content = page, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
    }

    /// <summary>Opens the gallery and returns it.</summary>
    public static ChartGallery Open()
    {
        var gallery = new ChartGallery();
        gallery.Show();
        return gallery;
    }

    private void Clicked(string what) => _clicked.Text = "已点击：" + what;

    // ---- one project ----

    private UIElement[] ProjectTiles()
    {
        double[] actual = { 0, 4, 9, 15, 22, 30, 38 };
        double[] planned = { 0, 6, 12, 19, 27, 36, 46, 56, 67, 78, 90, 100 };
        var start = new DateTime(2026, 11, 2);

        var weeks = new List<DotColumn>();
        for (var i = 0; i < planned.Length; i++)
        {
            var pr = (int)Math.Round(planned[i] / 100 * 9);
            var week = start.AddDays(7 * i);
            var tip = "当周： " + ChartText.Day(week);
            if (i < actual.Length)
            {
                var ar = (int)Math.Round(actual[i] / 100 * 9);
                var segments = i == actual.Length - 1
                    ? new[] { new DotSegment(ar, "Now"), new DotSegment(Math.Max(pr - ar, 0), "Accent") }
                    : new[] { new DotSegment(ar, "Ink") };
                weeks.Add(new DotColumn(segments, Tip: tip, TipDetail: $"已标记完成 {actual[i]:0}%\n计划 {planned[i]:0}%", Tag: week));
            }
            else weeks.Add(new DotColumn(new[] { new DotSegment(pr, "DotMid") }, Tip: tip, TipDetail: $"计划 {planned[i]:0}%", Tag: week));
        }
        var progress = new DotColumns { Columns = weeks, Rows = 9, Caption = "每周进度" };
        progress.ColumnClicked += c => Clicked("所在周 " + ChartText.Day((DateTime)c.Tag!));

        var tasks = new TaskBlocks { Tasks = SampleTasks(), Caption = "任务" };
        tasks.TaskClicked += id => Clicked($"任务 {id}");

        var track = new MilestoneTrack
        {
            Milestones = SingleMilestones(), Today = Today, From = new DateTime(2026, 11, 19), To = new DateTime(2027, 1, 22),
            Caption = "里程碑"
        };
        track.MilestoneClicked += id => Clicked($"里程碑 {id}");

        double[] days = { 3.0, 2.5, 4.0, 3.5, 1.5, 0, 0 };
        var monday = new DateTime(2026, 12, 14);
        var dayColumns = days.Select((d, i) => new DotColumn(
            d > 0 ? new[] { new DotSegment((int)Math.Round(d * 2), i < 6 ? "Ink" : "Now") } : Array.Empty<DotSegment>(),
            "一二三四五六日"[i].ToString(), i == 6, ChartText.WeekDay(monday.AddDays(i)), d > 0 ? ChartText.Hours(d) : "未记录时间", monday.AddDays(i))).ToList();
        var time = new DotColumns { Columns = dayColumns, Rows = 9, Caption = "每天小时数，每点半小时" };
        time.ColumnClicked += c => Clicked("day " + ChartText.WeekDay((DateTime)c.Tag!));

        int[] mails = { 2, 3, 5, 4, 3, 2, 4 };
        var mailColumns = Enumerable.Range(0, 12).Select(i => i < mails.Length
            ? new DotColumn(new[] { new DotSegment(mails[i], i < 6 ? "Ink" : "Now") }, Tip: "当周： " + ChartText.Day(start.AddDays(7 * i)),
                TipDetail: $"{mails[i]} 封邮件")
            : new DotColumn(Array.Empty<DotSegment>())).ToList();
        var mailDots = new DotColumns { Columns = mailColumns, Rows = 9, Caption = "每周邮件数" };

        return new[]
        {
            Tile("进度", "相对计划", "38%", progress, "已计划 46%", "落后 8%", "AccentDark"),
            Tile("任务", "未完成", "7", tasks, "6 项已完成 · 1 项已取消", "1 项逾期", "AccentDark"),
            Tile("下一个里程碑", "设计审批", "4/6", track, "已完成任务", "今天到期", "WarnInk"),
            Tile("本周用时", "12月14日周一 – 12月20日周日", "14:30", time, "共 40 小时工作时间", "36%"),
            Tile("邮件", "已收到和已发送", "23", mailDots, "最新 12月18日", "3 项需要填写详情", "WarnInk"),
        };
    }

    private static List<TaskBlock> SampleTasks()
    {
        var list = new List<TaskBlock>();
        long id = 1;
        foreach (var t in new[] { "收集输入资料", "订购电缆盘", "现场考察", "加载清单", "电缆选型计算", "保护定值草案" })
            list.Add(new TaskBlock(id++, t, TaskBlockState.Done));
        list.Add(new TaskBlock(id++, "更新电缆表", TaskBlockState.Overdue, "逾期 18 天"));
        list.Add(new TaskBlock(id++, "检查接地计算", TaskBlockState.Open, "明天到期"));
        foreach (var t in new[] { "单线图", "配电盘表", "电缆路由图", "照明布置", "与客户评审" })
            list.Add(new TaskBlock(id++, t, TaskBlockState.Open));
        list.Add(new TaskBlock(id, "旧勘测请求", TaskBlockState.Cancelled));
        return list;
    }

    private static ChartMilestone[] SingleMilestones() => new[]
    {
        new ChartMilestone(1, "已收到输入", new DateTime(2026, 11, 28), MilestoneMark.Reached, "输入资料"),
        new ChartMilestone(2, "设计审批", new DateTime(2026, 12, 20), MilestoneMark.DueSoon),
        new ChartMilestone(3, "图纸已发布", new DateTime(2027, 1, 6), MilestoneMark.Coming, "图纸"),
        new ChartMilestone(4, "交接", new DateTime(2027, 1, 22), MilestoneMark.Coming),
    };

    private UIElement ProgressCard()
    {
        double?[] actual = { 0, 4, 9, 15, 22, 30, 38 };
        double[] planned = { 0, 6, 12, 19, 27, 36, 46, 56, 67, 78, 90, 100 };
        var start = new DateTime(2026, 11, 2);
        var chart = new ProgressChart
        {
            Weeks = planned.Select((p, i) => new ProgressWeek(start.AddDays(7 * i), p, i < actual.Length ? actual[i] : null)).ToList(),
            Milestones = SingleMilestones(), Today = Today, Caption = "与计划对比的进度"
        };
        chart.WeekClicked += d => Clicked("所在周 " + ChartText.Day(d));
        chart.MilestoneClicked += id => Clicked($"里程碑 {id}");
        var legend = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        legend.Children.Add(LegendLine("Accent", false));
        legend.Children.Add(Label("已完成", 12, "Muted"));
        legend.Children.Add(LegendLine("Muted", true));
        legend.Children.Add(Label("已计划", 12, "Muted"));
        return Panel("与计划对比的进度", legend, null, chart, new Thickness(8, 8, 14, 14));
    }

    private UIElement FoldersCard()
    {
        var grid = new UniformGrid { Columns = 3, Margin = new Thickness(16, 14, 16, 16) };
        var folders = new[] { ("01 输入资料", "12 个文件"), ("02 计算", "8 个文件"), ("03 图纸", "24 个文件"), ("04 邮件", "23 封邮件"), ("05 报告", "5 个文件"), ("06 交接", "空") };
        for (var i = 0; i < folders.Length; i++)
        {
            var (name, count) = folders[i];
            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            stack.Children.Add(new FolderIcon { HasFiles = count != "空", HorizontalAlignment = HorizontalAlignment.Center });
            var n = Label(name, 13, "Ink", 500);
            n.Margin = new Thickness(0, 8, 0, 0);
            n.HorizontalAlignment = HorizontalAlignment.Center;
            var c = Label(count, 11, "Faint", mono: true);
            c.HorizontalAlignment = HorizontalAlignment.Center;
            stack.Children.Add(n);
            stack.Children.Add(c);
            grid.Children.Add(new SquircleBorder
            {
                Child = stack, Padding = new Thickness(4, 10, 4, 10), Margin = new Thickness(3, 2, 3, 2), CornerRadius = new CornerRadius(20),
                Background = i == 0 ? Ui.Colour("Sunk") : null, BorderBrush = i == 0 ? Ui.Colour("LineSoft") : null, BorderThickness = i == 0 ? 1 : 0
            });
        }
        return Panel("文件夹", null, "在地图上打开", grid, new Thickness(0));
    }

    private UIElement TimeCard()
    {
        double[] hours = { 0, 0, 1, 2, 0, 0, 0, 3, 2.5, 0, 1, 4, 0, 0, 2, 0, 3.5, 1, 2, 0, 0, 3.0, 2.5, 4.0, 3.5, 1.5, 0, 0 };
        var first = new DateTime(2026, 11, 23);
        var bars = new DayBars
        {
            Days = hours.Select((h, i) => new DayHours(first.AddDays(i), h)).ToList(), Today = Today, Width = 500,
            HorizontalAlignment = HorizontalAlignment.Left, Caption = "每日工时"
        };
        bars.DayClicked += d => Clicked("day " + ChartText.WeekDay(d));
        var body = new StackPanel();
        var big = new TextBlock { Margin = new Thickness(22, 6, 22, 0), FontFamily = Ui.Font("UiFont") };
        big.Inlines.Add(new Run("14 小时 30 分钟") { FontSize = 30, FontWeight = FontWeight.FromOpenTypeWeight(650), Foreground = Ui.Colour("Ink") });
        big.Inlines.Add(new Run("  本周 · 40 小时的 36%") { FontSize = 16, FontWeight = FontWeights.Medium, Foreground = Ui.Colour("Muted") });
        body.Children.Add(big);
        body.Children.Add(new Grid { Margin = new Thickness(10, 10, 14, 4), Children = { bars } });
        body.Children.Add(TaskRow("更新电缆表", 62, "6 小时 15 分钟"));
        body.Children.Add(TaskRow("检查接地计算", 41, "4 小时 05 分钟"));
        return Panel("花费时间", null, null, body, new Thickness(0));
    }

    private UIElement TaskRow(string name, double share, string hours)
    {
        var row = new DockPanel { Margin = new Thickness(22, 10, 22, 10) };
        var time = Label(hours, 12, "Ink", mono: true);
        time.Width = 78;
        time.TextAlignment = TextAlignment.Right;
        DockPanel.SetDock(time, Dock.Right);
        var bar = new BulletBar { Done = share, FillKey = "Accent", Width = 90, VerticalAlignment = VerticalAlignment.Center, TipTitle = name, TipDetail = $"{hours}，占时间的 {share:0}%" };
        bar.Clicked += () => Clicked("任务 " + name);
        DockPanel.SetDock(bar, Dock.Right);
        row.Children.Add(time);
        row.Children.Add(bar);
        row.Children.Add(Label(name, 13.5, "Ink"));
        return new Border { BorderBrush = Ui.Colour("LineSoft"), BorderThickness = new Thickness(0, 1, 0, 0), Child = row };
    }

    private UIElement ExtrasCard()
    {
        var body = new StackPanel { Margin = new Thickness(22, 14, 22, 18) };
        body.Children.Add(Label("点阵图", 12, "Faint"));
        var figures = new WrapPanel { Margin = new Thickness(0, 8, 0, 14) };
        foreach (var text in new[] { "\u22128%", "+6%", "3h", "12d", "45m", "0:42" })
            figures.Children.Add(new DotFigure { Text = text, Margin = new Thickness(0, 0, 18, 8) });
        figures.Children.Add(new DotFigure { Text = "18d", LitKey = "Accent", Margin = new Thickness(0, 0, 18, 8) });
        body.Children.Add(figures);
        body.Children.Add(Label("子弹图条", 12, "Faint"));
        foreach (var (name, done, planned) in new[] { ("示例变电站升级", 38.0, 46.0), ("泵站改造", 72.0, 70.0), ("电缆路由勘测", 91.0, 85.0) })
        {
            var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            var bar = new BulletBar { Done = done, Planned = planned, Width = 160, VerticalAlignment = VerticalAlignment.Center, TipTitle = name };
            bar.Clicked += () => Clicked("项目 " + name);
            DockPanel.SetDock(bar, Dock.Right);
            row.Children.Add(bar);
            row.Children.Add(Label(name, 13, "Ink"));
            body.Children.Add(row);
        }
        var bigBar = new BulletBar { Done = 15, Planned = 28, BarHeight = 8, Margin = new Thickness(0, 14, 0, 0), TipTitle = "控制柜接线" };
        body.Children.Add(bigBar);
        return Panel("工具包更多内容", null, null, body, new Thickness(0));
    }

    // ---- all projects ----

    private UIElement[] PortfolioTiles()
    {
        var codes = Projects.Select(p => p.Code).ToList();
        var progress = new DotColumns
        {
            Rows = 10, DotsPerColumn = 3, DotRadius = 2.7, Caption = "各项目进度",
            Columns = Projects.Select(p =>
            {
                var a = (int)Math.Round(p.Done / 100 * 10);
                var pl = (int)Math.Round(p.Planned / 100 * 10);
                var segments = pl > a ? new[] { new DotSegment(a, "Ink"), new DotSegment(pl - a, "Accent") } : new[] { new DotSegment(a, "Ink") };
                return new DotColumn(segments, p.Code, Tip: $"{p.Code} · {p.Name}", TipDetail: $"已完成 {p.Done:0}%，计划 {p.Planned:0}%", Tag: p.Code);
            }).ToList()
        };
        progress.ColumnClicked += c => Clicked("项目 " + c.Tag);
        var tasks = new DotColumns
        {
            Rows = 10, DotsPerColumn = 3, DotRadius = 2.7, Caption = "每个项目的未完成任务",
            Columns = Projects.Select(p => new DotColumn(new[] { new DotSegment(p.Open - p.Overdue, "DotMid"), new DotSegment(p.Overdue, "Accent") },
                p.Code, Tip: $"{p.Code} · {p.Name}", TipDetail: p.Overdue > 0 ? $"{p.Open} 项未完成，{p.Overdue} 项逾期" : $"{p.Open} 个未完成")).ToList()
        };

        var track = new MilestoneTrack
        {
            Today = Today, From = Today, To = Today.AddDays(28), Labels = TrackLabels.Dates, Caption = "未来 4 周内的里程碑",
            Milestones = new[]
            {
                new ChartMilestone(11, "SS · 设计审批", new DateTime(2026, 12, 20), MilestoneMark.DueSoon),
                new ChartMilestone(12, "CR · 已发布报告", new DateTime(2026, 12, 23), MilestoneMark.DueSoon),
                new ChartMilestone(13, "CP · 配电盘布局", new DateTime(2027, 1, 4), MilestoneMark.Coming),
                new ChartMilestone(14, "PS · 出厂测试", new DateTime(2027, 1, 8), MilestoneMark.Coming),
                new ChartMilestone(15, "OL · 项目启动", new DateTime(2027, 1, 11), MilestoneMark.Coming),
                new ChartMilestone(16, "CP · 接线图", new DateTime(2027, 1, 17), MilestoneMark.Coming),
            }
        };
        track.MilestoneClicked += id => Clicked($"里程碑 {id}");

        var perDay = new (string Key, double[] Hours)[]
        {
            ("Project1", new[] { 3, 2.5, 4, 3.5, 1.5, 0, 0 }), ("Project2", new[] { 2, 3, 1.5, 1.75, 1, 0, 0 }),
            ("Project3", new[] { 1, 1, 1.5, 1, .5, 0, 0 }), ("Project4", new[] { 0, 1, 1, 1.5, 0, 0, 0 }),
        };
        var monday = new DateTime(2026, 12, 14);
        var time = new DotColumns
        {
            Rows = 10, Caption = "按项目统计的每天小时数，每点一小时",
            Columns = Enumerable.Range(0, 7).Select(d => new DotColumn(
                perDay.Select(p => new DotSegment((int)Math.Round(p.Hours[d]), p.Key)).ToList(), "一二三四五六日"[d].ToString(), d == 6,
                ChartText.WeekDay(monday.AddDays(d)), ChartText.Hours(perDay.Sum(p => p.Hours[d])))).ToList()
        };

        int[] mails = { 4, 6, 5, 7, 8, 6, 9, 7, 5, 4, 3 };
        var mailDots = new DotColumns
        {
            Rows = 10, Caption = "每周邮件数（所有项目）",
            Columns = mails.Select((m, i) => new DotColumn(new[] { new DotSegment(m, i < 10 ? "Ink" : "Now") },
                Tip: "当周： " + ChartText.Day(new DateTime(2026, 10, 5).AddDays(7 * i)), TipDetail: $"{m} 封邮件"))
                .Append(new DotColumn(Array.Empty<DotSegment>())).ToList()
        };

        return new[]
        {
            Tile("进度", "各项目与计划对比", "5", progress, "1 项提前", "2 项落后于计划", "AccentDark", 100),
            Tile("未完成任务", "所有项目", "31", tasks, "本周到期 9 项", "4 项逾期", "AccentDark", 100),
            Tile("里程碑", "未来4周", "6", track, "1 项未达成", "1 项今天到期", "WarnInk", 100),
            Tile("本周用时", "12月14日周一 – 12月20日周日", "32:15", time, "共 40 小时工作时间", "81%", "Ink", 100),
            Tile("邮件", "所有项目", "64", mailDots, "最新为12月19日", "8 项需补充详情", "WarnInk", 100),
        };
    }

    private UIElement ProjectCard(Sample p)
    {
        var body = new StackPanel();
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        head.Children.Add(new SquircleBorder
        {
            Width = 10, Height = 10, CornerRadius = new CornerRadius(3.6), Background = Ui.Colour(p.Colour), Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        head.Children.Add(Label(p.Name, 13.5, "Ink", 600));
        body.Children.Add(head);
        var type = Label($"{p.Type} · {p.Code}", 11, "Faint", mono: true);
        type.Margin = new Thickness(18, 2, 0, 0);
        body.Children.Add(type);

        var (state, tone) = ChartText.PlanState(p.Done, p.Planned);
        var figure = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false };
        var chip = Chip(state, tone);
        DockPanel.SetDock(chip, Dock.Right);
        figure.Children.Add(chip);
        var big = new TextBlock { FontFamily = Ui.Font("UiFont"), VerticalAlignment = VerticalAlignment.Center };
        big.Inlines.Add(new Run(p.Done.ToString("0", ChartText.Words)) { FontSize = 30, FontWeight = FontWeight.FromOpenTypeWeight(650), Foreground = Ui.Colour("Ink") });
        big.Inlines.Add(new Run("%") { FontSize = 16, FontWeight = FontWeights.Medium, Foreground = Ui.Colour("Muted") });
        figure.Children.Add(big);
        body.Children.Add(figure);

        var span = p.End - p.Start;
        var now = Math.Clamp(110, p.Start, p.End);
        var spark = new Sparkline
        {
            Start = DayZero.AddDays(p.Start), End = DayZero.AddDays(p.End), Today = Today, Behind = tone == PlanTone.Behind, PlannedToday = p.Planned,
            Planned = Enumerable.Range(0, 21).Select(k =>
            {
                var t = k / 20.0;
                return new PlanPoint(DayZero.AddDays(p.Start + span * t), 100 * (3 * t * t - 2 * t * t * t));
            }).ToList(),
            Done = Enumerable.Range(0, 9).Select(k =>
            {
                var f = k / 8.0;
                return new PlanPoint(DayZero.AddDays(p.Start + (now - p.Start) * f), p.Done * Math.Pow(f, 1.4));
            }).ToList(),
            Margin = new Thickness(0, 10, 0, 6), Caption = p.Name
        };
        spark.Clicked += () => Clicked("项目 " + p.Name);
        body.Children.Add(spark);
        body.Children.Add(Fact("未完成任务", p.Overdue > 0 ? $"{p.Open} · {p.Overdue} 项逾期" : p.Open.ToString(ChartText.Words), p.Overdue > 0 ? "AccentDark" : "Ink"));
        body.Children.Add(Fact("本周", p.Week, "Ink", mono: true));
        body.Children.Add(Fact("下一项", $"{p.Next} · {p.When}", p.When is "今天" or "23 Dec" ? "WarnInk" : "Ink"));
        return Card(body, new Thickness(18, 16, 18, 14));
    }

    private UIElement ScheduleCard()
    {
        var chart = new ScheduleChart
        {
            Today = Today, From = DayZero, To = new DateTime(2027, 4, 1), Caption = "计划",
            Rows = Projects.Select((p, i) => new ScheduleRow(i + 1, p.Name, p.Type, p.Colour, DayZero.AddDays(p.Start), DayZero.AddDays(p.End),
                p.Done, p.Planned, p.Milestones.Select((m, k) => new ChartMilestone(100 * (i + 1) + k, m.Name, DayZero.AddDays(m.Day), m.Mark)).ToList())).ToList()
        };
        chart.ProjectClicked += id => Clicked($"项目 {id}");
        chart.MilestoneClicked += id => Clicked($"里程碑 {id}");
        var legend = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        foreach (var (key, word) in new[] { ("Ink", "已达成"), ("Soon", "即将到期"), ("Accent", "Late"), ("", "即将到来") })
        {
            legend.Children.Add(new SquircleBorder
            {
                Width = 9, Height = 9, CornerRadius = new CornerRadius(3.4), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center,
                Background = key.Length > 0 ? Ui.Colour(key) : Ui.Colour("Surface"),
                BorderBrush = key.Length > 0 ? null : Ui.Colour("Faint"), BorderThickness = key.Length > 0 ? 0 : 1.5
            });
            var l = Label(word, 12, "Muted");
            l.Margin = new Thickness(0, 0, 14, 0);
            legend.Children.Add(l);
        }
        return Panel("计划", legend, null, chart, new Thickness(22, 14, 22, 16));
    }

    private UIElement WorkloadCard()
    {
        var weeks = new[] { "26 Oct", "2 Nov", "9 Nov", "16 Nov", "23 Nov", "30 Nov", "7 Dec", "14 Dec" };
        var hours = new (Sample P, double[] Hours)[]
        {
            (Projects[0], new[] { 0, 6, 9, 11, 10, 12, 13, 14.5 }), (Projects[1], new[] { 18, 14, 12, 10, 12, 9, 10, 9.25 }),
            (Projects[2], new[] { 14, 12, 10, 9, 8, 9, 7, 5.0 }), (Projects[3], new[] { 0, 0, 0, 0, 0, 4, 5, 3.5 }),
        };
        var first = new DateTime(2026, 10, 26);
        var chart = new WeekStacks
        {
            WorkingHours = 40, Today = Today, Caption = "工作量",
            Weeks = weeks.Select((_, i) => new WeekStack(first.AddDays(7 * i),
                hours.Select((h, k) => new StackPart($"{h.P.Code} · {h.P.Name}", h.P.Colour, h.Hours[i], k + 1)).ToList())).ToList()
        };
        chart.WeekClicked += d => Clicked("所在周 " + ChartText.Day(d));
        var legend = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        foreach (var p in Projects.Take(4))
        {
            legend.Children.Add(new SquircleBorder
            {
                Width = 9, Height = 9, CornerRadius = new CornerRadius(3.4), Background = Ui.Colour(p.Colour), Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            var l = Label(p.Code, 12, "Muted");
            l.Margin = new Thickness(0, 0, 14, 0);
            legend.Children.Add(l);
        }
        return Panel("工作量", legend, null, chart, new Thickness(10, 10, 14, 12));
    }

    private UIElement ActivityCard()
    {
        var heat = new[]
        {
            new double[] { 0, 0, 0, 0, 0, 6, 9, 11, 10, 12, 13, 14.5 },
            new double[] { 12, 16, 18, 15, 18, 14, 12, 10, 12, 9, 10, 9.25 },
            new double[] { 0, 0, 0, 8, 14, 12, 10, 9, 8, 9, 7, 5 },
            new double[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 4, 5, 3.5 },
            new double[12],
        };
        var first = new DateTime(2026, 9, 28);
        var chart = new ActivityMatrix
        {
            Weeks = Enumerable.Range(0, 12).Select(i => first.AddDays(7 * i)).ToList(), FullHours = 18, Caption = "每周记录的小时数",
            Rows = Projects.Select((p, i) => new ActivityRow(i + 1, p.Code, p.Name, p.Colour, heat[i])).ToList(),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        chart.CellClicked += (id, week) => Clicked($"项目 {id}，{ChartText.Day(week)} 那一周");
        return Panel("活动", null, "每周记录的小时数", chart, new Thickness(22, 16, 22, 14));
    }

    private UIElement OpenEndedCard()
    {
        var chart = new ScheduleChart
        {
            Today = Today, From = new DateTime(2026, 10, 1), To = new DateTime(2027, 3, 1), LeftWidth = 150, RightWidth = 80, Caption = "无结束日期的项目",
            Rows = new[]
            {
                new ScheduleRow(21, "现场勘测", "勘测", "Project3", new DateTime(2026, 11, 2), null, 20, 0, Array.Empty<ChartMilestone>()),
                new ScheduleRow(22, "接地研究", "研究", "Project4", new DateTime(2026, 10, 12), new DateTime(2027, 1, 29), 52, 49,
                    new[] { new ChartMilestone(23, "已发布报告", new DateTime(2027, 1, 29), MilestoneMark.Coming) }),
            }
        };
        chart.ProjectClicked += id => Clicked($"项目 {id}");
        return Panel("无结束日期", null, "边缘渐隐", chart, new Thickness(22, 14, 22, 16));
    }

    // ---- parts ----

    private UIElement Header()
    {
        var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var theme = Ui.Button("浅色或深色", () => Themes.Choose(Themes.Dark ? ThemeChoice.Light : ThemeChoice.Dark));
        theme.Margin = new Thickness(0);
        DockPanel.SetDock(theme, Dock.Right);
        bar.Children.Add(theme);
        var title = Label("图表库", 20, "Ink", 600);
        title.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(title, Dock.Left);
        bar.Children.Add(title);
        _clicked.Margin = new Thickness(16, 0, 16, 0);
        _clicked.VerticalAlignment = VerticalAlignment.Center;
        bar.Children.Add(_clicked);
        return bar;
    }

    private static TextBlock Section(string text)
    {
        var t = Label(text, 11.5, "Faint", mono: true);
        t.Margin = new Thickness(4, 6, 0, 8);
        return t;
    }

    private static TextBlock Label(string text, double size, string key, int weight = 400, bool mono = false) => new()
    {
        Text = text, FontSize = size, Foreground = Ui.Colour(key), FontWeight = FontWeight.FromOpenTypeWeight(weight),
        FontFamily = Ui.Font(mono ? "MonoFont" : "UiFont"), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
    };

    private static SquircleBorder Card(UIElement child, Thickness padding) => new()
    {
        Background = Ui.Colour("Surface"), BorderBrush = Ui.Colour("LineSoft"), BorderThickness = 1, CornerRadius = new CornerRadius(22),
        Padding = padding, Child = child
    };

    /// <summary>A card with a title row (title, an optional legend, an optional note on the right) over its content.</summary>
    private static UIElement Panel(string title, UIElement? legend, string? note, UIElement content, Thickness contentMargin)
    {
        var head = new DockPanel { Margin = new Thickness(22, 18, 22, 0), LastChildFill = false };
        if (note is not null)
        {
            var n = Label(note, 12, "Faint");
            DockPanel.SetDock(n, Dock.Right);
            head.Children.Add(n);
        }
        var t = Label(title, 15, "Ink", 600);
        DockPanel.SetDock(t, Dock.Left);
        head.Children.Add(t);
        if (legend is not null)
        {
            DockPanel.SetDock(legend, Dock.Left);
            head.Children.Add(legend);
        }
        var stack = new StackPanel();
        stack.Children.Add(head);
        if (content is FrameworkElement fe) fe.Margin = contentMargin;
        stack.Children.Add(content);
        return Card(stack, new Thickness(0, 0, 0, 0));
    }

    private static UIElement Tile(string title, string sub, string figure, FrameworkElement chart, string footLeft, string footRight,
        string footKey = "Ink", double chartHeight = 92)
    {
        var stack = new StackPanel();
        stack.Children.Add(Label(title, 14, "Ink", 600));
        var s = Label(sub, 12, "Faint");
        s.Margin = new Thickness(0, 1, 0, 0);
        stack.Children.Add(s);
        var dots = new DotFigure { Text = figure, Caption = title, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom };
        stack.Children.Add(new Grid { Height = 58, Margin = new Thickness(0, 16, 0, 0), Children = { dots } });
        chart.VerticalAlignment = VerticalAlignment.Bottom;
        stack.Children.Add(new Grid { Height = chartHeight, Margin = new Thickness(0, 14, 0, 0), Children = { chart } });
        var foot = new DockPanel { Margin = new Thickness(0, 14, 0, 0) };
        var right = Label(footRight, 12, footKey, 600);
        DockPanel.SetDock(right, Dock.Right);
        foot.Children.Add(right);
        foot.Children.Add(Label(footLeft, 12, "Muted"));
        stack.Children.Add(foot);
        return Card(stack, new Thickness(20, 18, 20, 16));
    }

    private static UIElement Fact(string name, string value, string key, bool mono = false)
    {
        var row = new DockPanel { Margin = new Thickness(0, 5, 0, 5) };
        var v = Label(value, 12, key, 500, mono);
        DockPanel.SetDock(v, Dock.Right);
        row.Children.Add(v);
        row.Children.Add(Label(name, 12, "Muted"));
        return new Border { BorderBrush = Ui.Colour("LineSoft"), BorderThickness = new Thickness(0, 1, 0, 0), Child = row };
    }

    private static UIElement Chip(string text, PlanTone tone)
    {
        var dot = new SquircleBorder
        {
            Width = 7, Height = 7, CornerRadius = new CornerRadius(2.6), Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center,
            Background = Ui.Colour(tone switch { PlanTone.Behind => "Accent", PlanTone.Ahead => "Ok", _ => "Faint" })
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(dot);
        row.Children.Add(Label(text, 12, ChartText.ToneInk(tone), 500));
        return new SquircleBorder
        {
            Capsule = true, Height = 26, Padding = new Thickness(9, 0, 11, 0), BorderThickness = 1, BorderBrush = Ui.Colour("Line"),
            VerticalAlignment = VerticalAlignment.Center, Child = row
        };
    }

    private static UIElement LegendLine(string key, bool dashed) => new System.Windows.Shapes.Line
    {
        X1 = 0, X2 = 16, Y1 = 0, Y2 = 0, Stroke = Ui.Colour(key), StrokeThickness = 2, Margin = new Thickness(0, 0, 6, 0),
        StrokeDashArray = dashed ? new DoubleCollection { 2, 1.5 } : null, VerticalAlignment = VerticalAlignment.Center
    };

    private static Grid Row(params UIElement[] items) => Row(items.Select(_ => new GridLength(1, GridUnitType.Star)).ToArray(), items);

    private static Grid Row(GridLength[] widths, params UIElement[] items)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        for (var i = 0; i < items.Length; i++)
        {
            if (i > 0) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = i < widths.Length ? widths[i] : new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(items[i], grid.ColumnDefinitions.Count - 1);
            grid.Children.Add(items[i]);
        }
        return grid;
    }
}
