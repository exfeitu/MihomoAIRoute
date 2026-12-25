using System;
using System.IO;
using System.Linq;
using Microsoft.Win32;

// 启动项属于当前 Windows 用户。程序和「监测设置」共用同一条命令，登录时只显示托盘图标。
internal sealed class LoginStartup {
    const string Name = "MihomoAIRoute";
    const string Initialized = "LoginStartupInitialized";
    readonly string command, runKey, preferencesKey;

    internal LoginStartup(string executable,
        string runKey = @"Software\Microsoft\Windows\CurrentVersion\Run",
        string preferencesKey = @"Software\MihomoAIRoute") {
        command = "\"" + executable + "\" --tray";
        this.runKey = runKey;
        this.preferencesKey = preferencesKey;
    }

    object ReadCommand() {
        using (var key = Registry.CurrentUser.OpenSubKey(runKey))
            return key == null ? null : key.GetValue(Name);
    }

    // ZIP 没有安装步骤。必须在后台创建账本和计划文件之前识别首次启动。
    // 旧版没有记录用户是否主动关闭过自启，升级时保留原状。也不抢占其他便携副本的启动项。
    internal void ApplyFirstRunDefault(string home) {
        if (Directory.Exists(home) && Directory.EnumerateFileSystemEntries(home).Any()) return;
        using (var key = Registry.CurrentUser.OpenSubKey(preferencesKey))
            if (key != null && key.GetValue(Initialized) != null) return;
        if (ReadCommand() == null) Enabled = true;
    }

    internal bool Enabled {
        get { return String.Equals(ReadCommand() as string, command, StringComparison.OrdinalIgnoreCase); }
        set {
            // 只记「已处理」，实际开关始终读取 Windows。关闭后即使重建 data 也不会再次默认开启。
            using (var prefs = Registry.CurrentUser.CreateSubKey(preferencesKey))
                prefs.SetValue(Initialized, 1, RegistryValueKind.DWord);
            using (var key = Registry.CurrentUser.CreateSubKey(runKey)) {
                if (value) key.SetValue(Name, command, RegistryValueKind.String);
                else if (Enabled) key.DeleteValue(Name, false);
            }
        }
    }

    internal static bool IsAccessError(Exception ex) {
        return ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException;
    }
}
