using System.Diagnostics;
using System.Threading;

namespace ProjectFileTracker.Desktop;

public static class Program
{
    private const string SingleInstance = "ProjectFileTracker.SingleInstance";

    [STAThread]
    public static void Main(string[] args)
    {
        // Until the main window is open, closing a setup window must not end the app.
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources = (ResourceDictionary)Application.LoadComponent(
            new Uri("/ProjectFileTracker;component/Theme.xaml", UriKind.Relative));
        Themes.Start(ThemeChoice.Windows);
        // What goes wrong is written to a small file beside the database.
        ErrorLog.Start(Path.GetDirectoryName(Tracker.DefaultDatabaseFile));
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (e.ExceptionObject is Exception x) ErrorLog.Write("应用已停止", x); };
        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, e) => ErrorLog.Write("后台工作", e.Exception);
        app.DispatcherUnhandledException += (_, e) => { Ui.Error(e.Exception); e.Handled = true; };

        var installer = new Installer();
        try
        {
            if (args.Contains("--uninstall", StringComparer.OrdinalIgnoreCase)) { Uninstall(installer); return; }
            // A copy that is not the installed one (a new build, say) offers to install itself first.
            if (!installer.IsThisInstalled() && !args.Contains("--no-setup", StringComparer.OrdinalIgnoreCase) && !Offer(installer)) return;
        }
        catch (Exception e)
        {
            Ui.Error(e);
            return;
        }

        using var single = new Mutex(true, SingleInstance, out var first);
        if (!first)
        {
            MessageBox.Show("Project File Tracker 已经打开。", Ui.AppName);
            return;
        }
        app.ShutdownMode = ShutdownMode.OnMainWindowClose;
        try
        {
            using var tracker = new Tracker(Tracker.DefaultDatabaseFile);
            Themes.Choose(tracker.Theme);
            string? backupProblem = null;
            try { BackupService.Backup(tracker); }
            catch (Exception e)
            {
                ErrorLog.Write("备份", e);
                backupProblem = "备份失败：" + e.Message;
            }
            using var watch = new WatchService(tracker);
            app.Run(new MainWindow(tracker, watch, backupProblem));
        }
        catch (Exception e)
        {
            Ui.Error(e);
        }
    }

    /// <summary>
    /// Offers to install this copy. Returns true to go on and open the app from here, false when the installed
    /// copy was started instead or the user cancelled.
    /// </summary>
    private static bool Offer(Installer installer)
    {
        var dialog = SetupDialog(installer, out var projects, out var desktop);
        dialog.ShowInTaskbar = true;
        dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var installed = dialog.Run(() =>
        {
            if (Mutex.TryOpenExisting(SingleInstance, out var open))
            {
                open.Dispose();
                throw new ArgumentException("Project File Tracker 正在运行。请关闭它，然后重新安装。");
            }
            installer.Install(Path.GetDirectoryName(Environment.ProcessPath!)!, projects.Text, desktop.IsChecked == true);
        }, "安装", "免安装运行");
        if (dialog.OtherChosen) return true;
        if (!installed) return false;
        Process.Start(new ProcessStartInfo(installer.Exe) { UseShellExecute = true, WorkingDirectory = installer.Folder });
        return false;
    }

    /// <summary>The install window. Public so that the screen checks can show it.</summary>
    public static FormDialog SetupDialog(Installer installer, out TextBox projects, out CheckBox desktop)
    {
        var before = installer.InstalledVersion;
        var dialog = new FormDialog(before is null ? $"安装 {Ui.AppName}" : $"更新 {Ui.AppName}", 560);
        dialog.AddHint(before is null
            ? $"像其他软件一样，在此电脑上安装 {Ui.AppName} {Ui.Version}。它仅为你安装，因此无需管理员权限。"
            : before == Ui.Version
                ? $"{Ui.AppName} {before} 已安装。再次安装可修复它。"
                : $"已安装 {Ui.AppName} {before}。将安装 {Ui.Version} 取而代之。您的项目、备注和历史记录将保留。");
        dialog.AddHint("程序文件夹：\n" + installer.Folder);
        projects = dialog.AddFolderPath("项目文件夹", installer.ProjectsFolder());
        dialog.AddHint("新项目在此文件夹中创建。从现有文件夹打开的项目保留原位置。 " +
                       "之后可在“新建”下选择\"项目文件夹\"进行更改。");
        dialog.AddHint("将添加一个开始菜单项。可从 Windows 设置的“应用”中卸载。卸载会保留你的项目文件夹 " +
                       "以及应用的备注和历史记录。");
        desktop = dialog.AddCheck("在桌面上添加快捷方式", true);
        return dialog;
    }

    private static void Uninstall(Installer installer)
    {
        if (Mutex.TryOpenExisting(SingleInstance, out var open))
        {
            open.Dispose();
            Ui.Info("Project File Tracker 正在运行。请关闭它，然后重新卸载。");
            return;
        }
        if (!Ui.Ask($"卸载 {Ui.AppName}？\n\n您的项目文件夹和文件不会受影响。该应用的备注、历史记录和设置 " +
                    $"保存在\n{installer.DataFolder}\n中，因此如果您再次安装该应用，它们会恢复。")) return;
        installer.Uninstall();
        if (installer.IsThisInstalled()) installer.RemoveFilesAfterExit();
        else installer.RemoveFiles();
        Ui.Info($"{Ui.AppName} 已卸载。");
    }
}
