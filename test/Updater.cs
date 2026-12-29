using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;

[assembly: AssemblyProduct("Mihomo AI Route")]
[assembly: AssemblyInformationalVersion("0.0.0")]

internal static class UpdaterTest {
    static void Require(bool condition, string message) {
        if (!condition) throw new Exception(message);
    }

    static void Invalid(Action test) {
        try { test(); } catch (InvalidDataException) { return; }
        throw new Exception("Invalid update accepted");
    }

    static string Sum(byte[] bytes, Version version) {
        using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant() +
            "  " + ReleaseUpdater.ArchiveName(version) + "\r\n";
    }

    static byte[] Package(bool unexpected) {
        using (var stream = new MemoryStream()) {
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true)) {
                foreach (var name in ReleaseUpdater.Files) {
                    using (var dest = zip.CreateEntry(name).Open()) {
                        if (name == "airoute.exe" || name == "MihomoAIRoute.exe") {
                            using (var input = File.OpenRead(Path.Combine("dist", name))) input.CopyTo(dest);
                        } else dest.WriteByte(42);
                    }
                }
                if (unexpected) zip.CreateEntry("../data/state.json");
            }
            return stream.ToArray();
        }
    }

    static int Main(string[] args) {
        // This same test assembly serves as the old, stopped installation's CLI.
        if (args.Length == 2 && args[1] == "--json") {
            Console.WriteLine("{\"state\":\"stopped\"}");
            return args[0] == "status" ? 0 : 1;
        }
        try {
            string home = Path.GetFullPath(args[0]);
            string dist = Path.GetFullPath("dist");
            string license = File.ReadAllText(Path.Combine(dist, "LICENSE.txt"));
            foreach (string name in new[]{"LICENSE","node_modules/croner/LICENSE","node_modules/flag-icons/LICENSE","THIRD_PARTY_NOTICES.md"})
                Require(license.Contains(File.ReadAllText(name)), "Missing license " + name);
            Require(File.ReadAllText(Path.Combine(dist,"yaml-LICENSE.txt")) == File.ReadAllText("node_modules/yaml/LICENSE"), "yaml license mismatch");
            foreach(string item in new[]{"QuickJS","rquickjs","rusqlite","SQLite","windows-sys"})
                Require(File.ReadAllText(Path.Combine(dist,"node-LICENSE.txt")).Contains(item), "Missing native notice "+item);
            foreach(string exe in new[]{"MihomoAIRoute.exe","node.exe","airoute.exe","MihomoUpdate.exe"}) {
                byte[] pe = File.ReadAllBytes(Path.Combine(dist,exe));
                int optional = BitConverter.ToInt32(pe,60)+24;
                Require(BitConverter.ToUInt16(pe,optional)==0x20b && BitConverter.ToInt64(pe,optional+112+14*8)==0,"Expected native x64 executable "+exe);
                Require(System.Text.Encoding.UTF8.GetString(pe).Contains(File.ReadAllText("LICENSE")),"Embedded license mismatch "+exe);
            }
            Console.WriteLine("Distribution licenses verified");
            var version = Version.Parse(System.Diagnostics.FileVersionInfo.GetVersionInfo(Path.Combine(dist,"airoute.exe")).ProductVersion);
            var source = Assembly.GetExecutingAssembly().Location;
            var data = Directory.CreateDirectory(Path.Combine(home, "data")).FullName;
            var state = Path.Combine(data, "state.json");
            File.WriteAllText(state, "keep");
            foreach (var name in ReleaseUpdater.Files) File.Copy(source, Path.Combine(home, name));
            var old = new ReleaseUpdater(home, Console.WriteLine);
            Require(old.Current == new Version(0,0,0), "test version");
            string prefix = ReleaseUpdater.Releases + "tag/v";
            Require(ReleaseUpdater.ParseRelease(prefix + "0.10.0") > new Version(0,9,9), "numeric versions");
            Invalid(() => ReleaseUpdater.ParseRelease(prefix + "0.7.0-beta"));
            Invalid(() => ReleaseUpdater.ParseRelease("https://example.org/tag/v0.7.0"));
            bool refused = false;
            try { old.Install(old.Current); } catch (InvalidOperationException) { refused = true; }
            Require(refused, "same version reinstalled");

            string stage = Directory.CreateDirectory(Path.Combine(home, "stage")).FullName;
            var bytes = Package(false);
            var unsafeZip = Package(true);
            Invalid(() => ReleaseUpdater.Extract(new MemoryStream(bytes), "wrong", stage, version));
            Invalid(() => ReleaseUpdater.Extract(new MemoryStream(unsafeZip), Sum(unsafeZip,version), stage, version));
            Require(!Directory.EnumerateFiles(stage).Any() && File.ReadAllText(state) == "keep", "unexpected file written");
            ReleaseUpdater.Extract(new MemoryStream(bytes), Sum(bytes,version), stage, version);
            // 关闭时已完成校验，尚未停机，安装文件必须保持原样。
            bool cancelled = false;
            try { old.Apply(stage, version, new System.Threading.CancellationToken(true)); }
            catch (OperationCanceledException) { cancelled = true; }
            Require(cancelled && !Directory.Exists(Path.Combine(home,"updates")) &&
                new ReleaseUpdater(home,Console.WriteLine).Current == old.Current, "cancelled before stop");
            // 留下只替换了主程序的跨进程现场。遇到用户编辑必须先报冲突，不能覆盖。
            string saved=Directory.CreateDirectory(Path.Combine(home,"updates","backup-0.0.0-20260101-010101-001")).FullName;
            ReleaseUpdater.BeginInstall(home,stage,saved);
            string tray=Path.Combine(home,"MihomoAIRoute.exe");
            File.Copy(tray,Path.Combine(saved,"MihomoAIRoute.exe"));
            File.Copy(Path.Combine(stage,"MihomoAIRoute.exe"),tray,true);
            string manual=Path.Combine(home,"LICENSE.txt");
            File.WriteAllText(manual,"manual edit");
            bool conflict=false;
            try { ReleaseUpdater.RecoverInstall(home); } catch(IOException){conflict=true;}
            Require(conflict && File.ReadAllText(manual)=="manual edit" &&
                File.ReadAllBytes(tray).SequenceEqual(File.ReadAllBytes(Path.Combine(stage,"MihomoAIRoute.exe"))),"external edit overwritten");
            File.Copy(source,manual,true);
            ReleaseUpdater.RecoverInstall(home);
            ReleaseUpdater.RecoverInstall(home);
            Require(!File.Exists(ReleaseUpdater.Marker(home)) && new ReleaseUpdater(home,Console.WriteLine).Current==old.Current,
                "interrupted installation recovery");
            bool failed = false;
            using (File.Open(Path.Combine(home, "engine.cjs"),FileMode.Open,FileAccess.Read,FileShare.Read)) {
                try { old.Apply(stage, version); } catch (IOException) { failed = true; }
            }
            Require(failed && new ReleaseUpdater(home,Console.WriteLine).Current == old.Current, "rollback failed");
            Require(!File.Exists(Path.Combine(stage,"MihomoAIRoute.exe")), "rollback never exercised");
            stage = Directory.CreateDirectory(Path.Combine(home, "second")).FullName;
            ReleaseUpdater.Extract(new MemoryStream(bytes), Sum(bytes,version), stage, version);
            // 模拟停机后用户关窗，更新器仍须走完整个替换流程。
            var close = new System.Threading.CancellationTokenSource();
            var background = new ReleaseUpdater(home, text => close.Cancel());
            background.Apply(stage, version, close.Token);
            Require(close.IsCancellationRequested, "close during install not exercised");
            Require(new ReleaseUpdater(home,Console.WriteLine).Current == version, "install failed");
            Require(File.ReadAllText(state) == "keep", "data changed");
            byte[] helper=File.ReadAllBytes(Path.Combine(dist,"airoute.exe"));
            helper[BitConverter.ToInt32(helper,60)+92]=2;
            Require(helper.SequenceEqual(File.ReadAllBytes(Path.Combine(dist,"MihomoUpdate.exe"))),"helper mismatch");
            Console.WriteLine("Updater checks passed: stable version, SHA-256, allowlist, rollback, offline install, retained data, embedded helper");
            return 0;
        } catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
