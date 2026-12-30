using System.Windows.Input;

namespace ProjectFileTracker.Desktop;

/// <summary>
/// Dragging files and folders on the map onto a folder, as in File Explorer: dropped, they move there;
/// with Ctrl held, they are copied. The move and copy are the same as Cut, Copy and Paste: done by Windows,
/// nothing is written over, and notes and history stay with the items. Moving into another project is refused.
/// </summary>
public sealed partial class MapView
{
    private (MapKey Key, Point At, bool Several)? _press; // a press on an item that becomes a drag once the mouse moves
    private List<MapBranch>? _carried;                     // what is being dragged
    private MapBranch? _into;                              // the folder it would go into if dropped now

    private void PressItem(MapKey key, Point at, bool several)
    {
        if (Busy) return;
        _press = (key, at, several);
        _canvas.CaptureMouse();
    }

    /// <summary>Returns true when the mouse move belongs to a press or a drag of items.</summary>
    private bool DragMoved(MouseEventArgs e)
    {
        if (_press is not { } press) return false;
        if (e.LeftButton != MouseButtonState.Pressed) { StopCarry(); return true; }
        var at = e.GetPosition(_canvas);
        if (_carried is null)
        {
            if (Math.Abs(at.X - press.At.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(at.Y - press.At.Y) < SystemParameters.MinimumVerticalDragDistance) return true;
            if (!BeginCarry(press.Key)) { StopCarry(); return true; }
        }
        ScrollNearEdge(e.GetPosition(_scroll));
        CarryOver(_canvas.NodeAt(at), Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
        return true;
    }

    /// <summary>Returns true when letting go of the button ended a press or a drag of items.</summary>
    private bool DragEnded()
    {
        if (_press is not { } press) return false;
        var carried = _carried is not null;
        if (carried) FinishCarry(Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
        else if (press.Several && _canvas.Map.IndexOf(press.Key) is var i and >= 0) Choose(i); // a click, not a drag
        StopCarry();
        return true;
    }

    /// <summary>Ctrl switches between move and copy while dragging; Esc stops the drag.</summary>
    private bool CarryKey(Key key)
    {
        if (_carried is null) return false;
        if (key == Key.Escape)
        {
            StopCarry();
            Said?.Invoke("拖动已取消。");
            return true;
        }
        if (key is Key.LeftCtrl or Key.RightCtrl)
        {
            CarryOver(_canvas.NodeAt(Mouse.GetPosition(_canvas)), Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
            return true;
        }
        return false;
    }

    /// <summary>Starts dragging the picked items, or the pressed one. Projects themselves cannot be dragged.</summary>
    private bool BeginCarry(MapKey pressed)
    {
        if (Busy) return false;
        if (!_picked.Contains(pressed)) Only(pressed);
        var items = Outermost();
        if (items.Count == 0 || items.Any(b => b.IsProject || !OnDisk(b))) return false;
        _carried = items;
        Hint("拖到文件夹上即可移动到那里。按住 Ctrl 可复制。Esc 取消。", true);
        return true;
    }

    /// <summary>Shows where a drop would go. Returns the line shown at the bottom of the window.</summary>
    private string CarryOver(int i, bool copy)
    {
        if (_carried is not { } items) return "";
        var (target, why) = DropInto(i, items, copy);
        _into = target;
        _canvas.DropTarget = target is null ? -1 : i;
        _canvas.Cursor = target is null ? Cursors.No : Cursors.Hand;
        var what = items.Count == 1 ? items[0].Entry.Name : $"{items.Count} 项";
        var line = target is not null ? $"{(copy ? "Copy" : "Move"} {what} 至 {target.Entry.Name}" : why;
        Hint(line + (target is null ? "" : "   ·   Ctrl 复制，Esc 取消"), true);
        return line;
    }

    /// <summary>The folder a drop on node <paramref name="i"/> goes into, or null and the reason it cannot.</summary>
    private (MapBranch? Target, string Why) DropInto(int i, List<MapBranch> items, bool copy)
    {
        if (i < 0) return (null, "放到文件夹上。");
        var target = _canvas.Map.Nodes[i].Branch;
        if (!target.Entry.IsFolder || !OnDisk(target)) return (null, "放到文件夹上。");
        var folder = target.Entry.FullPath;
        foreach (var b in items)
        {
            if (b.Entry.IsFolder && (PathUtil.Same(b.Entry.FullPath, folder) || PathUtil.IsUnder(folder, b.Entry.FullPath)))
                return (null, "文件夹不能放入自身内部。");
        }
        if (copy) return (target, "");
        if (items.Any(b => b.ProjectId != target.ProjectId))
            return (null, "不允许移动到其他项目：备注属于单个项目。按住 Ctrl 复制。");
        if (items.All(b => PathUtil.Same(PathUtil.Parent(b.Entry.FullPath), folder))) return (null, "已在此文件夹中。");
        return (target, "");
    }

    /// <summary>Moves or copies what was dragged into the folder under the mouse.</summary>
    private void FinishCarry(bool copy)
    {
        if (_carried is not { } items || _into is not { } target) return;
        var sources = items.Select(b => b.Entry.FullPath).ToList();
        var project = target.ProjectId;
        var folder = target.Entry.FullPath;
        var t = _session.Tracker;
        var disk = Disk();
        PasteResult? result = null;
        _open.Add(project);
        if (target.Entry.Id is { } id && !target.IsProject) _fold.Closed.Remove(id); // show what arrived
        StopCarry();
        Run(copy ? "正在复制…" : "正在移动…", project, () =>
        {
            result = t.Actions.Paste(project, folder, sources, !copy, disk);
            // A move is recorded as it is done; a copy is new and needs a look at the disk to be on the map straight away.
            if (copy && result.Pasted.Count > 0) t.Scans.Scan(project, false);
        }, () =>
        {
            if (result is null) return;
            if (result.Pasted.Count > 0) SelectPath(project, result.Pasted[0]);
            var done = result.Pasted.Count == 1 ? Path.GetFileName(result.Pasted[0]) : $"{result.Pasted.Count} 项";
            if (result.Pasted.Count > 0) Said?.Invoke($"{(copy ? "Copied" : "Moved"} {done} 至 {target.Entry.Name}。");
            if (result.Problems.Count > 0)
                Ui.Info((copy ? "并非所有内容都已复制：\n\n" : "并非所有内容都已移动：\n\n") + string.Join("\n", result.Problems.Take(8)));
        });
    }

    private void StopCarry()
    {
        var was = _press is not null;
        _press = null;
        _carried = null;
        _into = null;
        _canvas.DropTarget = -1;
        if (!was) return;
        Hint(HintText, false);
        _canvas.Cursor = null;
        if (_canvas.IsMouseCaptured) _canvas.ReleaseMouseCapture();
    }

    /// <summary>The line under the map: while dragging it says, in the accent colour, where a drop would go.</summary>
    private void Hint(string text, bool dragging)
    {
        _hint.Text = text;
        _hint.Foreground = Ui.Colour(dragging ? "AccentDark" : "Faint");
        _hint.FontWeight = dragging ? FontWeights.SemiBold : FontWeights.Normal;
    }

    /// <summary>Scrolls the map while an item is dragged near its edge, so that any folder can be reached.</summary>
    private void ScrollNearEdge(Point p)
    {
        const double edge = 36, step = 14;
        if (p.X < edge) _scroll.ScrollToHorizontalOffset(_scroll.HorizontalOffset - step);
        else if (p.X > _scroll.ViewportWidth - edge) _scroll.ScrollToHorizontalOffset(_scroll.HorizontalOffset + step);
        if (p.Y < edge) _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset - step);
        else if (p.Y > _scroll.ViewportHeight - edge) _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset + step);
    }
}
