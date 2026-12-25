using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;

internal static class UpdateLauncher {
    // The helper must live outside the files it replaces. Ship it inside the
    // application so a portable installation never depends on a separate download.
    internal static void Open(Form owner) {
        try {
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
            Process.Start(new ProcessStartInfo(helper, Theme.Dark ? "--embedded --dark" : "--embedded") {
                UseShellExecute = false, WorkingDirectory = folder
            });
        } catch (Exception e) {
            Sheet.Tell(owner, "无法打开更新工具", "请确认安装目录可写，并关闭其他更新窗口。\r\n" + e.Message);
        }
    }
}
