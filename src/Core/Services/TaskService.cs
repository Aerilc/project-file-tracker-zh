namespace ProjectFileTracker.Core.Services;

/// <summary>
/// Tasks of a project, or general tasks of no project. Every change is on the timeline with the old and new value.
/// A task can be deleted; the deletion is on the timeline, and the time logged on it stays in the time log.
/// </summary>
public sealed class TaskService(SqliteConnection db, TimelineService timeline)
{
    /// <summary>Set by the tracker: stops a running timer when its task stops being in progress or is deleted.</summary>
    internal TimeService? Time { get; set; }

    private static ProjectTask Map(SqliteConnection.DbRow r) => new(
        r.Long("Id"), r.LongOrNull("ProjectId"), r.Text("Title"), r.Text("Description"), r.DateOrNull("DueDate"),
        r.Enum<WorkStatus>("Status"), r.LongOrNull("MilestoneId"), r.Utc("RecordedAtUtc"), r.Text("GroupName"), r.Long("Important") != 0,
        r.UtcOrNull("StartedUtc"), r.UtcOrNull("CompletedUtc"));

    private static List<ProjectTask> Order(IEnumerable<ProjectTask> tasks) =>
        tasks.OrderBy(t => t.DueDate ?? DateOnly.MaxValue).ThenBy(t => t.Id).ToList();

    /// <summary>The tasks of a project: by due date, tasks without a date last.</summary>
    public List<ProjectTask> List(long projectId, WorkStatus? status = null) =>
        Order(db.Query("SELECT * FROM Task WHERE ProjectId=?", Map, projectId).Where(t => status is null || t.Status == status));

    /// <summary>General tasks, which belong to no project.</summary>
    public List<ProjectTask> General() => Order(db.Query("SELECT * FROM Task WHERE ProjectId IS NULL", Map));

    /// <summary>Every task: general ones and those of the projects still in the app.</summary>
    public List<ProjectTask> All() => Order(db.Query("""
        SELECT t.* FROM Task t LEFT JOIN Project p ON p.Id=t.ProjectId WHERE t.ProjectId IS NULL OR p.RemovedAt IS NULL
        """, Map));

    public ProjectTask Get(long id) => db.Query("SELECT * FROM Task WHERE Id=?", Map, id).SingleOrDefault()
        ?? throw new InvalidOperationException("该任务已不存在。");

    public bool Exists(long id) => db.Query("SELECT Id FROM Task WHERE Id=?", r => r.Long("Id"), id).Count > 0;

    public List<long> LinkedFiles(long taskId) =>
        db.Query("SELECT TrackedFileId FROM TaskFileLink WHERE TaskId=?", r => r.Long("TrackedFileId"), taskId);

    /// <summary>The group names used so far, for the group box: in this project, or among general tasks.</summary>
    public List<string> GroupNames(long? projectId) =>
        (projectId is { } id ? db.Query("SELECT DISTINCT GroupName FROM Task WHERE ProjectId=?", r => r.Text("GroupName"), id)
                             : db.Query("SELECT DISTINCT GroupName FROM Task WHERE ProjectId IS NULL", r => r.Text("GroupName")))
          .Where(g => g.Length > 0).OrderBy(g => g, StringComparer.CurrentCultureIgnoreCase).ToList();

    public ProjectTask Create(long? projectId, string title, string description, DateOnly? due, WorkStatus status, long? milestoneId,
        IReadOnlyCollection<long>? fileIds = null, string group = "", bool important = false)
    {
        title = Validate(projectId, title, milestoneId);
        if (projectId is null && fileIds is { Count: > 0 }) throw new ArgumentException("只有项目的任务才能关联文件。");
        long id = 0;
        var now = DateTime.UtcNow;
        db.Transaction(() =>
        {
            id = db.Insert("""
                INSERT INTO Task(ProjectId,Title,Description,DueDate,Status,MilestoneId,RecordedAtUtc,GroupName,Important,StartedUtc,CompletedUtc)
                VALUES(?,?,?,?,?,?,?,?,?,?,?)
                """, projectId, title, description.Trim(), due, status, milestoneId, now, group.Trim(), important,
                status == WorkStatus.InProgress ? now : null, status == WorkStatus.Done ? now : null);
            SetFiles(projectId, id, fileIds ?? Array.Empty<long>());
            timeline.Recorded(projectId, TargetType.Task, id, EventKind.TaskCreated, title, "任务已创建",
                due is null ? "无截止日期" : "Due " + Time_(due));
            if (status == WorkStatus.Done) timeline.Recorded(projectId, TargetType.Task, id, EventKind.TaskCompleted, title, "任务已完成");
        });
        return Get(id);
    }

