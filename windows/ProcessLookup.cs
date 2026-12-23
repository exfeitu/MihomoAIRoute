using System;
using System.Collections.Generic;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;

internal static class ProcessLookup {
    const int AF_INET = 2;
    const int AF_INET6 = 23;
    const int TCP_TABLE_OWNER_PID_ALL = 5;
    const int UDP_TABLE_OWNER_PID = 1;
    const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    [DllImport("iphlpapi.dll", SetLastError = true)]
    static extern uint GetExtendedTcpTable(IntPtr pTcpTable, ref int pdwSize, bool bOrder, int ulAf, int TableClass, uint Reserved);

    [DllImport("iphlpapi.dll", SetLastError = true)]
    static extern uint GetExtendedUdpTable(IntPtr pUdpTable, ref int pdwSize, bool bOrder, int ulAf, int TableClass, uint Reserved);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool QueryFullProcessImageNameW(IntPtr hProcess, uint dwFlags, StringBuilder lpExeName, ref uint lpdwSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CloseHandle(IntPtr hObject);

    struct CacheEntry {
        public string Path;
        public long Tick;
    }

    static readonly Dictionary<uint, CacheEntry> PidCache = new Dictionary<uint, CacheEntry>();

    static ushort ReadPortBE(IntPtr ptr, int offset) {
        byte hi = Marshal.ReadByte(ptr, offset);
        byte lo = Marshal.ReadByte(ptr, offset + 1);
        return (ushort)((hi << 8) | lo);
    }

    static Dictionary<ulong, uint> GetTcpTable() {
        var map = new Dictionary<ulong, uint>();
        // IPv4: MIB_TCPROW_OWNER_PID size=24, localPort@8, remotePort@16, pid@20
        // IPv6: MIB_TCP6ROW_OWNER_PID size=56, localPort@20, remotePort@44, pid@52
        int[,] specs = { { AF_INET, 24, 8, 16, 20 }, { AF_INET6, 56, 20, 44, 52 } };
        for (int s = 0; s < 2; s++) {
            int af = specs[s, 0], rowSize = specs[s, 1], locOff = specs[s, 2], remOff = specs[s, 3], pidOff = specs[s, 4];
            int size = 65536;
            IntPtr buf = IntPtr.Zero;
            try {
                uint err = 0;
                for (int attempt = 0; attempt < 3; attempt++) {
                    if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf);
                    buf = Marshal.AllocHGlobal(size);
                    err = GetExtendedTcpTable(buf, ref size, false, af, TCP_TABLE_OWNER_PID_ALL, 0);
                    if (err != 122) break;
                }
                if (err != 0) continue;
                int count = Marshal.ReadInt32(buf, 0);
                for (int i = 0; i < count; i++) {
                    int off = 4 + i * rowSize;
                    ushort loc = ReadPortBE(buf, off + locOff);
                    ushort rem = ReadPortBE(buf, off + remOff);
                    uint pid = (uint)Marshal.ReadInt32(buf, off + pidOff);
                    if (loc > 0 && rem > 0 && pid > 0) {
                        ulong key = ((ulong)loc << 16) | rem;
                        map[key] = pid;
                    }
                }
            } finally {
                if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf);
            }
        }
        return map;
    }

    static Dictionary<ushort, uint> GetUdpTable() {
        var map = new Dictionary<ushort, uint>();
        // IPv4: MIB_UDPROW_OWNER_PID size=12, localPort@4, pid@8
        // IPv6: MIB_UDP6ROW_OWNER_PID size=28, localPort@20, pid@24
        int[,] specs = { { AF_INET, 12, 4, 8 }, { AF_INET6, 28, 20, 24 } };
        for (int s = 0; s < 2; s++) {
            int af = specs[s, 0], rowSize = specs[s, 1], locOff = specs[s, 2], pidOff = specs[s, 3];
            int size = 32768;
            IntPtr buf = IntPtr.Zero;
            try {
                uint err = 0;
                for (int attempt = 0; attempt < 3; attempt++) {
                    if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf);
                    buf = Marshal.AllocHGlobal(size);
                    err = GetExtendedUdpTable(buf, ref size, false, af, UDP_TABLE_OWNER_PID, 0);
                    if (err != 122) break;
                }
                if (err != 0) continue;
                int count = Marshal.ReadInt32(buf, 0);
                for (int i = 0; i < count; i++) {
                    int off = 4 + i * rowSize;
                    ushort loc = ReadPortBE(buf, off + locOff);
                    uint pid = (uint)Marshal.ReadInt32(buf, off + pidOff);
                    if (loc > 0 && pid > 0) map[loc] = pid;
                }
            } finally {
                if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf);
            }
        }
        return map;
    }

    static string GetProcessPath(uint pid) {
        if (pid == 0) return "";
        long now = Environment.TickCount;
        lock (PidCache) {
            CacheEntry entry;
            if (PidCache.TryGetValue(pid, out entry) && Math.Abs(now - entry.Tick) < 30000) {
                return entry.Path;
            }
            if (PidCache.Count > 512) PidCache.Clear();
        }
        string result = "";
        IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h != IntPtr.Zero) {
            try {
                uint cap = 1024;
                var sb = new StringBuilder((int)cap);
                if (QueryFullProcessImageNameW(h, 0, sb, ref cap)) {
                    result = sb.ToString();
                }
            } finally {
                CloseHandle(h);
            }
        }
        lock (PidCache) {
            PidCache[pid] = new CacheEntry { Path = result, Tick = now };
        }
        return result;
    }

    internal static Dictionary<string, object> Resolve(int[][] tcpPairs, int[] udpPorts) {
        var tcpOut = new Dictionary<string, string>();
        var udpOut = new Dictionary<string, string>();
        if (tcpPairs != null && tcpPairs.Length > 0) {
            var table = GetTcpTable();
            foreach (var pair in tcpPairs) {
                if (pair == null || pair.Length < 2) continue;
                int src = pair[0], dst = pair[1];
                if (src <= 0 || dst <= 0) continue;
                uint pid;
                ulong key = ((ulong)(ushort)src << 16) | (ushort)dst;
                if (table.TryGetValue(key, out pid)) {
                    string p = GetProcessPath(pid);
                    if (!string.IsNullOrEmpty(p)) tcpOut[src + ":" + dst] = p;
                }
            }
        }
        if (udpPorts != null && udpPorts.Length > 0) {
            var table = GetUdpTable();
            foreach (int port in udpPorts) {
                if (port <= 0) continue;
                uint pid;
                if (table.TryGetValue((ushort)port, out pid)) {
                    string p = GetProcessPath(pid);
                    if (!string.IsNullOrEmpty(p)) udpOut[port.ToString()] = p;
                }
            }
        }
        var res = new Dictionary<string, object>();
        res["tcp"] = tcpOut;
        res["udp"] = udpOut;
        return res;
    }

    internal static string[] FindRunningMihomo() {
        var found = new List<string>();
        try {
            foreach (var proc in System.Diagnostics.Process.GetProcesses()) {
                try {
                    string name = proc.ProcessName ?? "";
                    if (name.IndexOf("mihomo", StringComparison.OrdinalIgnoreCase) >= 0) {
                        string p = GetProcessPath((uint)proc.Id);
                        if (!string.IsNullOrEmpty(p) && System.IO.File.Exists(p) &&
                            System.Text.RegularExpressions.Regex.IsMatch(System.IO.Path.GetFileName(p), @"^mihomo(?:-alpha|-smart)?\.exe$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) {
                            bool dup = false;
                            foreach (var x in found) if (string.Equals(x, p, StringComparison.OrdinalIgnoreCase)) { dup = true; break; }
                            if (!dup) found.Add(p);
                        }
                    }
                } catch { } finally { proc.Dispose(); }
            }
        } catch { }
        return found.ToArray();
    }

    internal static string[] FindMihomoExecutables() {
        var found = new List<string>(FindRunningMihomo());
        Action<string> add = p => {
            if (!string.IsNullOrEmpty(p) && System.IO.File.Exists(p)) {
                bool dup = false;
                foreach (var x in found) if (string.Equals(x, p, StringComparison.OrdinalIgnoreCase)) { dup = true; break; }
                if (!dup) found.Add(p);
            }
        };
        try {
            foreach (var proc in System.Diagnostics.Process.GetProcesses()) {
                try {
                    string name = proc.ProcessName ?? "";
                    if (name.IndexOf("mihomo", StringComparison.OrdinalIgnoreCase) >= 0) {
                        string p = GetProcessPath((uint)proc.Id);
                        if (!string.IsNullOrEmpty(p) && System.Text.RegularExpressions.Regex.IsMatch(System.IO.Path.GetFileName(p), @"^mihomo(?:-alpha|-smart)?\.exe$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) {
                            add(p);
                        }
                    } else if (name.IndexOf("Clash Party", StringComparison.OrdinalIgnoreCase) >= 0) {
                        string p = GetProcessPath((uint)proc.Id);
                        if (!string.IsNullOrEmpty(p)) {
                            string dir = System.IO.Path.GetDirectoryName(p);
                            if (!string.IsNullOrEmpty(dir)) {
                                add(System.IO.Path.Combine(dir, @"resources\sidecar\mihomo.exe"));
                                add(System.IO.Path.Combine(dir, @"resources\sidecar\mihomo-alpha.exe"));
                                add(System.IO.Path.Combine(dir, @"resources\sidecar\mihomo-smart.exe"));
                            }
                        }
                    }
                } catch { } finally { proc.Dispose(); }
            }
        } catch { }

        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        foreach (var guess in new[] {
            System.IO.Path.Combine(local, @"Programs\Clash Party\resources\sidecar\mihomo.exe"),
            System.IO.Path.Combine(pf, @"Clash Party\resources\sidecar\mihomo.exe"),
            @"D:\Apps\Clash Party\resources\sidecar\mihomo.exe"
        }) add(guess);
        return found.ToArray();
    }
}
