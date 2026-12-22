// Lethe - forgets the scratch, keeps the memory. A tray app that watches AI-harness disk writes live,
// routes short-lived scratch off the SSD, compresses history, collapses duplicates and keeps a free-space reserve.
// Built by Konko Maji (konkomaji.com). MIT License.
// Never touches: memory, transcripts, sessions, settings, browser/app profiles (guard regex below).
// Build: build.cmd (csc.exe from .NET Framework 4, built into Windows 10/11). No dependencies, ~45 MB RAM.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

static class Program {
  [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
  [STAThread]
  static int Main(string[] args) {
    if (args.Length > 0 && args[0] == "--selftest") return Cleaner.SelfTest();
    if (args.Length > 1 && args[0] == "--make-icon") { try { SetProcessDPIAware(); } catch { } Art.WriteAssets(args[1]); return 0; }
    bool fresh; var mutex = new Mutex(true, "Lethe_single", out fresh);
    if (!fresh) return 0;
    try { SetProcessDPIAware(); } catch { }
    Application.EnableVisualStyles();
    var panel = new LethePanel();
    if (Array.IndexOf(args, "--show") >= 0) panel.OpenOnStart = true;
    int ri = Array.IndexOf(args, "--render"); if (ri >= 0 && ri + 1 < args.Length) panel.RenderTo = args[ri + 1];
    Application.Run(panel);
    GC.KeepAlive(mutex);
    return 0;
  }
}

static class Cleaner {
  public static readonly Regex Guard = new Regex(@"memory|transcript|session|history|conversation|\.jsonl$|CLAUDE\.md$|AGENTS\.md$|GEMINI\.md$|cookie|login|password|credential|Local State|Web Data|Bookmarks|Preferences", RegexOptions.IgnoreCase);
  static readonly Regex Sandbox = new Regex(@"^(cursor-sandbox-cache|pytest-of-|codex-|gemini-|aider|claude-|tmp-agent)", RegexOptions.IgnoreCase);
  public static readonly string Temp = Path.GetTempPath().TrimEnd('\\');
  public class Item { public string Path; public long Bytes; }

  // Safe categories only: old harness session scratch (Temp\claude\*\*) and harness sandbox/test leftovers in Temp.
  public static List<Item> FindSafe(int days, out int kept) {
    var res = new List<Item>(); kept = 0; DateTime cut = DateTime.Now.AddDays(-days);
    var cands = new List<FileSystemInfo>();
    var cl = new DirectoryInfo(System.IO.Path.Combine(Temp, "claude"));
    if (cl.Exists) foreach (var d in Dirs(cl)) foreach (var s in Dirs(d)) cands.Add(s);
    foreach (var e in Entries(new DirectoryInfo(Temp))) if (Sandbox.IsMatch(e.Name)) cands.Add(e);
    foreach (var c in cands) {
      if (c.LastWriteTime > cut) continue;
      long b; bool g; DateTime newest; Measure(c, out b, out g, out newest);
      if (newest > cut) continue;          // something inside is still in use: a live session
      if (g) { kept++; continue; }         // holds memory/transcript/cookie-like files: keep
      res.Add(new Item { Path = c.FullName, Bytes = b });
    }
    return res;
  }
  static DirectoryInfo[] Dirs(DirectoryInfo d) { try { return d.GetDirectories(); } catch { return new DirectoryInfo[0]; } }
  static FileSystemInfo[] Entries(DirectoryInfo d) { try { return d.GetFileSystemInfos(); } catch { return new FileSystemInfo[0]; } }
  static bool IsLink(FileSystemInfo f) { return (f.Attributes & FileAttributes.ReparsePoint) != 0; }

