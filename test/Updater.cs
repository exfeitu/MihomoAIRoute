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
            bool failed = false;
            using (File.Open(Path.Combine(home, "engine.cjs"),FileMode.Open,FileAccess.Read,FileShare.None)) {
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
            using (var embedded=Assembly.Load(File.ReadAllBytes(Path.Combine(dist,"MihomoAIRoute.exe"))).GetManifestResourceStream("MihomoUpdate.exe"))
            using (var copy=new MemoryStream()) {
                embedded.CopyTo(copy);
                Require(copy.ToArray().SequenceEqual(File.ReadAllBytes(Path.Combine(dist,"MihomoUpdate.exe"))),"helper mismatch");
            }
            Console.WriteLine("Updater checks passed: stable version, SHA-256, allowlist, rollback, offline install, retained data, embedded helper");
            return 0;
        } catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }
}
