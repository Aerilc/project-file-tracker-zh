using System.Globalization;
using System.Windows.Threading;

namespace ProjectFileTracker.Desktop;

/// <summary>Starting and stopping the timer and logging time by hand, shared by the task list, the Overview and the top bar.</summary>
public static class TimeActions
{
    private static DispatcherTimer? _clock;

    /// <summary>Once a second while the app runs, so that a running timer can show its time.</summary>
    public static event Action? Tick
    {
        add
        {
            _clock ??= StartClock();
            Ticked += value;
        }
        remove => Ticked -= value;
    }

    private static event Action? Ticked;

    private static DispatcherTimer StartClock()
    {
        var clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        clock.Tick += (_, _) => Ticked?.Invoke();
        clock.Start();
        return clock;
    }

    /// <summary>How long a timer has run, as a clock: "0:42:10".</summary>
    public static string Elapsed(TimeEntry running)
    {
        var e = DateTime.UtcNow - running.StartUtc!.Value;
        if (e < TimeSpan.Zero) e = TimeSpan.Zero;
        return $"{(int)e.TotalHours}:{e.Minutes:00}:{e.Seconds:00}";
    }

    /// <summary>A box for a time or a number of hours: in mono, so that the figures line up as they are typed.</summary>
    private static TextBox Clock(TextBox box)
    {
        box.FontFamily = Ui.Font("MonoFont");
        box.FontSize = 12.5;
        return box;
    }

    public static void Start(Session session, long taskId)
    {
        session.Tracker.Time.Start(taskId);
        session.Refresh();
    }

    /// <summary>Stops the running timer. A timer that ran very long was probably forgotten: it asks when work really stopped.</summary>
    public static void Stop(Session session)
    {
        var t = session.Tracker;
        if (t.Time.Running() is not { } running) return;
        var start = running.StartUtc!.Value;
        DateTime? end = null;
        if (DateTime.UtcNow - start > TimeService.LongRun)
        {
            var dialog = new FormDialog("停止计时器", 470);
            dialog.AddHint($"\"{running.TaskTitle}\" 的计时器自 {Time.Show(start)} 起已运行 {TimeService.Hours((int)(DateTime.UtcNow - start).TotalMinutes)}。 " +
                           "你什么时候停止工作的？");
            var date = dialog.AddDate("日期", DateOnly.FromDateTime(DateTime.Today));
            var at = Clock(dialog.AddText("时间，例如 17:30", DateTime.Now.ToString("HH:mm", CultureInfo.InvariantCulture)));
            if (!dialog.Run(() =>
                {
                    var day = Ui.Date(date) ?? throw new ArgumentException("请选择日期。");
                    if (!TimeOnly.TryParse(at.Text.Trim(), CultureInfo.InvariantCulture, out var clock))
                        throw new ArgumentException("以小时和分钟输入时间，例如 17:30。");
                    var local = day.ToDateTime(clock, DateTimeKind.Local).ToUniversalTime();
                    if (local <= start) throw new ArgumentException("这早于计时器启动时间。");
                    if (local > DateTime.UtcNow) throw new ArgumentException("该时间尚未到来。");
                    end = local;
                }, "停止计时器"))
                return;
        }
        var entry = t.Time.Stop(end);
        if (entry is null) Ui.Info("计时器运行不足一分钟，因此未记录时间。");
        session.Refresh();
    }

    /// <summary>Throws the running timer away after a question. No time is logged; the timeline says it was discarded.</summary>
    public static void Discard(Session session)
    {
        if (session.Tracker.Time.Running() is not { } running) return;
        if (!Ui.Ask($"放弃 \"{running.TaskTitle}\" 的计时器吗？它已运行 {Elapsed(running)}。\n\n不会记录任何时间。时间线将保留一条已放弃的记录。"))
            return;
        session.Tracker.Time.Discard();
        session.Refresh();
    }

