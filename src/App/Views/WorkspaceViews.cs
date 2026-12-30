using System.Windows.Input;

namespace ProjectFileTracker.Desktop;

/// <summary>工作台首页：问候、农历、假期倒计时、统计、待办、项目卡、整月日历、收集箱、便笺。</summary>
public sealed class WorkbenchView : Grid, IProjectView, IAllProjects
{
    private readonly Session _session;
    private readonly StackPanel _root = new() { Margin = new Thickness(14) };
    private Project? _project;
    private DateOnly _month = new(DateTime.Today.Year, DateTime.Today.Month, 1);

    public WorkbenchView(Session session)
    {
        _session = session;
        Children.Add(Ui.ClearCorner(new ScrollViewer
        {
            Content = _root, Focusable = false,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        }));
    }

    public void Reload(Project project) { _project = project; Build(); }
    public void ReloadAll() { _project = null; Build(); }

    private void Build()
    {
        _root.Children.Clear();
        var t = _session.Tracker;
        var today = DateOnly.FromDateTime(DateTime.Today);
        var hour = DateTime.Now.Hour;
        var greet = hour < 6 ? "夜深了" : hour < 9 ? "早上好" : hour < 12 ? "上午好" : hour < 14 ? "中午好" : hour < 18 ? "下午好" : "晚上好";
        var (holiday, days) = Lunar.NextHoliday(today);
        var head = new StackPanel();
        head.Children.Add(Ui.Text($"{greet}，老大", true, 26));
        var fest = Lunar.Festival(today);
        var term = Lunar.SolarTerm(today);
        head.Children.Add(Ui.Muted(
            $"{today:yyyy年M月d日} 星期{"日一二三四五六"[(int)today.DayOfWeek]} · 农历{Lunar.Text(today)}" +
            (fest.Length > 0 ? " · " + fest : "") + (term.Length > 0 ? " · " + term : "") +
            (holiday.Length > 0 ? $" · 距{holiday}还有 {days} 天" : ""), 13));
        _root.Children.Add(head);

        var all = t.Summaries.All(today);
        var done = all.DoneTasks;
        var total = done + all.OpenTasks;
        var rate = total == 0 ? 100 : (int)Math.Round(100.0 * done / total);
        var stats = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        stats.Children.Add(Stat("项目", all.Projects.Count.ToString()));
        stats.Children.Add(Stat("未完成任务", all.OpenTasks.ToString()));
        stats.Children.Add(Stat("逾期", all.OverdueTasks.ToString()));
        stats.Children.Add(Stat("本周到期", all.DueThisWeek.ToString()));
        stats.Children.Add(Stat("任务完成率", rate + "%"));
        _root.Children.Add(stats);

        var columns = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var left = new StackPanel();
        var right = new StackPanel();
        Grid.SetColumn(right, 2);
        columns.Children.Add(left);
        columns.Children.Add(right);
        _root.Children.Add(columns);

        // 左：项目信息 + 待办 + 项目卡
        if (_project is { } p)
        {
            var info = new StackPanel();
            info.Children.Add(Ui.Text(p.Name, true, 16));
            info.Children.Add(Ui.Muted($"{p.ProjectType} · {p.RootPath}", 12));
            if (p.Description.Length > 0) info.Children.Add(Ui.Muted(p.Description, 12));
            var s = t.Summaries.Summary(p.Id, today);
            info.Children.Add(Ui.Muted($"进度 {s.Progress.Percent:0}% · 文件 {s.Files} · 邮件 {s.Mails} · 未完成任务 {s.OpenTasks}", 12));
            left.Children.Add(Card(Ui.Panel("项目信息", null, info)));
        }
        var tasks = (_project is { } one ? t.Tasks.List(one.Id) : t.Tasks.All())
            .Where(x => x.IsOpen)
            .OrderBy(x => x.DueDate ?? DateOnly.MaxValue).ThenByDescending(x => x.Important).Take(12).ToList();
        var todo = new StackPanel();
        if (tasks.Count == 0) todo.Children.Add(Ui.Muted("没有未完成任务。"));
        foreach (var task in tasks)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var doneBtn = Ui.Button("完成", () => { t.Tasks.SetStatus(task.Id, WorkStatus.Done); _session.Refresh(); }, "Quiet");
            doneBtn.Margin = new Thickness(8, 0, 0, 0);
            Ui.Dock(row, doneBtn, Dock.Right);
            var when = task.DueDate is { } d ? $"（{TaskService.When(task, today)}）" : "";
            row.Children.Add(Ui.Text((task.Important ? "★ " : "") + task.Title + when, false, 13));
            todo.Children.Add(row);
        }
        left.Children.Add(Card(Ui.Panel("待办", null, todo)));

