using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Microsoft.Win32;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

// 只有托盘进程投递通知。后台只发标题和正文，不选择图标或应用身份。
internal sealed class TrayNotifications {
    internal const string AppId = "Exfeitu.ClashAIRoute";
    readonly string home, id;
    internal TrayNotifications(string home, string id = AppId) {
        this.home = home;
        this.id = id;
    }

    internal string Registration { get { return @"Software\Classes\AppUserModelId\" + id; } }

    // 文件名包含图像摘要。切换颜色或升级图稿后，Windows 不会继续复用旧路径的缓存。
    internal string LogoPath(IconPalette color) {
        var bytes = color.NotificationPng();
        string fingerprint;
        using (var hash = SHA256.Create())
            fingerprint = BitConverter.ToString(hash.ComputeHash(bytes), 0, 12).Replace("-", "");
        string directory = Path.Combine(home, "notification-icons");
        Directory.CreateDirectory(directory);
        string file = Path.Combine(directory, color.id + "-" + fingerprint + ".png");
        if (File.Exists(file) && File.ReadAllBytes(file).SequenceEqual(bytes)) return file;
        string temp = file + "." + Guid.NewGuid().ToString("N");
        try {
            File.WriteAllBytes(temp, bytes);
            if (File.Exists(file)) File.Replace(temp, file, null);
            else File.Move(temp, file);
        } finally { if (File.Exists(temp)) File.Delete(temp); }
        return file;
    }

    internal string Register(IconPalette color) {
        string logo = LogoPath(color);
        using (var key = Registry.CurrentUser.CreateSubKey(Registration)) {
            key.SetValue("DisplayName", ProductInfo.DisplayName);
            key.SetValue("IconUri", logo);
            key.SetValue("IconBackgroundColor", "transparent");
        }
        return logo;
    }

    // 未发过通知的用户不需要预注册。也不提前写入空数据目录，以免干扰首次启动。
    internal void Refresh(IconPalette color) {
        try {
            using (var key = Registry.CurrentUser.OpenSubKey(Registration))
                if (key == null) return;
            Register(color);
        } catch (Exception e) { System.Diagnostics.Trace.WriteLine(e.GetType().Name); }
    }

    internal static XmlDocument Content(string logo, string title, string body) {
        var xml = new XmlDocument();
        xml.LoadXml("<toast><visual><binding template='ToastGeneric'>" +
            "<image placement='appLogoOverride'/><text/><text/></binding></visual></toast>");
        ((XmlElement)xml.GetElementsByTagName("image")[0]).SetAttribute("src", new Uri(logo).AbsoluteUri);
        var texts = xml.GetElementsByTagName("text");
        texts[0].InnerText = title;
        texts[1].InnerText = body;
        return xml;
    }

    internal bool Show(IconPalette color, string title, string body, bool quiet = false) {
        try {
            var logo = Register(color);
            var notifier = ToastNotificationManager.CreateToastNotifier(id);
            // 新注册的应用在首次投递前读取 Setting 可能报 0x80070490。
            // 直接交给 Windows 投递，由系统执行用户的通知和免打扰设置。
            var content = Content(logo, title, body);
            if (quiet) {
                var audio = content.CreateElement("audio");
                audio.SetAttribute("silent", "true");
                content.DocumentElement.AppendChild(audio);
            }
            var toast = new ToastNotification(content) { SuppressPopup = quiet };
            notifier.Show(toast);
            return true;
        } catch (Exception e) {
            // 组策略、只读目录或系统通知服务异常不能中断监测，也不记录通知正文。
            System.Diagnostics.Trace.WriteLine(e.GetType().Name);
            return false;
        }
    }
}