    private static string Time_(DateOnly? d) => d is null ? "none" : Core.Time.Show(d);

    /// <summary>Changes a task. Null for group or important leaves them as they are.</summary>
    public void Update(long taskId, string title, string description, DateOnly? due, WorkStatus status, long? milestoneId,
        IReadOnlyCollection<long> fileIds, string? group = null, bool? important = null)
    {
        var old = Get(taskId);
        title = Validate(old.ProjectId, title, milestoneId);
        description = description.Trim();
        var newGroup = (group ?? old.GroupName).Trim();
        var star = important ?? old.Important;
        if (old.ProjectId is null && fileIds.Count > 0) throw new ArgumentException("只有项目的任务才能关联文件。");
        var oldFiles = LinkedFiles(taskId).OrderBy(x => x).ToList();
        var changes = new List<string>();
        void Compare(string field, string a, string b) { if (a != b) changes.Add($"{field}: {a} -> {b}"); }
        Compare("标题", old.Title, title);
        Compare("说明", old.Description, description);
        Compare("到期日期", Time_(old.DueDate), Time_(due));
        Compare("状态", Words(old.Status), Words(status));
        Compare("分组", old.GroupName.Length == 0 ? "none" : old.GroupName, newGroup.Length == 0 ? "none" : newGroup);
        Compare("重要", old.Important ? "yes" : "no", star ? "yes" : "no");
        Compare("里程碑", MilestoneName(old.MilestoneId), MilestoneName(milestoneId));
        Compare("关联文件", FileNames(oldFiles), FileNames(fileIds.OrderBy(x => x).ToList()));
        if (changes.Count == 0) return;
        var now = DateTime.UtcNow;
        // When it was first started stays; when it was finished follows the Done status.
        var started = old.StartedUtc ?? (status == WorkStatus.InProgress ? now : null);
        var completed = status == WorkStatus.Done ? old.Status == WorkStatus.Done ? old.CompletedUtc : now : null;
        db.Transaction(() =>
        {
            if (status != WorkStatus.InProgress && Time?.Running() is { TaskId: { } running } && running == taskId) Time.Stop();
            db.Execute("""
                UPDATE Task SET Title=?,Description=?,DueDate=?,Status=?,MilestoneId=?,GroupName=?,Important=?,StartedUtc=?,CompletedUtc=? WHERE Id=?
                """, title, description, due, status, milestoneId, newGroup, star, started, completed, taskId);
            SetFiles(old.ProjectId, taskId, fileIds);
            timeline.Recorded(old.ProjectId, TargetType.Task, taskId, EventKind.TaskEdited, title, "任务已编辑", string.Join("\n", changes));
            if (old.StartedUtc is null && started is not null)
                timeline.Recorded(old.ProjectId, TargetType.Task, taskId, EventKind.TaskStarted, title, "任务已开始");
            if (status == WorkStatus.Done && old.Status != WorkStatus.Done)
                timeline.Recorded(old.ProjectId, TargetType.Task, taskId, EventKind.TaskCompleted, title, "任务已完成");
        });
    }

    // Small changes, as the task list and its panel make them. Each is one edit on the timeline.
    public void SetStatus(long taskId, WorkStatus status) => Change(taskId, t => t with { Status = status });
    public void SetTitle(long taskId, string title) => Change(taskId, t => t with { Title = title });
    public void SetDescription(long taskId, string text) => Change(taskId, t => t with { Description = text });
    public void SetDue(long taskId, DateOnly? due) => Change(taskId, t => t with { DueDate = due });
    public void SetGroup(long taskId, string group) => Change(taskId, t => t with { GroupName = group });
    public void SetImportant(long taskId, bool important) => Change(taskId, t => t with { Important = important });
    public void SetMilestone(long taskId, long? milestoneId) => Change(taskId, t => t with { MilestoneId = milestoneId });
    public void SetFileLinks(long taskId, IReadOnlyCollection<long> fileIds)
    {
        var t = Get(taskId);
        Update(taskId, t.Title, t.Description, t.DueDate, t.Status, t.MilestoneId, fileIds);
    }

    private void Change(long taskId, Func<ProjectTask, ProjectTask> change)
    {
        var old = Get(taskId);
        var t = change(old);
        Update(taskId, t.Title, t.Description, t.DueDate, t.Status, t.MilestoneId, LinkedFiles(taskId), t.GroupName, t.Important);
    }

