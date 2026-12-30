namespace ProjectFileTracker.Core.Services;

public sealed class ProjectSetupException(string message, IReadOnlyList<string> created) : Exception(message)
{
    public IReadOnlyList<string> CreatedFolders { get; } = created;
}

public sealed class ProjectService(SqliteConnection db, TimelineService timeline, FileService files)
{
    // TODO Q5: confirm the Notes folder is still wanted now that reference notes live in the app.
    // TODO Q9: only items inside the project folder are tracked until outside files are decided.
    public static readonly string[] DefaultFolders = { "输入资料", "输出", "Q&A", "电子邮件", "备注" };
    public static readonly string[] ProjectTypes = { "工程", "投标", "其他" };

    private static Project Map(SqliteConnection.DbRow r) => new(
        r.Long("Id"), r.Text("Name"), r.Text("RootPath"), r.Text("Description"), r.Text("ProjectType"), r.Utc("CreatedRecordedAt"));

    public List<Project> List() => db.Query("SELECT * FROM Project WHERE RemovedAt IS NULL ORDER BY Name COLLATE NOCASE", Map);
    public Project Get(long id) => db.Query("SELECT * FROM Project WHERE Id=?", Map, id).Single();

    public Project Create(string name, string rootPath, string description = "", string projectType = "工程", string generalNotes = "",
        string? templatePath = null, IReadOnlyCollection<string>? skipFolders = null)
    {
        (name, var root) = CheckNew(name, rootPath);

        // The root may be missing, but the place it goes into must exist.
        if (!Directory.Exists(root) && !Directory.Exists(PathUtil.Parent(root)))
            throw new ArgumentException("路径不存在。");

        TemplatePlan? template = null;
        if (!string.IsNullOrWhiteSpace(templatePath))
        {
            template = TemplatePlan.Read(templatePath.Trim());
            if (PathUtil.Same(template.Root, root) || PathUtil.IsUnder(root, template.Root) || PathUtil.IsUnder(template.Root, root))
                throw new ArgumentException("项目文件夹和模板文件夹必须分开。");
        }

        var skipped = 0;
        if (template is not null && skipFolders is { Count: > 0 })
        {
            var all = template.Folders.Count;
            template = template.Without(skipFolders);
            skipped = all - template.Folders.Count;
        }

        var created = new List<string>();
        var folders = new List<(DiskItem Item, FolderRole Role)>();
        var sections = new List<string>(); // full paths of the mail folder's own subfolders
        try
        {
            MakeFolder(root, created);
            void Add(string relative, FolderRole role)
            {
                var path = Path.Combine(root, relative);
                MakeFolder(path, created);
                folders.Add((DiskReader.Read(path) ?? throw new IOException("无法读取 " + path), role));
            }

            if (template is null)
            {
                foreach (var folder in DefaultFolders) Add(folder, FolderRole.Default);
            }
            else
            {
                var mail = template.MailFolder();
                foreach (var folder in template.Folders)
                {
                    Add(folder, folder == mail ? FolderRole.Mail : FolderRole.Template);
                    if (mail is not null && PathUtil.Same(PathUtil.Parent(folder), mail)) sections.Add(Path.Combine(root, folder));
                }
                if (mail is null) Add("电子邮件", FolderRole.Mail);
                foreach (var file in template.Files)
                {
                    var target = Path.Combine(root, file);
                    if (File.Exists(target)) continue; // never overwrite
                    File.Copy(Path.Combine(template.Root, file), target, false);
                    created.Add(target);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            var why = e switch
            {
                UnauthorizedAccessException => "该路径不可写。",
                PathTooLongException => "路径过长。",
                _ => "无法创建文件夹： " + e.Message
            };
            var list = created.Count == 0 ? "未创建任何内容。"
                : $"已创建（保留原处）：{created.Count}\n" + string.Join("\n", created.Take(15))
                  + (created.Count > 15 ? $"\n… 还有 {created.Count - 15} 个" : "");
            throw new ProjectSetupException($"{why}\n{list}", created);
        }

        long id = 0;
        db.Transaction(() =>
        {
            id = db.Insert("INSERT INTO Project(Name,RootPath,Description,ProjectType,CreatedRecordedAt) VALUES(?,?,?,?,?)",
                name, root, description.Trim(), projectType, DateTime.UtcNow);
            foreach (var (item, role) in folders)
            {
                var folderId = files.InsertFolder(id, root, item, role);
                if (sections.Any(s => PathUtil.Same(s, item.Path)))
                    db.Execute("INSERT INTO Section(ProjectId,Name,FolderId) VALUES(?,?,?)", id, Path.GetFileName(item.Path), folderId);
            }
            timeline.Recorded(id, TargetType.Project, id, EventKind.ProjectCreated, name, "项目已创建",
                template is null ? root : $"{root}\n来自模板：{template.Root}" + (skipped > 0 ? $"\n已关闭的文件夹：{skipped}" : ""));
            if (!string.IsNullOrWhiteSpace(generalNotes))
                new NoteService(db, timeline).Add(id, TargetType.Project, id, generalNotes);
        });
        return Get(id);
    }

    /// <summary>The name and folder of a new project, checked against the projects already there.</summary>
    /// <summary>A whole drive holds the Recycle Bin and Windows' own folders, so it cannot be a project.</summary>
    private const string WholeDrive = "项目不能是整个驱动器。请选择驱动器上的文件夹。";

    private (string Name, string Root) CheckNew(string name, string rootPath)
    {
        name = name.Trim();
        if (name.Length == 0) throw new ArgumentException("输入项目名称。");
        if (List().Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("同名项目已存在。");
        if (string.IsNullOrWhiteSpace(rootPath) || !Path.IsPathFullyQualified(rootPath.Trim()))
            throw new ArgumentException("请输入完整的文件夹路径，例如 D:\\Projects\\MyProject。");
        var root = PathUtil.Normalize(rootPath.Trim());
        if (PathUtil.IsDrive(root)) throw new ArgumentException(WholeDrive);
        foreach (var other in List())
            if (PathUtil.Same(other.RootPath, root) || PathUtil.IsUnder(root, other.RootPath) || PathUtil.IsUnder(other.RootPath, root))
                throw new ArgumentException($"此文件夹与项目 \"{other.Name}\" 重叠。");
        return (name, root);
    }

    /// <summary>
    /// Adds a project folder that already exists, exactly as it is: nothing is created, copied or changed on disk.
    /// Its folders and files are found by the first check. A folder called "... Correspondence", "电子邮件" or "邮件"
    /// becomes the mail folder, and its own subfolders the mail sections.
    /// </summary>
    public Project AddExisting(string name, string rootPath, string description = "", string projectType = "工程", string generalNotes = "")
    {
        (name, var root) = CheckNew(name, rootPath);
        if (!Directory.Exists(root)) throw new ArgumentException("未找到该文件夹。请选择已存在的文件夹。");

        // Only the folder names are needed to find the mail folder, so files are not read here.
        var folders = new List<string>();
        try
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true };
            foreach (var folder in new DirectoryInfo(root).EnumerateDirectories("*", options))
                if (folder.LinkTarget is null && !PathUtil.IsIgnored(folder.Name)) folders.Add(Path.GetRelativePath(root, folder.FullName));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ArgumentException("无法读取文件夹：" + e.Message);
        }
        var mail = new TemplatePlan(root, folders, new List<string>()).MailFolder();
        var sections = mail is null ? new List<string>() : folders.Where(f => PathUtil.Same(PathUtil.Parent(f), mail)).ToList();

        long id = 0;
        db.Transaction(() =>
        {
            id = db.Insert("INSERT INTO Project(Name,RootPath,Description,ProjectType,CreatedRecordedAt) VALUES(?,?,?,?,?)",
                name, root, description.Trim(), projectType, DateTime.UtcNow);
            if (mail is not null && DiskReader.Read(Path.Combine(root, mail)) is { IsFolder: true } mailItem)
            {
                files.InsertFolder(id, root, mailItem, FolderRole.Mail);
                foreach (var section in sections)
                    if (DiskReader.Read(Path.Combine(root, section)) is { IsFolder: true } item)
                    {
                        var folderId = files.InsertFolder(id, root, item, FolderRole.Custom);
                        db.Execute("INSERT INTO Section(ProjectId,Name,FolderId) VALUES(?,?,?)", id, Path.GetFileName(item.Path), folderId);
                    }
            }
            timeline.Recorded(id, TargetType.Project, id, EventKind.ProjectCreated, name, "已添加现有项目文件夹",
                mail is null ? root : $"{root}\n邮件文件夹：{mail}");
            if (!string.IsNullOrWhiteSpace(generalNotes))
                new NoteService(db, timeline).Add(id, TargetType.Project, id, generalNotes);
        });
        return Get(id);
    }

    private static void MakeFolder(string path, List<string> created)
    {
        if (Directory.Exists(path)) return; // use it as it is; never overwrite
        Directory.CreateDirectory(path);
        created.Add(path);
    }

    /// <summary>Adds a folder in the app, which also creates it on disk.</summary>
    public Folder AddFolder(long projectId, string parentPath, string name)
    {
        lock (db.FileGate)
        {
            db.NoteFileChange(projectId);
            return AddFolderLocked(projectId, parentPath, name);
        }
    }

    private Folder AddFolderLocked(long projectId, string parentPath, string name)
    {
        var project = Get(projectId);
        name = ItemNames.Check(name);
        var parent = PathUtil.Normalize(parentPath);
        if (!PathUtil.Same(parent, project.RootPath) && !PathUtil.IsUnder(parent, project.RootPath))
            throw new ArgumentException("该文件夹必须位于项目文件夹内。");
        if (!Directory.Exists(parent)) throw new ArgumentException("未找到父文件夹。");
        var path = Path.Combine(parent, name);
        Directory.CreateDirectory(path);
        var existing = files.Folders(projectId).FirstOrDefault(f => f.Status == ItemStatus.Present && PathUtil.Same(f.CurrentPath, path));
        if (existing is not null) return existing;
        long id = 0;
        db.Transaction(() =>
        {
            id = files.InsertFolder(projectId, project.RootPath, DiskReader.Read(path)!, FolderRole.Custom);
            timeline.Recorded(projectId, TargetType.Folder, id, EventKind.FolderAdded, name, "文件夹已添加", path);
        });
        return files.Folder(id);
    }

    /// <summary>Removes the project from the app only. Nothing on disk is touched.</summary>
    public void Remove(long projectId)
    {
        var p = Get(projectId);
        db.Transaction(() =>
        {
            db.Execute("UPDATE Project SET RemovedAt=? WHERE Id=?", DateTime.UtcNow, projectId);
            timeline.Recorded(projectId, TargetType.Project, projectId, EventKind.ProjectRemoved, p.Name, "项目已从应用中移除");
        });
    }

    /// <summary>Points the app at the project folder after it was moved or its drive letter changed.</summary>
    public void LocateRoot(long projectId, string newRoot)
    {
        lock (db.FileGate)
        {
            db.NoteFileChange(projectId);
            LocateRootLocked(projectId, newRoot);
        }
    }

    private void LocateRootLocked(long projectId, string newRoot)
    {
        var project = Get(projectId);
        newRoot = PathUtil.Normalize(newRoot);
        if (PathUtil.IsDrive(newRoot)) throw new ArgumentException(WholeDrive);
        if (!Directory.Exists(newRoot)) throw new ArgumentException("未找到该文件夹。");
        if (List().Any(o => o.Id != projectId && (PathUtil.Same(o.RootPath, newRoot) || PathUtil.IsUnder(newRoot, o.RootPath) || PathUtil.IsUnder(o.RootPath, newRoot))))
            throw new ArgumentException("此文件夹与另一个项目重叠。");
        string Moved(string path) => PathUtil.IsUnder(path, project.RootPath)
            ? Path.Combine(newRoot, Path.GetRelativePath(project.RootPath, path)) : path;
        db.Transaction(() =>
        {
            db.Execute("UPDATE Project SET RootPath=? WHERE Id=?", newRoot, projectId);
            foreach (var f in files.Folders(projectId))
                db.Execute("UPDATE Folder SET CurrentPath=? WHERE Id=?", Moved(f.CurrentPath), f.Id);
            foreach (var f in files.Files(projectId))
                db.Execute("UPDATE TrackedFile SET CurrentPath=? WHERE Id=?", Moved(f.CurrentPath), f.Id);
            db.Execute("UPDATE MatchPrompt SET Status=? WHERE ProjectId=? AND Status=?", PromptStatus.Expired, projectId, PromptStatus.Pending);
            timeline.Recorded(projectId, TargetType.Project, projectId, EventKind.ProjectFolderLocated, project.Name,
                "已定位项目文件夹", $"旧路径：{project.RootPath}\n新路径：{newRoot}");
        });
    }
}
