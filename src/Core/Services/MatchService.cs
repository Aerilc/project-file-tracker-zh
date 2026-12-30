namespace ProjectFileTracker.Core.Services;

/// <summary>The user's answers to match questions.</summary>
public sealed class MatchService(SqliteConnection db, TimelineService timeline, FileService files, ScanService scans)
{
    public List<MatchPromptRow> Pending(long projectId) =>
        scans.Prompts(projectId).Where(p => p.Status == PromptStatus.Pending).ToList();

    /// <summary>"同一文件，关联它".</summary>
    public void Confirm(long promptId)
    {
        var projectId = db.Query("SELECT ProjectId FROM MatchPrompt WHERE Id=?", r => r.Long("ProjectId"), promptId).Single();
        lock (db.FileGate)
        {
            db.NoteFileChange(projectId);
            var prompt = Pending(projectId).FirstOrDefault(p => p.Id == promptId)
                ?? throw new InvalidOperationException("此问题已回答或已过期。");
            var disk = DiskReader.Read(prompt.CandidatePath);
            if (disk is null || disk.IsFolder != prompt.IsFolder || disk.Identity.FileId != prompt.CandidateFileId)
                throw new InvalidOperationException("该项已不在那里。列表将刷新。");
            var sha = disk.IsFolder ? null : DiskReader.TryHash(disk);
            if (!disk.IsFolder && sha is null && !disk.CloudOnly)
                throw new InvalidOperationException("该文件正在使用中。关闭它后重试。");

            var root = db.Query("SELECT RootPath FROM Project WHERE Id=?", r => r.Text("RootPath"), projectId).Single();
            var oldPath = prompt.IsFolder ? files.Folder(prompt.MissingId).CurrentPath : files.File(prompt.MissingId).CurrentPath;
            db.Transaction(() =>
            {
                if (prompt.IsFolder) files.UpdateFolder(prompt.MissingId, root, disk);
                else files.UpdateFile(prompt.MissingId, disk, sha);
                var now = DateTime.UtcNow;
                db.Execute("UPDATE MatchPrompt SET Status=?,ResolvedAt=? WHERE Id=?", PromptStatus.Confirmed, now, promptId);
                db.Execute("UPDATE MatchPrompt SET Status=?,ResolvedAt=? WHERE Status=? AND ProjectId=? AND ((IsFolder=? AND MissingId=?) OR CandidatePath=?)",
                    PromptStatus.Expired, now, PromptStatus.Pending, projectId, prompt.IsFolder, prompt.MissingId, prompt.CandidatePath);
                timeline.Recorded(projectId, prompt.IsFolder ? TargetType.Folder : TargetType.File, prompt.MissingId, EventKind.MatchConfirmed,
                    Path.GetFileName(prompt.CandidatePath), "匹配已确认", $"旧路径：{oldPath}\n新路径：{prompt.CandidatePath}");
            });
        }
        scans.Scan(projectId);
    }

    /// <summary>"不是同一项，保留“缺失”". Applies to every candidate listed for that missing item.</summary>
    public void Reject(long projectId, bool isFolder, long missingId)
    {
        lock (db.FileGate)
        {
            db.NoteFileChange(projectId);
            var rows = Pending(projectId).Where(p => p.IsFolder == isFolder && p.MissingId == missingId).ToList();
            if (rows.Count == 0) return;
            var oldPath = isFolder ? files.Folder(missingId).CurrentPath : files.File(missingId).CurrentPath;
            db.Transaction(() =>
            {
                foreach (var p in rows)
                    db.Execute("UPDATE MatchPrompt SET Status=?,ResolvedAt=? WHERE Id=?", PromptStatus.Rejected, DateTime.UtcNow, p.Id);
                timeline.Recorded(projectId, isFolder ? TargetType.Folder : TargetType.File, missingId, EventKind.MatchRejected,
                    Path.GetFileName(oldPath), "已拒绝匹配", string.Join("\n", rows.Select(p => p.CandidatePath)));
            });
        }
        scans.Scan(projectId);
    }
}