        var cards = new WrapPanel();
        foreach (var row in all.Projects)
        {
            var cardBody = new StackPanel { Width = 200 };
            cardBody.Children.Add(Ui.Text(row.Project.Name, true, 14));
            cardBody.Children.Add(Ui.Muted($"进度 {row.Progress.Percent:0}% · 未完成 {row.OpenTasks}" +
                (row.OverdueTasks > 0 ? $" · 逾期 {row.OverdueTasks}" : ""), 12));
            var project = row.Project;
            var open = Ui.Button("打开地图", () => _session.Go(project.Id, TargetType.Project, project.Id), "Quiet");
            cardBody.Children.Add(open);
            var card = Ui.Card(cardBody, 14);
            card.Margin = new Thickness(0, 0, 10, 10);
            cards.Children.Add(card);
        }
        if (all.Projects.Count == 0) cards.Children.Add(Ui.Muted("还没有项目。"));
        left.Children.Add(Card(Ui.Panel("项目", null, cards)));

        // 右：日历 + 收集箱 + 便笺
        right.Children.Add(Card(Calendar(today)));
        if (_project is { } cp)
        {
            var inbox = new StackPanel();
            var files = WorkspaceService.InboxFiles(cp);
            if (files.Count == 0) inbox.Children.Add(Ui.Muted("收集箱是空的。把待整理的文件放进项目根目录的「收集箱」文件夹。"));
            foreach (var f in files.Take(15))
            {
                var path = f;
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                var openBtn = Ui.Button("打开", () => Ui.Open(path), "Quiet");
                openBtn.Margin = new Thickness(8, 0, 0, 0);
                Ui.Dock(row, openBtn, Dock.Right);
                row.Children.Add(Ui.Text(Path.GetFileName(path), false, 13));
                inbox.Children.Add(row);
            }
            var bar = new WrapPanel();
            bar.Children.Add(Ui.Button("打开收集箱文件夹", () =>
            {
                var path = WorkspaceService.EnsureInbox(cp);
                _session.CheckNow(cp.Id);
                Ui.Open(path);
            }));
            inbox.Children.Add(bar);
            right.Children.Add(Card(Ui.Panel($"收集箱（{files.Count}）", null, inbox)));

            var notes = new StackPanel();
            var stickies = t.Workspace.Stickies(cp.Id);
            if (stickies.Count == 0) notes.Children.Add(Ui.Muted("地图上双击空白处可以贴便笺。"));
            foreach (var sticky in stickies)
            {
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                var del = Ui.Button("删除", () => { t.Workspace.DeleteSticky(sticky.Id); Build(); }, "Quiet");
                del.Margin = new Thickness(8, 0, 0, 0);
                Ui.Dock(row, del, Dock.Right);
                row.Children.Add(Ui.Text(sticky.Body, false, 13));
                notes.Children.Add(row);
            }
            right.Children.Add(Card(Ui.Panel("便笺", null, notes)));
        }
    }

    private static FrameworkElement Card(FrameworkElement card)
    {
        card.Margin = new Thickness(0, 0, 0, 14);
        return card;
    }

    private static FrameworkElement Stat(string label, string value)
    {
        var body = new StackPanel { Width = 130 };
        body.Children.Add(Ui.Text(value, true, 22));
        body.Children.Add(Ui.Muted(label, 12));
        var card = Ui.Card(body, 14);
        card.Margin = new Thickness(0, 0, 10, 10);
        return card;
    }

    private FrameworkElement Calendar(DateOnly today)
    {
        var body = new StackPanel();
        var nav = new DockPanel();
        var prev = Ui.Button("‹ 上月", () => { _month = _month.AddMonths(-1); Build(); }, "Quiet");
        var next = Ui.Button("下月 ›", () => { _month = _month.AddMonths(1); Build(); }, "Quiet");
        Ui.Dock(nav, prev, Dock.Left);
        Ui.Dock(nav, next, Dock.Right);
        var title = Ui.Text($"{_month:yyyy年M月}", true, 15);
        title.HorizontalAlignment = HorizontalAlignment.Center;
        nav.Children.Add(title);
        body.Children.Add(nav);

        var grid = new Grid();
        for (var c = 0; c < 7; c++) grid.ColumnDefinitions.Add(new ColumnDefinition());
        var first = _month;
        var lead = ((int)first.DayOfWeek + 6) % 7; // 周一开头
        var daysInMonth = DateTime.DaysInMonth(first.Year, first.Month);
        var rows = (lead + daysInMonth + 6) / 7;
        for (var r = 0; r < rows + 1; r++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        string[] week = { "一", "二", "三", "四", "五", "六", "日" };
        for (var c = 0; c < 7; c++)
        {
            var h = Ui.Muted("周" + week[c], 11);
            h.HorizontalAlignment = HorizontalAlignment.Center;
            Grid.SetRow(h, 0); Grid.SetColumn(h, c);
            grid.Children.Add(h);
        }
        var taskDays = (_project is { } p ? _session.Tracker.Tasks.List(p.Id) : _session.Tracker.Tasks.All())
            .Where(x => x.IsOpen && x.DueDate is not null).Select(x => x.DueDate!.Value).ToHashSet();
        for (var d = 1; d <= daysInMonth; d++)
        {
            var date = new DateOnly(first.Year, first.Month, d);
            var cell = new StackPanel { Margin = new Thickness(2), MinHeight = 44 };
            var dayText = Ui.Text(d.ToString(), date == today, 13);
            dayText.Margin = new Thickness(0);
            cell.Children.Add(dayText);
            var sub = Lunar.Festival(date);
            if (sub.Length == 0) sub = Lunar.SolarTerm(date);
            if (sub.Length == 0) sub = Lunar.Text(date);
            var subText = Ui.Muted(sub, 10);
            cell.Children.Add(subText);
            if (taskDays.Contains(date)) cell.Children.Add(Ui.Muted("● 待办", 10));
            var border = new Border
            {
                Child = cell, CornerRadius = new CornerRadius(8), Padding = new Thickness(4, 2, 4, 2),
                Background = date == today ? Ui.Colour("AccentSoft") : Brushes.Transparent,
                BorderBrush = date == today ? Ui.Colour("Accent") : Brushes.Transparent,
                BorderThickness = new Thickness(1)
            };
            var at = lead + d - 1;
            Grid.SetRow(border, 1 + at / 7); Grid.SetColumn(border, at % 7);
            grid.Children.Add(border);
        }
        body.Children.Add(grid);
        body.Children.Add(Ui.Muted("休班以单位安排为准；日历标注农历、节日与节气。", 11));
        return Ui.Panel("日历", null, body);
    }
}