    /// <summary>
    /// Deletes a task for good, as the user asked for in 3.0. Its file links go; its notes, its timeline entries and the
    /// time logged on it stay. The deletion is on the timeline with what the task was.
    /// </summary>
    public void Delete(long taskId)
    {
        var t = Get(taskId);
        var minutes = db.Query("SELECT COALESCE(SUM(Minutes),0) AS M FROM TimeEntry WHERE TaskId=?", r => r.Long("M"), taskId).Single();
        db.Transaction(() =>
        {
            if (Time?.Running() is { TaskId: { } running } && running == taskId) Time.Stop();
            db.Execute("DELETE FROM TaskFileLink WHERE TaskId=?", taskId);
            db.Execute("DELETE FROM Task WHERE Id=?", taskId); // time entries keep their title; their task id becomes empty
            var details = new List<string> { "状态： " + Words(t.Status), "截止日期： " + Time_(t.DueDate) };
            if (t.GroupName.Length > 0) details.Add("组：" + t.GroupName);
            if (minutes > 0) details.Add($"已记录时间：{TimeService.Hours((int)minutes)}（保存在时间记录中）");
            if (t.Description.Length > 0) details.Add("描述： " + t.Description);
            timeline.Recorded(t.ProjectId, TargetType.Task, taskId, EventKind.TaskDeleted, t.Title, "任务已删除", string.Join("\n", details));
        });
    }

    public static string Words(WorkStatus s) => s switch
    {
        WorkStatus.NotStarted => "未开始", WorkStatus.InProgress => "进行中", WorkStatus.OnHold => "已暂停",
        WorkStatus.Waiting => "等待他人", WorkStatus.Cancelled => "已取消", _ => "已完成"
    };

    /// <summary>The statuses offered, in their usual order.</summary>
    public static readonly WorkStatus[] Offered =
        { WorkStatus.NotStarted, WorkStatus.InProgress, WorkStatus.Waiting, WorkStatus.OnHold, WorkStatus.Done };

    /// <summary>When a task is due, in words: "3 days late", "今天到期", "In 4 days" or the date.</summary>
    public static string When(ProjectTask t, DateOnly today)
    {
        if (t.DueDate is not { } d) return "无截止日期";
        if (!t.IsOpen) return Core.Time.Show(d);
        var days = d.DayNumber - today.DayNumber;
        return days switch
        {
            < -1 => $"迟了 {-days} 天",
            -1 => "逾期1天",
            0 => "今天到期",
            1 => "明天到期",
            <= 7 => $"{days} 天后",
            _ => Core.Time.Show(d)
        };
    }

    /// <summary>The groups of the task list by due date, in the order they are shown.</summary>
    public static readonly string[] Groups = { "已逾期", "今天", "未来 7 天", "稍后", "无截止日期", "已完成", "已取消" };

    /// <summary>Which due-date group a task is in: what needs doing first comes first.</summary>
    public static string GroupOf(ProjectTask t, DateOnly today)
    {
        if (t.Status == WorkStatus.Done) return "已完成";
        if (t.Status == WorkStatus.Cancelled) return "已取消";
        if (t.DueDate is not { } d) return "无截止日期";
        var days = d.DayNumber - today.DayNumber;
        return days < 0 ? "已逾期" : days == 0 ? "今天" : days <= 7 ? "未来 7 天" : "稍后";
    }

    private string Validate(long? projectId, string title, long? milestoneId)
    {
        title = title.Trim();
        if (title.Length == 0) throw new ArgumentException("输入任务标题。");
        if (milestoneId is { } m)
        {
            if (projectId is null) throw new ArgumentException("一般任务没有里程碑。");
            if (db.Query("SELECT Id FROM Milestone WHERE Id=? AND ProjectId=?", r => r.Long("Id"), m, projectId).Count == 0)
                throw new ArgumentException("未知里程碑。");
        }
        return title;
    }

    private void SetFiles(long? projectId, long taskId, IReadOnlyCollection<long> fileIds)
    {
        db.Execute("DELETE FROM TaskFileLink WHERE TaskId=?", taskId);
        foreach (var f in fileIds.Distinct())
        {
            if (db.Query("SELECT Id FROM TrackedFile WHERE Id=? AND ProjectId=?", r => r.Long("Id"), f, projectId).Count == 0)
                throw new ArgumentException("关联文件属于另一个项目。");
            db.Execute("INSERT INTO TaskFileLink(TaskId,TrackedFileId) VALUES(?,?)", taskId, f);
        }
    }

    private string MilestoneName(long? id) => id is null ? "none"
        : db.Query("SELECT Name FROM Milestone WHERE Id=?", r => r.Text("Name"), id).Single();

    private string FileNames(IReadOnlyCollection<long> ids) => ids.Count == 0 ? "none"
        : string.Join(", ", ids.Select(i => db.Query("SELECT FileName FROM TrackedFile WHERE Id=?", r => r.Text("FileName"), i).Single()));
}
