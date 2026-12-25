using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;

internal static class UpdateLauncher {
    static Process active;
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr handle);

    // Windows 会占用正在运行的程序文件。先把内嵌更新器释放到独立目录，主程序退出后它仍能继续安装。
    internal static void Open(Form owner) {
        try {
            // 两个入口共用一个更新窗口。只有用户主动点击才激活它，关闭后不自动重开。
            if (active != null) {
                active.Refresh();
                if (!active.HasExited) {
                    var handle = active.MainWindowHandle;
                    if (handle != IntPtr.Zero) SetForegroundWindow(handle);
                    return;
                }
                active.Dispose();
                active = null;
            }
            string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "updates", "helper-" + Application.ProductVersion);
            Directory.CreateDirectory(folder);
            string helper = Path.Combine(folder, "MihomoUpdate.exe");
            string temp = helper + "." + Guid.NewGuid().ToString("N");
            try {
                using (var stream = typeof(UpdateLauncher).Assembly.GetManifestResourceStream("MihomoUpdate.exe"))
                using (var copy = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
                    stream.CopyTo(copy);
                if (File.Exists(helper)) File.Replace(temp, helper, null);
                else File.Move(temp, helper);
            } finally { if (File.Exists(temp)) File.Delete(temp); }
            active = Process.Start(new ProcessStartInfo(helper, Theme.Dark ? "--embedded --dark" : "--embedded") {
                UseShellExecute = false, WorkingDirectory = folder
            });
        } catch (Exception e) {
            Sheet.Tell(owner, "无法打开更新工具", "请确认安装目录可写，并关闭其他更新窗口。\r\n" + e.Message);
        }
    }
}
