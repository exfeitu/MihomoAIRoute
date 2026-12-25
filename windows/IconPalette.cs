using System;
using System.Drawing;
using System.IO;
using System.Web.Script.Serialization;

// 主程序和更新器都从各自的程序集读取同一份清单。只有构建脚本需要知道具体色值。
internal sealed class IconPalette {
    public string id;
    public string label;
    internal static readonly IconPalette[] All = ReadManifest();
    const string FileName = "icon-color.txt";

    static IconPalette[] ReadManifest() {
        using (var stream = typeof(IconPalette).Assembly.GetManifestResourceStream("icon-colors.json"))
        using (var reader = new StreamReader(stream))
            return new JavaScriptSerializer().Deserialize<IconPalette[]>(reader.ReadToEnd());
    }

    // 首次启动、旧版配色失效或设置不可读时都用第一项。用户文件只能选择内嵌图标。
    internal static IconPalette Load(string home) {
        try {
            string key = File.ReadAllText(Path.Combine(home, FileName)).Trim();
            foreach (var color in All)
                if (color.id == key) return color;
        } catch (IOException) {
        } catch (UnauthorizedAccessException) { }
        return All[0];
    }

    // 图标在后台启动前就要显示，所以偏好独立存放，不依赖流量账本或订阅。
    internal void Save(string home) {
        Directory.CreateDirectory(home);
        string file = Path.Combine(home, FileName);
        string temp = file + "." + Guid.NewGuid().ToString("N");
        try {
            File.WriteAllText(temp, id);
            if (File.Exists(file)) File.Replace(temp, file, null);
            else File.Move(temp, file);
        } finally {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    // 每处按实际设备像素取对应的 ICO 帧，由使用方在替换或关闭时释放。
    internal Icon CreateIcon(Size size) {
        string name = this == All[0] ? "tray.ico" : "icons/" + id + ".ico";
        using (var stream = typeof(IconPalette).Assembly.GetManifestResourceStream(name))
            return new Icon(stream, size);
    }
}
