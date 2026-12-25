using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

// Read only the stable channel. Neither URLs nor paths come from release notes.
internal sealed partial class ReleaseUpdater {
    internal const string Releases = "https://github.com/exfeitu/MihomoAIRoute/releases/";
    internal static readonly string[] Files = {
        "MihomoAIRoute.exe", "airoute.exe", "engine.cjs", "node.exe",
        "LICENSE.txt", "node-LICENSE.txt", "yaml-LICENSE.txt", "README.md"
    };
    const int MaxZip = 128 * 1024 * 1024, MaxExpanded = 384 * 1024 * 1024;
    readonly string root;
    readonly Action<string> report;
    internal readonly Version Current;

    internal ReleaseUpdater(string directory, Action<string> progress) {
        root = directory;
        report = progress;
        Current = InstalledVersion(root);
    }

    static Version InstalledVersion(string folder) {
        Version found = null;
        foreach (string name in Files.Take(2)) {
            string path = Path.Combine(folder, name);
            if (!File.Exists(path)) throw new IOException("请把升级工具放到含 MihomoAIRoute.exe 和 airoute.exe 的安装目录中再运行。");
            var info = FileVersionInfo.GetVersionInfo(path);
            Version v;
            if ((info.ProductName != ProductInfo.LegacyName && info.ProductName != ProductInfo.DisplayName) ||
                !Version.TryParse(info.ProductVersion, out v) ||
                (found != null && v != found)) throw new InvalidDataException("主程序和 CLI 的产品名或版本不匹配。");
            found = v;
        }
        return found;
    }

    static HttpWebResponse Request(Uri uri, string method, CancellationToken cancel) {
        cancel.ThrowIfCancellationRequested();
        if (uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || uri.UserInfo.Length != 0 ||
            (uri.Host != "github.com" && uri.Host != "release-assets.githubusercontent.com" &&
             uri.Host != "objects.githubusercontent.com"))
            throw new InvalidDataException("更新地址不属于 GitHub。");
        var req = (HttpWebRequest)WebRequest.Create(uri);
        req.UserAgent = "MihomoAIRoute-Updater";
        req.Method = method;
        req.AllowAutoRedirect = false;
        req.Timeout = 20000;
        req.ReadWriteTimeout = 30000;
        req.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
        try {
            using (cancel.Register(req.Abort)) return (HttpWebResponse)req.GetResponse();
        }
        catch (WebException ex) {
            if (ex.Response != null) ex.Response.Close();
            throw;
        }
    }

    internal static Version ParseRelease(string url) {
        var match = Regex.Match(url ?? "", @"\A" + Regex.Escape(Releases) + @"tag/v([0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5})\z");
        Version v;
        if (!match.Success || !Version.TryParse(match.Groups[1].Value, out v) || v.ToString() != match.Groups[1].Value)
            throw new InvalidDataException("GitHub 未返回可识别的正式版本。");
        return v;
    }

    // 从 GitHub 的 latest 重定向读取正式版本标签，用户不需要安装 GitHub CLI。
    internal static Version Latest(CancellationToken cancel = default(CancellationToken)) {
        using (var r = Request(new Uri(Releases + "latest"), "HEAD", cancel)) return ParseRelease(r.Headers["Location"]);
    }