  public static void Measure(FileSystemInfo root, out long bytes, out bool guarded, out DateTime newest) {
    bytes = 0; guarded = Guard.IsMatch(root.Name); newest = root.LastWriteTime;
    var fi = root as FileInfo; if (fi != null) { bytes = fi.Length; return; }
    var st = new Stack<DirectoryInfo>(); st.Push((DirectoryInfo)root);
    while (st.Count > 0) {
      foreach (var e in Entries(st.Pop())) {
        if (IsLink(e)) continue;           // never follow junctions out of the folder
        if (!guarded && Guard.IsMatch(e.Name)) guarded = true;
        if (e.LastWriteTime > newest) newest = e.LastWriteTime;
        var d = e as DirectoryInfo; if (d != null) st.Push(d); else bytes += ((FileInfo)e).Length;
      }
    }
  }
  public static void Delete(List<Item> items) { foreach (var i in items) Kill(i.Path); }
  static void Kill(string p) {             // keeps going past files that are in use
    var d = new DirectoryInfo(p);
    if (d.Exists) {
      if (!IsLink(d)) foreach (var e in Entries(d)) {
        var sub = e as DirectoryInfo;
        if (sub != null) Kill(sub.FullName);
        else try { e.Attributes = FileAttributes.Normal; e.Delete(); } catch { }
      }
      try { d.Delete(false); } catch { }
    } else try { File.SetAttributes(p, FileAttributes.Normal); File.Delete(p); } catch { }
  }

  public static int SelfTest() {
    var log = new List<string>(); bool ok = true;
    foreach (var s in new[] { "MEMORY.md", "Cookies", "abc.jsonl", "Login Data", "session-env", "CLAUDE.md", "History" })
      if (!Guard.IsMatch(s)) { ok = false; log.Add("guard MISSED " + s); }
    foreach (var s in new[] { "ffmpeg.exe", "sp.json", "cursor-sandbox-cache" })
      if (Guard.IsMatch(s)) { ok = false; log.Add("guard WRONGLY kept " + s); }
    int kept; var items = FindSafe(3, out kept); long sum = 0;
    foreach (var i in items) {
      sum += i.Bytes;
      if (!i.Path.StartsWith(Temp + "\\", StringComparison.OrdinalIgnoreCase)) { ok = false; log.Add("OUTSIDE TEMP: " + i.Path); }
    }
    log.Add(string.Format("safe items: {0}, {1:0.00} GB, kept by guard: {2}", items.Count, sum / 1073741824.0, kept));
    MechTest(log, ref ok);
    log.Add(ok ? "SELFTEST PASS" : "SELFTEST FAIL");
    File.WriteAllLines(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "selftest.txt"), log.ToArray());
    return ok ? 0 : 1;
  }

  // All files under root; never follows junctions (but a junction given as root is entered).
  public static IEnumerable<FileInfo> Walk(string root) {
    var d0 = new DirectoryInfo(root); if (!d0.Exists) yield break;
    var st = new Stack<DirectoryInfo>(); st.Push(d0);
    while (st.Count > 0)
      foreach (var e in Entries(st.Pop())) {
        if (IsLink(e)) continue;
        var d = e as DirectoryInfo; if (d != null) st.Push(d); else yield return (FileInfo)e;
      }
  }