    /// <summary>For work that began before the timer was started: moves the start of the running timer.</summary>
    public static void ChangeStart(Session session)
    {
        var t = session.Tracker;
        if (t.Time.Running() is not { } running) return;
        var start = running.StartUtc!.Value.ToLocalTime();
        var dialog = new FormDialog("您何时开始", 440);
        dialog.AddHint($"\"{running.TaskTitle}\" 的计时器于 {start:HH:mm} 开始。如果您开始得更早，请输入开始时间。");
        var date = dialog.AddDate("日期", DateOnly.FromDateTime(start));
        var at = Clock(dialog.AddText("时间，例如 08:30", start.ToString("HH:mm", CultureInfo.InvariantCulture)));
        if (!dialog.Run(() =>
            {
                var day = Ui.Date(date) ?? throw new ArgumentException("请选择日期。");
                if (!TimeOnly.TryParse(at.Text.Trim(), CultureInfo.InvariantCulture, out var clock))
                    throw new ArgumentException("以小时和分钟输入时间，例如 08:30。");
                t.Time.SetStart(day.ToDateTime(clock, DateTimeKind.Local).ToUniversalTime());
            }, "更改开始时间"))
            return;
        session.Refresh();
    }

    /// <summary>
    /// Time entered by hand. For a task, or without one: then the user chooses a task of the project (or of every project,
    /// with <paramref name="everything"/>), or types what else the time was spent on, for the project or general work.
    /// </summary>
    public static bool Log(Session session, long? taskId, long? projectId, string? projectName = null, DateOnly? date = null, bool everything = false)
    {
        var t = session.Tracker;
        var task = taskId is { } id ? t.Tasks.Get(id) : null;
        if (everything) projectId = null;
        var dialog = new FormDialog("记录时间", 480);
        dialog.AddHint(task is not null ? $"在 \"{task.Title}\" 上花费的时间。"
            : everything ? "选择一项任务，或输入时间用于其他事项。无任务的时间为一般工作。"
            : projectId is not null ? $"选择任务（{projectName ?? "this project"}，或输入时间花在其他什么事情上，例如会议。"
            : "选择一项通用任务，或输入时间还花在了什么上。");

        // The tasks to choose from, by the text shown for each.
        var tasks = new Dictionary<string, long>(StringComparer.CurrentCultureIgnoreCase);
        if (task is null)
        {
            var names = t.Projects.List().ToDictionary(p => p.Id, p => p.Name);
            var open = (everything ? t.Tasks.All() : projectId is { } pid ? t.Tasks.List(pid) : t.Tasks.General())
                .Where(x => x.IsOpen).OrderBy(x => x.Title, StringComparer.CurrentCultureIgnoreCase);
            foreach (var x in open)
            {
                var shown = everything ? $"{x.Title}  ·  {(x.ProjectId is { } p ? names.GetValueOrDefault(p, "Removed project") : "General")}" : x.Title;
                tasks.TryAdd(shown, x.Id);
            }
        }
        var what = task is null ? dialog.AddEditableChoice("任务，或时间花在了什么上", tasks.Keys, "") : null;
        var day = dialog.AddDate("日期", date ?? DateOnly.FromDateTime(DateTime.Today));
        var spent = Clock(dialog.AddText("所用时间：1:30、1.5 h、45 min，或起止时间如 9:00-10:30", ""));
        var note = dialog.AddText("备注（可选）", "");
        if (!dialog.Run(() =>
            {
                var on = Ui.Date(day) ?? throw new ArgumentException("请选择日期。");
                var (minutes, from) = TimeService.ParseSpan(spent.Text);
                var typed = what?.Text.Trim() ?? "";
                if (task is null && tasks.TryGetValue(typed, out var chosen)) t.Time.Log(chosen, null, "", on, minutes, note.Text, from);
                else t.Time.Log(taskId, projectId, typed, on, minutes, note.Text, from);
            }, "记录时间"))
            return false;
        session.Refresh();
        return true;
    }

