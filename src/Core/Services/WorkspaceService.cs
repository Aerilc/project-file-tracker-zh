namespace ProjectFileTracker.Core.Services;

/// <summary>知识库页面：正文里用 @页面名 引用其他页面，反向引用自动算。</summary>
public sealed record KnowledgePage(long Id, long? ProjectId, string Title, string Body, DateTime UpdatedUtc);

/// <summary>资料库条目：指向项目里的真实文件（可空=纯登记），带分类与状态。</summary>
public sealed record LibraryEntry(long Id, long ProjectId, long? TrackedFileId, string Title, string Category,
    string Status, string Note, string FilePath);

/// <summary>地图便笺：贴在地图空白处，位置按项目保存。</summary>
public sealed record StickyNote(long Id, long ProjectId, double X, double Y, string Body);

/// <summary>工作台附加功能的数据层：知识库、资料库、便笺、收集箱。无账号、无套餐，全部本地。</summary>
public sealed class WorkspaceService(SqliteConnection db)
{
    public static readonly string[] LibraryStatuses = { "现行", "被替代", "废止" };
    public const string InboxName = "收集箱";

    // ---- 知识库 ----
    private static KnowledgePage MapPage(SqliteConnection.DbRow r) => new(
        r.Long("Id"), r.LongOrNull("ProjectId"), r.Text("Title"), r.Text("Body"), r.Utc("UpdatedUtc"));

    public List<KnowledgePage> Pages(long? projectId) => projectId is { } id
        ? db.Query("SELECT * FROM KnowledgePage WHERE ProjectId=? OR ProjectId IS NULL ORDER BY Title", MapPage, id)
        : db.Query("SELECT * FROM KnowledgePage ORDER BY Title", MapPage);

    public KnowledgePage SavePage(long? id, long? projectId, string title, string body)
    {
        title = title.Trim();
        if (title.Length == 0) throw new ArgumentException("请填写页面标题。");
        if (id is { } existing)
        {
            db.Execute("UPDATE KnowledgePage SET Title=?,Body=?,UpdatedUtc=? WHERE Id=?", title, body, DateTime.UtcNow, existing);
            return db.Query("SELECT * FROM KnowledgePage WHERE Id=?", MapPage, existing).Single();
        }
        var newId = db.Insert("INSERT INTO KnowledgePage(ProjectId,Title,Body,UpdatedUtc) VALUES(?,?,?,?)",
            projectId, title, body, DateTime.UtcNow);
        return db.Query("SELECT * FROM KnowledgePage WHERE Id=?", MapPage, newId).Single();
    }

    public void DeletePage(long id) => db.Execute("DELETE FROM KnowledgePage WHERE Id=?", id);

    /// <summary>正文里 @ 引用的页面名。</summary>
    public static List<string> References(string body) =>
        System.Text.RegularExpressions.Regex.Matches(body, @"@([^\s@，。；：、,.!?！？;:\n\r]+)")
            .Select(m => m.Groups[1].Value).Distinct().ToList();

    /// <summary>引用了某页面的其他页面（反向引用）。</summary>
    public List<KnowledgePage> Backlinks(KnowledgePage page) =>
        Pages(page.ProjectId).Where(p => p.Id != page.Id && References(p.Body).Contains(page.Title)).ToList();

    // ---- 资料库 ----
    private static LibraryEntry MapEntry(SqliteConnection.DbRow r) => new(
        r.Long("Id"), r.Long("ProjectId"), r.LongOrNull("TrackedFileId"), r.Text("Title"), r.Text("Category"),
        r.Text("Status"), r.Text("Note"), r.Text("FilePath"));

    public List<LibraryEntry> Library(long? projectId) => projectId is { } id
        ? db.Query("SELECT l.*, COALESCE(f.CurrentPath,'') AS FilePath FROM LibraryEntry l LEFT JOIN TrackedFile f ON f.Id=l.TrackedFileId WHERE l.ProjectId=? ORDER BY l.Category,l.Title", MapEntry, id)
        : db.Query("SELECT l.*, COALESCE(f.CurrentPath,'') AS FilePath FROM LibraryEntry l LEFT JOIN TrackedFile f ON f.Id=l.TrackedFileId ORDER BY l.Category,l.Title", MapEntry);

    public LibraryEntry SaveLibrary(long? id, long projectId, long? fileId, string title, string category, string status, string note)
    {
        title = title.Trim();
        if (title.Length == 0) throw new ArgumentException("请填写资料名称。");
        if (!LibraryStatuses.Contains(status)) status = LibraryStatuses[0];
        category = category.Trim().Length == 0 ? "未分类" : category.Trim();
        if (id is { } existing)
        {
            db.Execute("UPDATE LibraryEntry SET TrackedFileId=?,Title=?,Category=?,Status=?,Note=? WHERE Id=?",
                fileId, title, category, status, note, existing);
            return Library(projectId).Single(e => e.Id == existing);
        }
        var newId = db.Insert("INSERT INTO LibraryEntry(ProjectId,TrackedFileId,Title,Category,Status,Note) VALUES(?,?,?,?,?,?)",
            projectId, fileId, title, category, status, note);
        return Library(projectId).Single(e => e.Id == newId);
    }

    public void DeleteLibrary(long id) => db.Execute("DELETE FROM LibraryEntry WHERE Id=?", id);

    /// <summary>哪些知识库页面 @ 引用了这份资料（按资料名匹配）。</summary>
    public List<KnowledgePage> LibraryReferencedBy(LibraryEntry entry) =>
        Pages(entry.ProjectId).Where(p => References(p.Body).Contains(entry.Title)).ToList();

    // ---- 便笺 ----
    private static StickyNote MapSticky(SqliteConnection.DbRow r) => new(
        r.Long("Id"), r.Long("ProjectId"), double.Parse(r.Text("X"), System.Globalization.CultureInfo.InvariantCulture),
        double.Parse(r.Text("Y"), System.Globalization.CultureInfo.InvariantCulture), r.Text("Body"));

    public List<StickyNote> Stickies(long projectId) =>
        db.Query("SELECT * FROM StickyNote WHERE ProjectId=? ORDER BY Id", MapSticky, projectId);

    public StickyNote AddSticky(long projectId, double x, double y, string body)
    {
        body = body.Trim();
        if (body.Length == 0) throw new ArgumentException("便笺不能为空。");
        var id = db.Insert("INSERT INTO StickyNote(ProjectId,X,Y,Body) VALUES(?,?,?,?)", projectId,
            x.ToString(System.Globalization.CultureInfo.InvariantCulture),
            y.ToString(System.Globalization.CultureInfo.InvariantCulture), body);
        return Stickies(projectId).Single(s => s.Id == id);
    }

    public void DeleteSticky(long id) => db.Execute("DELETE FROM StickyNote WHERE Id=?", id);

    // ---- 收集箱（项目根目录下的真实文件夹）----
    public static string InboxPath(Project project) => Path.Combine(project.RootPath, InboxName);

    /// <summary>确保收集箱文件夹存在，返回路径。</summary>
    public static string EnsureInbox(Project project)
    {
        var path = InboxPath(project);
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>收集箱里的文件（不含 ~$ 临时文件），新的在前。</summary>
    public static List<string> InboxFiles(Project project)
    {
        var path = InboxPath(project);
        if (!Directory.Exists(path)) return new();
        return Directory.EnumerateFiles(path)
            .Where(f => !Path.GetFileName(f).StartsWith("~$", StringComparison.Ordinal))
            .OrderByDescending(f => File.GetLastWriteTimeUtc(f)).ToList();
    }
}