    void Download(Version version, string name, Stream output, int limit, CancellationToken cancel) {
        var url = new Uri(Releases + "download/v" + version + "/" + name);
        var timer = Stopwatch.StartNew();
        for (int i = 0; i < 5; i++) {
            using (var r = Request(url, "GET", cancel))
            using (cancel.Register(r.Close)) {
                cancel.ThrowIfCancellationRequested();
                if ((int)r.StatusCode >= 300 && (int)r.StatusCode < 400 && r.Headers["Location"] != null) {
                    url = new Uri(url, r.Headers["Location"]);
                    continue;
                }
                if (r.StatusCode != HttpStatusCode.OK || r.ContentLength > limit)
                    throw new InvalidDataException("下载文件大小或状态异常。");
                using (var input = r.GetResponseStream()) {
                    var buf = new byte[65536];
                    int count, total = 0, last = -1;
                    while ((count = input.Read(buf, 0, buf.Length)) > 0) {
                        cancel.ThrowIfCancellationRequested();
                        total += count;
                        if (total > limit || timer.Elapsed.TotalMinutes > 10) throw new IOException("下载超过大小或时间限制。");
                        output.Write(buf, 0, count);
                        if (limit == MaxZip && total / 524288 != last) {
                            last = total / 524288;
                            report("正在下载 v" + version + "   " + Theme.FormatBytes(total) +
                                (r.ContentLength > 0 ? " / " + Theme.FormatBytes(r.ContentLength) : ""));
                        }
                    }
                    if (total == 0 || (r.ContentLength >= 0 && total != r.ContentLength)) throw new IOException("下载不完整。");
                }
                return;
            }
        }
        throw new IOException("下载重定向次数过多。");
    }

    internal static string ArchiveName(Version version) {
        return "MihomoAIRoute-v" + version + "-win-x64.zip";
    }

    // 先对照发布清单校验压缩包，再按固定文件名解压。清单与安装包来自同一发布页，校验和只能核对文件完整性。
    internal static void Extract(Stream package, string checksums, string destination, Version version) {
        string hash;
        using (var sha = SHA256.Create()) hash = BitConverter.ToString(sha.ComputeHash(package)).Replace("-", "").ToLowerInvariant();
        string exact = hash + "  " + ArchiveName(version);
        if (!checksums.Split('\n').Select(line => line.TrimEnd('\r')).Contains(exact))
            throw new InvalidDataException("SHA-256 校验失败，已取消安装。");
        package.Position = 0;
        using (var zip = new ZipArchive(package, ZipArchiveMode.Read, true)) {
            if (zip.Entries.Count != Files.Length || Files.Any(name => zip.GetEntry(name) == null))
                throw new InvalidDataException("安装包文件清单不匹配，请从发布页手动更新。");
            var bytes = new byte[65536];
            int remaining = MaxExpanded;
            foreach (var name in Files) {
                var entry = zip.GetEntry(name);
                if (entry.Length <= 0 || entry.Length > remaining) throw new InvalidDataException("安装包文件大小异常。");
                using (var input = entry.Open())
                using (var output = new FileStream(Path.Combine(destination, name), FileMode.CreateNew)) {
                    int n;
                    while ((n = input.Read(bytes, 0, bytes.Length)) != 0) {
                        remaining -= n;
                        if (remaining < 0) throw new InvalidDataException("解压内容超出限制。");
                        output.Write(bytes, 0, n);
                    }
                    if (output.Length != entry.Length) throw new InvalidDataException("解压不完整。");
                }
            }
        }
        if (InstalledVersion(destination) != version) throw new InvalidDataException("安装包版本与发布标签不符。");
    }

    // 先在暂存目录完成下载和校验。只有 Apply 会让旧进程退出并替换文件。
    internal void Install(Version version, CancellationToken cancel = default(CancellationToken)) {
        if (version <= Current) throw new InvalidOperationException("只允许安装更新的正式版。");
        var stage = Path.Combine(root, "updates", "stage-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        var zipPath = Path.Combine(stage, ArchiveName(version));
        try {
            using (var sums = new MemoryStream())
            using (var zip = new FileStream(zipPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None)) {
                Download(version, "SHA256SUMS.txt", sums, 8192, cancel);
                Download(version, ArchiveName(version), zip, MaxZip, cancel);
                cancel.ThrowIfCancellationRequested();
                report("正在核对 SHA-256、文件清单和版本…");
                zip.Position = 0;
                Extract(zip, Encoding.ASCII.GetString(sums.ToArray()), stage, version);
            }
            cancel.ThrowIfCancellationRequested();
            Apply(stage, version, cancel);
        } finally {
            try {
                foreach (string file in Files) File.Delete(Path.Combine(stage, file));
                File.Delete(zipPath);
                Directory.Delete(stage);
            } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