    /// <summary>One row per entry, tab-separated, so that it pastes into Excel or a timesheet as columns.</summary>
    public static void Copy(Session session, IReadOnlyCollection<TimeEntry> entries, string what)
    {
        if (entries.Count == 0) { Ui.Info("此期间未记录时间。"); return; }
        var names = session.Tracker.Projects.List().ToDictionary(p => p.Id, p => p.Name);
        var now = DateTime.UtcNow;
        static string Clean(string text) => text.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
        var lines = new List<string> { "日期\t开始\t结束\t项目\t任务\t小时\t备注" };
        foreach (var e in entries.OrderBy(e => e.WorkDate).ThenBy(e => e.StartUtc ?? DateTime.MaxValue).ThenBy(e => e.Id))
            lines.Add(string.Join("\t", e.WorkDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                e.StartUtc?.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture) ?? "",
                e.EndUtc?.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture) ?? "",
                e.ProjectId is { } p ? names.GetValueOrDefault(p, "已移除项目") : "General",
                Clean(e.TaskTitle), TimeService.Decimal(e.MinutesAt(now)), Clean(e.Note)));
        Ui.Copy(string.Join("\r\n", lines));
        Ui.Info($"已复制 {Glance.Count(entries.Count, "entry", "entries")} / {what}。将它们粘贴到 Excel 或工时表中。");
    }

    /// <summary>
    /// The time of a period as an Excel workbook: a summary, every entry, the tasks by day, and the time per task,
    /// day and month. Asks where to save it, and never overwrites a file.
    /// </summary>
    public static void Export(Session session, long? projectId, string? projectName, bool everything, DateOnly from, DateOnly to)
    {
        var t = session.Tracker;
        var entries = t.Time.Entries(projectId, from, to, everything);
        if (entries.Count == 0 && !Ui.Ask("此期间未记录时间。仍要生成工作簿吗？")) return;
        var scope = everything ? "所有项目" : projectName ?? "General";
        var path = Ui.SaveAs(TimesheetExport.FileName(scope, from, to), "Excel 工作簿", ".xlsx");
        if (path is null) return;
        var names = t.Projects.List().ToDictionary(p => p.Id, p => p.Name);
        TimesheetExport.Build(entries, names, scope, from, to, t.HoursPerWeek, DateTime.UtcNow).Save(path);
        if (Ui.Ask($"已保存 {Glance.Count(entries.Count, "entry", "entries")} 到 {Path.GetFileName(path)}，位于\n{Path.GetDirectoryName(path)}\n\n现在打开吗？"))
            Ui.Open(path);
    }

    /// <summary>The Excel export of dates the user chooses.</summary>
    public static void ExportDates(Session session, long? projectId, string? projectName, bool everything, DateOnly from, DateOnly to)
    {
        var dialog = new FormDialog("导出到 Excel", 440);
        dialog.AddHint(everything ? "记录在每个项目上的时间，以及通用时间。" : $"记录在 {projectName} 上的时间。");
        var start = dialog.AddDate("从", from);
        var end = dialog.AddDate("To", to);
        var all = everything || projectId is null ? null : dialog.AddCheck("所有项目及通用时间", false);
        DateOnly first = from, last = to;
        if (!dialog.Run(() =>
            {
                first = Ui.Date(start) ?? throw new ArgumentException("请选择第一天。");
                last = Ui.Date(end) ?? throw new ArgumentException("选择最后一天。");
                if (last < first) throw new ArgumentException("最后一天早于第一天。");
            }, "下一项"))
            return;
        var every = everything || all?.IsChecked == true;
        Export(session, every ? null : projectId, projectName, every, first, last);
    }

    public static void DeleteEntry(Session session, TimeEntry entry)
    {
        var minutes = entry.MinutesAt(DateTime.UtcNow);
        if (!Ui.Ask($"删除 {Time.Show(entry.WorkDate)} 为 \"{entry.TaskTitle}\" 记录的 {TimeService.Hours(minutes)} 时间条目吗？\n\n" +
                    "删除记录会保留在时间线上。"))
            return;
        session.Tracker.Time.Delete(entry.Id);
        session.Refresh();
    }

    /// <summary>The hours of a working week, used to show how much of the time available was logged.</summary>
    public static void WorkingWeek(Session session)
    {
        var dialog = new FormDialog("工作周", 420);
        dialog.AddHint("你每周工作多少小时。时间汇总会将已记录时间与此比较，周一至周五。");
        var hours = Clock(dialog.AddText("每周小时数", session.Tracker.HoursPerWeek.ToString("0.##", CultureInfo.InvariantCulture)));
        if (!dialog.Run(() =>
            {
                if (!double.TryParse(hours.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var h))
                    throw new ArgumentException("输入小时数，例如 40。");
                session.Tracker.HoursPerWeek = h;
            }))
            return;
        session.Refresh();
    }
}
