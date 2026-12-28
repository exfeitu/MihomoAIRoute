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

    string ResourceName { get { return this == All[0] ? "tray.ico" : "icons/" + id + ".ico"; } }

    // Windows 通知只接受图片路径。复用构建时已放进 ICO 的透明 PNG 帧，避免二次缩放。
    internal byte[] NotificationPng() {
        using (var stream = typeof(IconPalette).Assembly.GetManifestResourceStream(ResourceName))
        using (var reader = new BinaryReader(stream)) {
            stream.Position = 4;
            int count = reader.ReadUInt16();
            for (int i = 0; i < count; i++) {
                stream.Position = 6 + 16 * i;
                if (reader.ReadByte() != 128 || reader.ReadByte() != 128) continue;
                stream.Position += 6;
                int length = reader.ReadInt32();
                stream.Position = reader.ReadUInt32();
                return reader.ReadBytes(length);
            }
            throw new InvalidDataException("缺少 128 像素通知图标。");
        }
    }

    // 每处按实际设备像素取对应的 ICO 帧，由使用方在替换或关闭时释放。
    internal Icon CreateIcon(Size size) {
        using (var stream = typeof(IconPalette).Assembly.GetManifestResourceStream(ResourceName))
            return new Icon(stream, size);
    }
}