/// <summary>知识库：页面列表 + 编辑，正文 @页面名 引用，显示反向引用。</summary>
public sealed class KnowledgeView : Grid, IProjectView, IAllProjects
{
    private readonly Session _session;
    private readonly ListBox _list = new() { Width = 240 };
    private readonly TextBox _title = new();
    private readonly TextBox _body = new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly TextBlock _links = new() { TextWrapping = TextWrapping.Wrap };
    private Project? _project;
    private KnowledgePage? _current;

    public KnowledgeView(Session session)
    {
        _session = session;
        Margin = new Thickness(14);
        var left = new DockPanel();
        var bar = new WrapPanel();
        bar.Children.Add(Ui.Button("+ 新页面", () => { _current = null; _title.Text = ""; _body.Text = ""; _links.Text = ""; _title.Focus(); }));
        Ui.Dock(left, bar, Dock.Top);
        left.Children.Add(_list);
        _list.SelectionChanged += (_, _) => Ui.Try(Show);

        var right = new DockPanel { Margin = new Thickness(14, 0, 0, 0) };
        var actions = new WrapPanel();
        actions.Children.Add(Ui.Button("保存", Save, "Primary"));
        actions.Children.Add(Ui.Button("删除", Delete));
        Ui.Dock(right, actions, Dock.Bottom);
        var linksPanel = new StackPanel();
        linksPanel.Children.Add(Ui.Muted("引用与反向引用（正文里写 @页面名 引用其他页面）", 12));
        linksPanel.Children.Add(_links);
        Ui.Dock(right, linksPanel, Dock.Bottom);
        Ui.Dock(right, _title, Dock.Top);
        right.Children.Add(_body);

        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(right, 1);
        Children.Add(Ui.Card(left, 12));
        Children.Add(right);
    }

    public void Reload(Project project) { _project = project; Fill(); }
    public void ReloadAll() { _project = null; Fill(); }

    private void Fill()
    {
        var keep = _current?.Id;
        _list.Items.Clear();
        foreach (var page in _session.Tracker.Workspace.Pages(_project?.Id))
            _list.Items.Add(new ListBoxItem { Content = page.Title, Tag = page });
        _current = _list.Items.Cast<ListBoxItem>().Select(i => (KnowledgePage)i.Tag).FirstOrDefault(p => p.Id == keep);
        if (_current is not null)
            _list.SelectedItem = _list.Items.Cast<ListBoxItem>().First(i => ((KnowledgePage)i.Tag).Id == _current.Id);
    }

    private void Show()
    {
        if (_list.SelectedItem is not ListBoxItem { Tag: KnowledgePage page }) return;
        _current = page;
        _title.Text = page.Title;
        _body.Text = page.Body;
        var refs = WorkspaceService.References(page.Body);
        var back = _session.Tracker.Workspace.Backlinks(page);
        _links.Text = (refs.Count > 0 ? "引用：" + string.Join("、", refs) + "\n" : "") +
                      (back.Count > 0 ? "被引用：" + string.Join("、", back.Select(b => b.Title)) : "暂无反向引用");
    }