  // Runs dedupe, compression and the router on throwaway files in a test folder, then removes it.
  static void MechTest(List<string> log, ref bool ok) {
    string root = System.IO.Path.Combine(Temp, "lethe-selftest-" + Guid.NewGuid().ToString("N").Substring(0, 8));
    Directory.CreateDirectory(root);
    try {
      var data = new byte[11 << 20]; new Random(1).NextBytes(data);
      string a = System.IO.Path.Combine(root, @"d1\a.bin"), b = System.IO.Path.Combine(root, @"d2\b.bin");
      Directory.CreateDirectory(System.IO.Path.GetDirectoryName(a)); Directory.CreateDirectory(System.IO.Path.GetDirectoryName(b));
      File.WriteAllBytes(a, data); File.WriteAllBytes(b, data);
      int linked; long saved = Dedupe.Run(new[] { root }, out linked);
      bool dOk = linked == 1 && Native.Info(b).Links == 2 && File.ReadAllBytes(b).SequenceEqual(data);
      log.Add("dedupe: linked " + linked + ", saved " + saved + " bytes -> " + (dOk ? "ok" : "FAIL")); ok &= dOk;

      string c = System.IO.Path.Combine(root, "t.jsonl");
      File.WriteAllText(c, string.Concat(Enumerable.Repeat("{\"role\":\"user\",\"content\":\"hello world transcript line\"}\n", 40000)));
      var old = DateTime.Now.AddDays(-5); File.SetLastWriteTime(c, old);
      string before = File.ReadAllText(c);
      bool cOk = Compress.One(c) && Native.OnDisk(c) < new FileInfo(c).Length && File.ReadAllText(c) == before && File.GetLastWriteTime(c) == old;
      string cMsg = string.Format("compress ({0}): {1} -> {2} bytes on disk, content and timestamp unchanged", Native.IsWof(c) ? "LZX" : "LZNT1", new FileInfo(c).Length, Native.OnDisk(c));
      File.AppendAllText(c, "{\"appended\":true}\n");   // a harness appending later must still work
      cOk &= File.ReadAllText(c) == before + "{\"appended\":true}\n";
      log.Add(cMsg + ", append after works -> " + (cOk ? "ok" : "FAIL")); ok &= cOk;

      var t = new Spill.Target { Name = "test", Path = System.IO.Path.Combine(root, "scratch"), Owners = new string[0] };
      Directory.CreateDirectory(t.Path); File.WriteAllText(System.IO.Path.Combine(t.Path, "x.txt"), "keep me");
      string hdd = System.IO.Path.Combine(root, "hdd"); Directory.CreateDirectory(hdd);
      string moved = System.IO.Path.Combine(hdd, @"HarnessSpill\scratch\x.txt");
      string m1 = Spill.On(t, hdd);
      bool sOk = Spill.IsLink(t.Path) && File.ReadAllText(System.IO.Path.Combine(t.Path, "x.txt")) == "keep me" && File.Exists(moved);
      string m2 = Spill.Off(t);
      sOk &= !Spill.IsLink(t.Path) && Directory.Exists(t.Path) && File.Exists(moved);
      log.Add("router: " + m1 + " | " + m2 + " -> " + (sOk ? "ok" : "FAIL")); ok &= sOk;
    } catch (Exception e) { ok = false; log.Add("mechanism test crashed: " + e.Message); }
    finally { try { Directory.Delete(root, true); } catch { } }
  }
}