    private void Save()
    {
        _current = _session.Tracker.Workspace.SavePage(_current?.Id, _project?.Id, _title.Text, _body.Text);
        Fill();
        Show();
    }

    private void Delete()
    {
        if (_current is null) return;
        if (!Ui.Ask($"删除页面「{_current.Title}」？")) return;
        _session.Tracker.Workspace.DeletePage(_current.Id);
        _current = null; _title.Text = ""; _body.Text = ""; _links.Text = "";
        Fill();
    }
}

/// <summary>资料库：分类、状态（现行/被替代/废止）、关联真实文件、被知识库引用情况。</summary>
public sealed class LibraryView : Grid, IProjectView, IAllProjects
{
    private readonly Session _session;
    private readonly StackPanel _root = new() { Margin = new Thickness(14) };
    private Project? _project;

    public LibraryView(Session session)
    {
        _session = session;
        Children.Add(Ui.ClearCorner(new ScrollViewer
        {
            Content = _root, Focusable = false,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        }));
    }

    public void Reload(Project project) { _project = project; Build(); }
    public void ReloadAll() { _project = null; Build(); }

    private void Build()
    {
        _root.Children.Clear();
        var t = _session.Tracker;
        var bar = new WrapPanel();
        bar.Children.Add(Ui.Button("+ 登记资料", () => Edit(null), "Primary"));
        _root.Children.Add(bar);
        var entries = t.Workspace.Library(_project?.Id);
        if (entries.Count == 0)
        {
            _root.Children.Add(Ui.Muted("资料库是空的。登记项目文件，标分类和状态（现行/被替代/废止）。"));
            return;
        }
        foreach (var group in entries.GroupBy(e => e.Category))
        {
            var body = new StackPanel();
            foreach (var entry in group)
            {
                var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                var actions = new WrapPanel();
                if (entry.FilePath.Length > 0)
                    actions.Children.Add(Ui.Button("打开文件", () => Ui.Open(entry.FilePath), "Quiet"));
                actions.Children.Add(Ui.Button("编辑", () => Edit(entry), "Quiet"));
                actions.Children.Add(Ui.Button("删除", () =>
                {
                    if (!Ui.Ask($"删除资料登记「{entry.Title}」？文件本身不动。")) return;
                    t.Workspace.DeleteLibrary(entry.Id);
                    Build();
                }, "Quiet"));
                Ui.Dock(row, actions, Dock.Right);
                var refs = t.Workspace.LibraryReferencedBy(entry);
                var text = new StackPanel();
                text.Children.Add(Ui.Text($"{entry.Title}　[{entry.Status}]", entry.Status == "现行", 13));
                var sub = entry.Note;
                if (refs.Count > 0) sub += (sub.Length > 0 ? " · " : "") + "被引用：" + string.Join("、", refs.Select(r => r.Title));
                if (sub.Length > 0) text.Children.Add(Ui.Muted(sub, 12));
                row.Children.Add(text);
                body.Children.Add(row);
            }
            var panel = Ui.Panel(group.Key, null, body);
            panel.Margin = new Thickness(0, 0, 0, 14);
            _root.Children.Add(panel);
        }
    }

    private void Edit(LibraryEntry? entry)
    {
        var t = _session.Tracker;
        var project = _project ?? t.Projects.List().FirstOrDefault()
            ?? throw new ArgumentException("先创建或打开一个项目。");
        var dialog = new FormDialog(entry is null ? "登记资料" : "编辑资料", 560);
        var title = dialog.AddText("资料名称", entry?.Title ?? "");
        var category = dialog.AddText("分类", entry?.Category ?? "");
        var status = dialog.AddChoice("状态",
            WorkspaceService.LibraryStatuses.Select(s => new Choice<string>(s, s)), entry?.Status ?? "现行");
        var files = t.Files.Files(project.Id).Where(f => f.Status == ItemStatus.Present).ToList();
        var fileChoices = new List<Choice<long?>> { new(null, "不关联文件") };
        fileChoices.AddRange(files.Select(f => new Choice<long?>(f.Id, f.FileName)));
        var file = dialog.AddChoice("关联文件", fileChoices, entry?.TrackedFileId);
        var note = dialog.AddText("备注（可选）", entry?.Note ?? "", true);
        if (!dialog.Run(() => t.Workspace.SaveLibrary(entry?.Id, project.Id,
                FormDialog.Value<long?>(file), title.Text, category.Text,
                FormDialog.Value<string>(status), note.Text), "保存")) return;
        Build();
    }
}