static class Native {
  [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] public static extern bool CreateHardLink(string link, string existing, IntPtr sa);
  [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern uint GetCompressedFileSize(string path, out uint high);
  [DllImport("kernel32.dll", SetLastError = true)] public static extern bool DeviceIoControl(Microsoft.Win32.SafeHandles.SafeFileHandle h, uint code, ref short inBuf, int inSize, IntPtr outBuf, int outSize, out int ret, IntPtr ov);
  [StructLayout(LayoutKind.Sequential)] public struct BHFI { public uint Attr; public System.Runtime.InteropServices.ComTypes.FILETIME C, A, W; public uint Vol, SizeHi, SizeLo, Links, IdxHi, IdxLo; }
  [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle h, out BHFI info);
  public static long OnDisk(string p) {
    uint hi; uint lo = GetCompressedFileSize(p, out hi);
    if (lo == 0xFFFFFFFF && Marshal.GetLastWin32Error() != 0) { try { return new FileInfo(p).Length; } catch { return 0; } }
    return ((long)hi << 32) | lo;
  }
  [StructLayout(LayoutKind.Sequential)] public struct FPEI { public uint Algorithm, Flags; }   // WOF_FILE_COMPRESSION_INFO_V1
  [DllImport("wofutil.dll")] public static extern int WofSetFileDataLocation(Microsoft.Win32.SafeHandles.SafeFileHandle h, uint provider, ref FPEI info, uint len);
  [DllImport("wofutil.dll", CharSet = CharSet.Unicode)] static extern int WofIsExternalFile(string path, out int isExternal, out uint provider, byte[] info, ref uint len);
  public static bool IsWof(string p) { try { int ext; uint prov, len = 64; return WofIsExternalFile(p, out ext, out prov, new byte[64], ref len) >= 0 && ext != 0; } catch { return false; } }
  public static BHFI Info(string p) {
    using (var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { BHFI i; GetFileInformationByHandle(fs.SafeFileHandle, out i); return i; }
  }
}

// Mechanism 2: history is never deleted, only stored smaller. NTFS compression keeps every byte, path and timestamp.
static class Compress {
  static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
  public static string[] Roots() {
    return new[] { Home + @"\.claude\projects", Home + @"\.codex\sessions", Home + @"\.codex\archived_sessions", Home + @"\.codex\memories",
                   Home + @"\.gemini\tmp", Home + @"\.gemini\antigravity", Home + @"\.cursor\chats", Home + @"\.qwen", Home + @"\.continue\sessions" };
  }
  static bool Match(FileInfo f) { var x = f.Extension.ToLowerInvariant(); return x == ".jsonl" || x == ".json" || x == ".log" || x == ".txt" || x == ".md"; }
  static bool Ntfs(string p, short fmt) {   // fmt 1 = LZNT1 on, 0 = off
    try {
      using (var fs = new FileStream(p, FileMode.Open, FileAccess.ReadWrite, FileShare.Read)) {
        int r; return Native.DeviceIoControl(fs.SafeFileHandle, 0x9C040 /* FSCTL_SET_COMPRESSION */, ref fmt, 2, IntPtr.Zero, 0, out r, IntPtr.Zero);
      }
    } catch { return false; }
  }
  // Windows' built-in LZX (WOF, same as "compact /exe:lzx"): ~30% on image-heavy transcripts where LZNT1 gets ~4%.
  // The file reads normally; a later write by a harness just stores it uncompressed again. FileShare.Read means
  // a file that any harness holds open for writing is skipped. Falls back to NTFS LZNT1 if WOF is unavailable.
  public static bool One(string p) {
    try {
      if (Native.IsWof(p)) return false;
      if ((File.GetAttributes(p) & FileAttributes.Compressed) != 0) Ntfs(p, 0);   // WOF needs an uncompressed file
      bool ok;
      using (var fs = new FileStream(p, FileMode.Open, FileAccess.ReadWrite, FileShare.Read)) {
        var info = new Native.FPEI { Algorithm = 1 /* LZX */, Flags = 0 };
        ok = Native.WofSetFileDataLocation(fs.SafeFileHandle, 2 /* WOF_PROVIDER_FILE */, ref info, 8) >= 0;
      }
      if (!ok) ok = Ntfs(p, 1);   // never touch timestamps here: setting one undoes WOF compression
      return ok;
    } catch { return false; }
  }
  // apply=false only measures. Compresses files idle for 1+ day; live transcripts are left alone.
  public static void Run(bool apply, out long logical, out long onDisk, out int done) {
    logical = 0; onDisk = 0; done = 0; var cut = DateTime.Now.AddDays(-1);
    foreach (var r in Roots())
      foreach (var f in Cleaner.Walk(r)) {
        if (!Match(f) || f.Length < 4096) continue;
        if (apply && f.LastWriteTime < cut && One(f.FullName)) done++;
        logical += f.Length; onDisk += Native.OnDisk(f.FullName);
      }
  }
}

// Mechanism 4: identical big binaries/downloads in harness scratch become hard links to one copy.
static class Dedupe {
  static readonly HashSet<string> Ext = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
    ".exe", ".dll", ".zip", ".7z", ".gz", ".tgz", ".xz", ".tar", ".whl", ".msi", ".iso", ".bin", ".node", ".pyd", ".so", ".jar", ".wasm", ".pak" };
  public static string[] Roots() {
    return new[] { Cleaner.Temp + @"\claude", Cleaner.Temp + @"\cursor-sandbox-cache",
                   Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) + @"\ms-playwright" };
  }
  public static long Run(IEnumerable<string> roots, out int linked) {
    linked = 0; long saved = 0;
    var bySize = new Dictionary<long, List<FileInfo>>();
    foreach (var r in roots)
      foreach (var f in Cleaner.Walk(r)) {
        if (f.Length < (10 << 20) || !Ext.Contains(f.Extension)) continue;
        List<FileInfo> l; if (!bySize.TryGetValue(f.Length, out l)) bySize[f.Length] = l = new List<FileInfo>(); l.Add(f);
      }
    foreach (var g in bySize.Values) {
      if (g.Count < 2) continue;                       // only same-size files are ever hashed
      var byHash = new Dictionary<string, string>();
      foreach (var f in g) {
        string h = Hash(f.FullName); if (h == null) continue;
        string keep; if (!byHash.TryGetValue(h, out keep)) { byHash[h] = f.FullName; continue; }
        if (SameFile(keep, f.FullName)) continue;
        if (Link(keep, f.FullName)) { linked++; saved += f.Length; }
      }
    }
    return saved;
  }
  static string Hash(string p) {
    try { using (var s = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20)) using (var sha = System.Security.Cryptography.SHA256.Create()) return Convert.ToBase64String(sha.ComputeHash(s)); }
    catch { return null; }
  }
  static bool SameFile(string a, string b) {
    try { var x = Native.Info(a); var y = Native.Info(b); return x.Vol == y.Vol && x.IdxHi == y.IdxHi && x.IdxLo == y.IdxLo; } catch { return true; }
  }
  // Link first, then swap: if any step fails, a full copy of the file still exists at its path.
  static bool Link(string keep, string dup) {
    string tmp = dup + ".lethelink";
    if (!Native.CreateHardLink(tmp, keep, IntPtr.Zero)) return false;   // e.g. different drive
    try { File.Delete(dup); } catch { try { File.Delete(tmp); } catch { } return false; }
    try { File.Move(tmp, dup); return true; } catch { try { File.Copy(keep, dup); File.Delete(tmp); } catch { } return false; }
  }
}

// Mechanism 1: short-lived harness scratch is routed to a roomy non-system drive with a directory junction.
// Harnesses keep writing to the same path; the bytes land on the other drive. Memory and transcripts never move.
static class Spill {
  public class Target { public string Name, Path; public string[] Owners; }
  public static readonly Target[] Targets = {
    new Target { Name = "Claude Code scratch", Path = Cleaner.Temp + @"\claude", Owners = new[] { "claude" } },
    new Target { Name = "Cursor sandbox cache", Path = Cleaner.Temp + @"\cursor-sandbox-cache", Owners = new[] { "cursor" } } };
  public static bool IsLink(string p) { var d = new DirectoryInfo(p); return d.Exists && (d.Attributes & FileAttributes.ReparsePoint) != 0; }
  public static bool Any() { foreach (var t in Targets) if (IsLink(t.Path)) return true; return false; }
  public static string PickRoot() {   // NTFS, not the system drive, most free space, at least 50 GB free
    string sys = System.IO.Path.GetPathRoot(Environment.SystemDirectory); DriveInfo best = null;
    foreach (var d in DriveInfo.GetDrives())
      try {
        if (d.DriveType == DriveType.Fixed && d.IsReady && d.DriveFormat == "NTFS" && !d.Name.Equals(sys, StringComparison.OrdinalIgnoreCase)
            && d.AvailableFreeSpace >= (50L << 30) && (best == null || d.AvailableFreeSpace > best.AvailableFreeSpace)) best = d;
      } catch { }
    return best == null ? null : best.Name;
  }
  static string Busy(Target t) { foreach (var o in t.Owners) if (Process.GetProcessesByName(o).Length > 0) return o; return null; }
  public static string On(Target t, string root) {
    if (IsLink(t.Path)) return t.Name + ": already routed";
    var b = Busy(t); if (b != null) return t.Name + ": close " + b + " first";
    string dest = System.IO.Path.Combine(root, @"HarnessSpill\" + System.IO.Path.GetFileName(t.Path));
    Directory.CreateDirectory(dest);
    if (Directory.Exists(t.Path)) {
      Run("robocopy.exe", "\"" + t.Path + "\" \"" + dest + "\" /E /MOVE /R:0 /W:0 /NFL /NDL /NJH /NJS /NP");
      if (Directory.Exists(t.Path)) {
        if (Directory.EnumerateFileSystemEntries(t.Path).Any()) return t.Name + ": some files are in use, try again later";
        Directory.Delete(t.Path);
      }
    }
    Run("cmd.exe", "/c mklink /J \"" + t.Path + "\" \"" + dest + "\"");
    return IsLink(t.Path) ? t.Name + " -> " + dest : t.Name + ": could not create the link";
  }
  public static string Off(Target t) {
    if (!IsLink(t.Path)) return t.Name + ": not routed";
    var b = Busy(t); if (b != null) return t.Name + ": close " + b + " first";
    Directory.Delete(t.Path); Directory.CreateDirectory(t.Path);   // removes only the link; old scratch stays in the spill folder
    return t.Name + " back on " + System.IO.Path.GetPathRoot(t.Path);
  }
  static void Run(string exe, string args) {
    var p = Process.Start(new ProcessStartInfo(exe, args) { CreateNoWindow = true, UseShellExecute = false }); p.WaitForExit();
  }
}

