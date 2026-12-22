// Lethe tray panel. Design follows Apple's system principles: one clear status first, details one level deeper,
// grouped lists and switches people already know, critically damped springs that start from the on-screen value,
// feedback on press, and the panel leaves along the same path it arrived. Built by Konko Maji (konkomaji.com).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

class Src { public string Name; public Color Col; public long Bytes; public Src(string n, Color c) { Name = n; Col = c; } }
class DriveRow { public string Letter, Kind = "", Health = ""; public long Size, Free; }

// Apple's spring model with damping ratio 1 (no overshoot) and a response in seconds. Retargeting keeps velocity,
// so any animation can reverse mid-flight without a jump. Uses the exact critically damped solution instead of
// step integration, so a slow frame can never make it blow up.
class Spring {
  public double Value, Velocity, Target; readonly double response;
  public Spring(double v, double response) { Value = Target = v; this.response = response; }
  public bool Step(double dt) {
    double w = 2 * Math.PI / response, x = Value - Target, c = Velocity + w * x, e = Math.Exp(-w * dt);
    Value = Target + (x + c * dt) * e; Velocity = (Velocity - w * c * dt) * e;
    if (double.IsNaN(Value) || (Math.Abs(Value - Target) < 0.0005 && Math.Abs(Velocity) < 0.005)) { Snap(); return false; }
    return true;
  }
  public bool Moving { get { return Value != Target || Velocity != 0; } }
  public void Snap() { Value = Target; Velocity = 0; }
}

class LethePanel : Form {
  // ---------- native: per-pixel-alpha window (smooth corners + real shadow) ----------
  [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
  [DllImport("user32.dll")] static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pprSrc, int crKey, ref BLEND pblend, int flags);
  [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
  [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
  [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
  [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
  [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
  [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
  [DllImport("user32.dll")] static extern bool SystemParametersInfo(int action, int param, ref bool value, int ini);
  struct POINT { public int X, Y; public POINT(int x, int y) { X = x; Y = y; } }
  struct SIZE { public int W, H; public SIZE(int w, int h) { W = w; H = h; } }
  [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLEND { public byte Op, Flags, Alpha, Format; }

  // ---------- Apple dark system palette ----------
  static Color C(int rgb) { return Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255); }
  static readonly Color Bg = C(0x1C1C1E), Group = C(0x2C2C2E), Pressed = C(0x3A3A3C), Sep = C(0x38383A), SwitchOff = C(0x39393D),
    Label = C(0xFFFFFF), Label2 = C(0x98989F), Label3 = C(0x636366), Seg = C(0x636366),
    Green = C(0x30D158), Orange = C(0xFF9F0A), Red = C(0xFF453A), Blue = C(0x0A84FF);
  const int W = 360, H = 596, M = 28;   // panel size and shadow margin, in logical pixels
  float S = 1f;

  // ---------- state ----------
  NotifyIcon tray; ToolStripMenuItem miAuto; IntPtr iconHandle = IntPtr.Zero; int iconState = -1;
  System.Windows.Forms.Timer tick, anim; readonly Stopwatch clock = Stopwatch.StartNew(); double lastFrame;
  readonly object sync = new object();
  readonly Src[] srcs; readonly LinkedList<string> feed = new LinkedList<string>();
  readonly Dictionary<string, long> lastSize = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
  readonly List<FileSystemWatcher> watchers = new List<FileSystemWatcher>();
  PerformanceCounter writeCounter; readonly float[] hist = new float[60]; int histPos; double writtenTotal; float nowRate;
  List<DriveRow> drives = new List<DriveRow>(); Dictionary<string, string[]> diskInfo = new Dictionary<string, string[]>();
  readonly string sysLetter = Path.GetPathRoot(Environment.SystemDirectory).Substring(0, 1).ToUpper();
  long cleanable = -1; int keptCount; int busy; string note = ""; DateTime noteAt = DateTime.MinValue;
  DateTime lastAuto = DateTime.MinValue, deactivatedAt = DateTime.MinValue, confirmUntil = DateTime.MinValue;
  bool autoClean, allowShow, reducedMotion; int tickN; string settingsPath, scriptPath;
  bool optCompress = true, optDedupe = true, optReserve = true, routed; int routerBusy; string spillRoot;
  long cmpLogical, cmpDisk, dedupSaved; DateTime lastMech = DateTime.MinValue; int mechBusy;
  int baseX, baseY, tab;

  // motion
  readonly Spring open = new Spring(0, 0.32);         // panel presence 0..1
  readonly Spring seg = new Spring(0, 0.30);          // segmented-control pill position
  readonly Spring[] sw = new Spring[5];                    // switch knobs
  readonly Spring press = new Spring(0, 0.12);        // pressed-button scale 0..1

  // hit testing (rebuilt on every render)
  struct Hit { public RectangleF R; public int Id; }
  readonly List<Hit> hits = new List<Hit>(); int hover = -1, pressed = -1;
  const int H_MENU = 1, H_SEG = 10, H_ROW = 20, H_CLEAN = 30, H_FULL = 31, H_SITE = 32;

  readonly PrivateFontCollection pfc = new PrivateFontCollection();
  readonly Font fTitle, fHero, fBody, fSemi, fCap, fCapS, fBtn, fNum;
  Font Mk(string weight, string fallback, float px) {
    foreach (var f in pfc.Families)
      if (weight == "" ? !Regex.IsMatch(f.Name, "Light|Medium|Bold") : f.Name.Contains(weight))
        return new Font(f, px, FontStyle.Regular, GraphicsUnit.Pixel);
    return new Font(fallback, px, GraphicsUnit.Pixel);
  }

  public bool OpenOnStart; public string RenderTo;   // --render <png>: render all tabs to PNG after 20 s and exit

  public LethePanel() {
    FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual; KeyPreview = true;
    using (var g = Graphics.FromHwnd(IntPtr.Zero)) S = g.DpiX / 96f;
    try { bool on = true; SystemParametersInfo(0x1042 /* SPI_GETCLIENTAREAANIMATION */, 0, ref on, 0); reducedMotion = !on; } catch { }
    string fontFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"fonts\GoogleSansCode.ttf");
    if (File.Exists(fontFile)) try { pfc.AddFontFile(fontFile); } catch { }
    fTitle = Mk("SemiBold", "Segoe UI Semibold", 17f); fHero = Mk("Light", "Segoe UI Light", 34f); fNum = Mk("Light", "Segoe UI Light", 26f);
    fBody = Mk("", "Segoe UI", 13f); fSemi = Mk("SemiBold", "Segoe UI Semibold", 13f); fBtn = Mk("SemiBold", "Segoe UI Semibold", 13.5f);
    fCap = Mk("", "Segoe UI", 11f); fCapS = Mk("SemiBold", "Segoe UI Semibold", 11f);
    srcs = new[] { new Src("Claude Code", C(0xFF9F6E)), new Src("Codex", C(0x0A84FF)), new Src("Gemini / Antigravity", C(0x64D2FF)),
                   new Src("Cursor", C(0xBF5AF2)), new Src("Agent browsers", C(0xFFD60A)), new Src("Other temp", C(0x8E8E93)) };
    for (int i = 0; i < 5; i++) sw[i] = new Spring(0, 0.25);

    string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Lethe");
    string oldDir = Path.Combine(Path.GetDirectoryName(dir), "HarnessDiskGuard");
    if (!Directory.Exists(dir) && Directory.Exists(oldDir)) try { Directory.Move(oldDir, dir); } catch { }
    Directory.CreateDirectory(dir);
    MigrateStartup();
    settingsPath = Path.Combine(dir, "settings.txt");
    LoadSettings();   // auto-clean stays off until the user turns it on
    string bd = AppDomain.CurrentDomain.BaseDirectory;
    foreach (var c in new[] { Path.Combine(bd, @"scripts\lethe.ps1"), Path.Combine(bd, "lethe.ps1") })
      if (File.Exists(c)) { scriptPath = Path.GetFullPath(c); break; }
    SyncSwitches(); foreach (var s in sw) s.Snap();

    tray = new NotifyIcon { Visible = true, Text = "Lethe" };
    tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) Toggle(); };
    var menu = new ContextMenuStrip();
    menu.Items.Add("Open Lethe", null, (s, e) => ShowPanel());
    menu.Items.Add("Full cleaner\u2026", null, (s, e) => OpenFull()).Enabled = scriptPath != null;
    miAuto = new ToolStripMenuItem("Auto-clean leftovers") { Checked = autoClean, CheckOnClick = true };
    miAuto.CheckedChanged += (s, e) => { autoClean = miAuto.Checked; SaveSettings(); Redraw(); };
    var miStart = new ToolStripMenuItem("Start with Windows") { Checked = IsStartup(), CheckOnClick = true };
    miStart.CheckedChanged += (s, e) => SetStartup(miStart.Checked);
    menu.Items.Add(miAuto); menu.Items.Add(miStart); menu.Items.Add(new ToolStripSeparator());
    menu.Items.Add("Quit Lethe", null, (s, e) => { tray.Visible = false; Application.Exit(); });
    tray.ContextMenuStrip = menu;

    var h = Handle;                        // create the window now so threads can BeginInvoke; stays hidden
    RefreshDrives();
    StartWatchers();
    ThreadPool.QueueUserWorkItem(_ => InitSlow());
    tick = new System.Windows.Forms.Timer { Interval = 1000 }; tick.Tick += (s, e) => OnTick(); tick.Start();
    anim = new System.Windows.Forms.Timer { Interval = 15 }; anim.Tick += (s, e) => Frame();
    var rt = new System.Windows.Forms.Timer { Interval = 20000 };
    rt.Tick += (s, e) => { rt.Stop(); if (RenderTo != null) { RenderDocs(RenderTo); tray.Visible = false; Application.Exit(); } };
    rt.Start();
  }

  protected override CreateParams CreateParams {
    get { var cp = base.CreateParams; cp.ExStyle |= 0x80000 /* LAYERED */ | 0x80 /* TOOLWINDOW */; return cp; }
  }
  protected override void SetVisibleCore(bool v) {
    if (OpenOnStart && v && !allowShow) { OpenOnStart = false; BeginInvoke((Action)ShowPanel); }
    base.SetVisibleCore(allowShow && v);
  }
  protected override void OnFormClosing(FormClosingEventArgs e) { tray.Visible = false; base.OnFormClosing(e); }

  // ---------- settings ----------
  void LoadSettings() {
    var kv = new Dictionary<string, string>();
    if (File.Exists(settingsPath)) foreach (var l in File.ReadAllLines(settingsPath)) { var i = l.IndexOf('='); if (i > 0) kv[l.Substring(0, i)] = l.Substring(i + 1); }
    Func<string, bool, bool> b = (k, d) => kv.ContainsKey(k) ? kv[k] == "1" : d;
    autoClean = b("auto", false); optCompress = b("compress", true); optDedupe = b("dedupe", true); optReserve = b("reserve", true);
    string v; if (kv.TryGetValue("dedup_saved", out v)) long.TryParse(v, out dedupSaved);
  }
  void SaveSettings() {
    File.WriteAllLines(settingsPath, new[] { "auto=" + (autoClean ? 1 : 0), "compress=" + (optCompress ? 1 : 0), "dedupe=" + (optDedupe ? 1 : 0),
                                             "reserve=" + (optReserve ? 1 : 0), "dedup_saved=" + dedupSaved });
  }
  const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
  static void MigrateStartup() {   // older builds registered as "HarnessDiskGuard"
    try { using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true)) if (k != null && k.GetValue("HarnessDiskGuard") != null) { k.DeleteValue("HarnessDiskGuard", false); k.SetValue("Lethe", "\"" + Application.ExecutablePath + "\""); } } catch { }
  }
  static bool IsStartup() { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue("Lethe") != null; }
  static void SetStartup(bool on) {
    using (var k = Registry.CurrentUser.CreateSubKey(RunKey)) { if (on) k.SetValue("Lethe", "\"" + Application.ExecutablePath + "\""); else k.DeleteValue("Lethe", false); }
  }

  // ---------- data ----------
  void InitSlow() {
    try {
      var scope = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage");
      var disks = new Dictionary<string, string[]>();
      using (var q = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT DeviceId,MediaType,HealthStatus FROM MSFT_PhysicalDisk")))
        foreach (ManagementObject o in q.Get()) {
          int mt = Convert.ToInt32(o["MediaType"]), hs = Convert.ToInt32(o["HealthStatus"]);
          disks[Convert.ToString(o["DeviceId"])] = new[] { mt == 4 ? "SSD" : mt == 3 ? "HDD" : "Disk", hs == 0 ? "Healthy" : hs == 1 ? "Warning" : "Unhealthy" };
        }
      var map = new Dictionary<string, string[]>();
      using (var q = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT DriveLetter,DiskNumber FROM MSFT_Partition")))
        foreach (ManagementObject o in q.Get()) {
          try {
            char c = Convert.ToChar(o["DriveLetter"]); string[] d;
            if (c != '\0' && disks.TryGetValue(Convert.ToString(o["DiskNumber"]), out d)) map[c.ToString().ToUpper()] = d;
          } catch { }
        }
      diskInfo = map;
    } catch { }
    try {
      foreach (var n in new PerformanceCounterCategory("PhysicalDisk").GetInstanceNames())
        if (n.ToLower().Contains(sysLetter.ToLower() + ":")) {
          var pc = new PerformanceCounter("PhysicalDisk", "Disk Write Bytes/sec", n, true); pc.NextValue(); writeCounter = pc; break;
        }
    } catch { }
    routed = Spill.Any(); if (routed) spillRoot = Spill.PickRoot();
    int n0; Compress.Run(false, out cmpLogical, out cmpDisk, out n0);
    UpdateCleanable();
    MaybeAuto();
    UI(RefreshDrives);
  }
  void UI(Action a) { try { BeginInvoke(a); } catch { } }

  void OnTick() {
    tickN++;
    var wc = writeCounter;
    if (wc != null) { try { nowRate = wc.NextValue(); } catch { nowRate = 0; } writtenTotal += nowRate; hist[histPos++ % 60] = nowRate; }
    if (tickN % (Visible ? 5 : 30) == 0) RefreshDrives();
    if (tickN % 1800 == 0) ThreadPool.QueueUserWorkItem(_ => { UpdateCleanable(); MaybeAuto(); });
    Redraw();
  }

  void RefreshDrives() {
    var l = new List<DriveRow>();
    foreach (var d in DriveInfo.GetDrives()) {
      try {
        if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
        var r = new DriveRow { Letter = d.Name.Substring(0, 1).ToUpper(), Size = d.TotalSize, Free = d.AvailableFreeSpace };
        string[] i; if (diskInfo.TryGetValue(r.Letter, out i)) { r.Kind = i[0]; r.Health = i[1]; }
        l.Add(r);
      } catch { }
    }
    drives = l; UpdateIcon(); Redraw();
  }
  DriveRow SysDrive() { foreach (var d in drives) if (d.Letter == sysLetter) return d; return null; }
  static int Status(DriveRow d) { if (d.Health == "Warning" || d.Health == "Unhealthy") return 2; double f = (double)d.Free / Math.Max(1, d.Size); return f < 0.05 ? 2 : f < 0.10 ? 1 : 0; }
  static Color StColor(int s) { return s == 2 ? Red : s == 1 ? Orange : Green; }

  void StartWatchers() {
    string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    var paths = new List<string> { Cleaner.Temp };
    foreach (var n in new[] { ".claude", ".codex", ".gemini", ".cursor", ".continue", ".aider", ".windsurf", ".codeium", ".qwen", ".kiro", ".opencode", ".cline", ".copilot", ".goose" })
      paths.Add(Path.Combine(home, n));
    foreach (var p in paths) {
      if (!Directory.Exists(p)) continue;
      try {
        var w = new FileSystemWatcher(p) { IncludeSubdirectories = true, InternalBufferSize = 65536,
          NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite };
        w.Created += OnFs; w.Changed += OnFs; w.EnableRaisingEvents = true; watchers.Add(w);
      } catch { }
    }
  }
  static int Classify(string p) {
    string l = p.ToLowerInvariant();
    if (l.Contains("\\.claude") || l.Contains("\\temp\\claude") || l.Contains("anthropic")) return 0;
    if (l.Contains("codex")) return 1;
    if (l.Contains("gemini") || l.Contains("antigravity")) return 2;
    if (l.Contains("cursor")) return 3;
    if (l.Contains("\\cdp-") || l.Contains("playwright") || l.Contains("headless") || l.Contains("puppeteer")) return 4;
    return 5;
  }
  // Watcher threads: count bytes each harness adds (growth of each file); big writes go to the feed.
  void OnFs(object s, FileSystemEventArgs e) {
    long len; try { var fi = new FileInfo(e.FullPath); if (!fi.Exists) return; len = fi.Length; } catch { return; }
    int k = Classify(e.FullPath);
    lock (sync) {
      long prev; lastSize.TryGetValue(e.FullPath, out prev);
      if (lastSize.Count > 5000) lastSize.Clear();      // shortcut: bounded memory; a file seen again after a clear counts in full
      lastSize[e.FullPath] = len;
      long d = len - prev; if (d > 0) srcs[k].Bytes += d;
      if (d >= (1 << 20)) AddFeedLocked(srcs[k].Name + " wrote " + Fmt(d));
    }
  }
  void AddFeed(string s) { lock (sync) AddFeedLocked(s); }
  void AddFeedLocked(string s) { feed.AddFirst(DateTime.Now.ToString("HH:mm") + "  " + s); while (feed.Count > 5) feed.RemoveLast(); }
  void Note(string s) { note = s; noteAt = DateTime.Now; AddFeed(s); UI(Redraw); }

  // ---------- mechanisms ----------
  // Free-space reserve: keep 15% of the system drive free. Non-destructive steps first (compress, dedupe);
  // deleting leftovers only if auto-clean is on. Mechanisms run daily, or every 6 h while below the reserve.
  void MaybeAuto() {
    var sys = SysDrive(); if (sys == null) return;
    bool below = optReserve && sys.Free * 100 < sys.Size * 15;
    double since = (DateTime.Now - lastMech).TotalHours;
    if (since >= 24 || (below && since >= 6)) RunMechanisms();
    if (!autoClean) return;
    bool low = below || sys.Free < (20L << 30) || sys.Free * 10 < sys.Size;
    if (low || (DateTime.Now - lastAuto).TotalHours >= 6) Clean(low ? 1 : 3, true);
  }
  void RunMechanisms() {
    if (Interlocked.Exchange(ref mechBusy, 1) == 1) return;
    try {
      lastMech = DateTime.Now;
      if (optCompress) {
        long before = FreeAll(); int n; Compress.Run(true, out cmpLogical, out cmpDisk, out n);
        long got = Math.Max(0, FreeAll() - before);
        if (n > 0 && got >= (1 << 20)) Note("Compressed " + n + " transcripts, " + Fmt(got) + " freed");
      }
      if (optDedupe) {
        int n; long s = Dedupe.Run(Dedupe.Roots(), out n);
        if (n > 0) { dedupSaved += s; SaveSettings(); Note("Linked " + n + " duplicates, " + Fmt(s) + " saved"); }
      }
    } finally { mechBusy = 0; }
  }
  void Toggle(int row) {
    switch (row) {
      case 0:
        if (Interlocked.Exchange(ref routerBusy, 1) == 1) return;
        ThreadPool.QueueUserWorkItem(_ => {
          try {
            string root = spillRoot ?? Spill.PickRoot();
            if (!routed && root == null) { Note("No other NTFS drive has 50 GB free"); return; }
            var msgs = Spill.Targets.Select(t => routed ? Spill.Off(t) : Spill.On(t, root)).ToList();
            routed = Spill.Any(); if (routed) spillRoot = root;
            Note(msgs.FirstOrDefault(m => m.Contains("close")) ?? (routed ? "Scratch now goes to " + root : "Scratch is back on " + sysLetter + ":"));
          } finally { routerBusy = 0; UI(() => { SyncSwitches(); Animate(); }); }
        });
        break;
      case 1: optCompress = !optCompress; break;
      case 2: optDedupe = !optDedupe; break;
      case 3: optReserve = !optReserve; break;
      case 4: autoClean = !autoClean; miAuto.Checked = autoClean; break;
    }
    if (row > 0) SaveSettings();
    if ((row == 1 && optCompress) || (row == 2 && optDedupe)) { lastMech = DateTime.MinValue; ThreadPool.QueueUserWorkItem(_ => RunMechanisms()); }
    SyncSwitches(); Animate();
  }
  void SyncSwitches() {
    bool[] on = { routerBusy == 1 ? !routed : routed, optCompress, optDedupe, optReserve, autoClean };
    for (int i = 0; i < 5; i++) sw[i].Target = on[i] ? 1 : 0;
  }
  void StartClean() { busy = 1; Redraw(); ThreadPool.QueueUserWorkItem(_ => { busy = 0; Clean(3, false); }); }
  void Clean(int days, bool auto) {
    if (Interlocked.Exchange(ref busy, 1) == 1) return;
    try {
      int kept; var items = Cleaner.FindSafe(days, out kept);
      long before = FreeAll(); Cleaner.Delete(items); long freed = Math.Max(0, FreeAll() - before);
      lastAuto = DateTime.Now;
      Note((auto ? "Auto-clean freed " : "Freed ") + Fmt(freed) + " \u00B7 " + kept + " folders kept");
    } finally { busy = 0; }
    UpdateCleanable();
    UI(RefreshDrives);
  }
  static long FreeAll() { long s = 0; foreach (var d in DriveInfo.GetDrives()) try { if (d.DriveType == DriveType.Fixed && d.IsReady) s += d.AvailableFreeSpace; } catch { } return s; }
  void UpdateCleanable() { int k; long s = 0; foreach (var i in Cleaner.FindSafe(3, out k)) s += i.Bytes; cleanable = s; keptCount = k; }
  void OpenFull() {
    if (scriptPath == null) return;
    Process.Start(new ProcessStartInfo("powershell.exe", "-NoExit -ExecutionPolicy Bypass -File \"" + scriptPath + "\" -Clean") { UseShellExecute = true });
  }

  // ---------- presence: rise from the tray, leave the same way ----------
  void Toggle() {
    bool closingByThisClick = open.Target == 0 && (DateTime.Now - deactivatedAt).TotalMilliseconds < 350;
    if (Visible && open.Target == 1) HidePanel();
    else if (!closingByThisClick) ShowPanel();
  }
  void Place() {
    var wa = Screen.PrimaryScreen.WorkingArea;
    baseX = wa.Right - (int)((W + M + 12) * S); baseY = wa.Bottom - (int)((H + M + 12) * S);
  }
  void ShowPanel() {
    allowShow = true; RefreshDrives(); Place(); SyncSwitches();
    if (!Visible) { open.Value = 0; Push(); Show(); }
    Activate(); open.Target = 1; Animate();
  }
  void HidePanel() { open.Target = 0; confirmUntil = DateTime.MinValue; Animate(); }
  protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); if (Visible && open.Target == 1) { deactivatedAt = DateTime.Now; HidePanel(); } }
  protected override void OnKeyDown(KeyEventArgs e) {
    if (e.KeyCode == Keys.Escape) HidePanel();
    else if (e.KeyCode == Keys.Tab || e.KeyCode == Keys.Right) SelectTab((tab + 1) % 3);
    else if (e.KeyCode == Keys.Left) SelectTab((tab + 2) % 3);
    base.OnKeyDown(e);
  }
  void SelectTab(int t) { tab = t; seg.Target = t; Animate(); }

  void Animate() {
    if (reducedMotion) { open.Snap(); seg.Snap(); foreach (var s in sw) s.Snap(); press.Snap(); Frame(); return; }
    lastFrame = clock.Elapsed.TotalSeconds; if (!anim.Enabled) anim.Start();
  }
  void Frame() {
    double now = clock.Elapsed.TotalSeconds, dt = Math.Min(0.05, Math.Max(0.001, now - lastFrame)); lastFrame = now;
    bool moving = false;
    foreach (var s in new[] { open, seg, press }.Concat(sw)) if (s.Moving) moving |= s.Step(dt);
    if (open.Target == 0 && !open.Moving) { anim.Stop(); if (Visible) Hide(); return; }
    Push();
    if (!moving) anim.Stop();
  }
  void Redraw() { if (Visible && !anim.Enabled) Push(); }

  // ---------- input: feedback on press, action on release ----------
  PointF Logical(MouseEventArgs e) { return new PointF(e.X / S - M, e.Y / S - M); }
  int HitAt(PointF p) { for (int i = hits.Count - 1; i >= 0; i--) if (hits[i].R.Contains(p)) return hits[i].Id; return -1; }
  protected override void OnMouseMove(MouseEventArgs e) {
    int h = HitAt(Logical(e)); Cursor = h >= 0 ? Cursors.Hand : Cursors.Default;
    if (h != hover) { hover = h; Redraw(); }
  }
  protected override void OnMouseLeave(EventArgs e) { hover = -1; pressed = -1; press.Target = 0; Animate(); }
  protected override void OnMouseDown(MouseEventArgs e) {
    if (e.Button != MouseButtons.Left) return;
    pressed = HitAt(Logical(e)); press.Target = pressed >= 0 ? 1 : 0; Animate();
  }
  protected override void OnMouseUp(MouseEventArgs e) {
    int h = HitAt(Logical(e)), p = pressed; pressed = -1; press.Target = 0;
    if (h == p && h >= 0) Act(h);
    Animate();
  }
  void Act(int id) {
    if (id == H_MENU) tray.ContextMenuStrip.Show(Cursor.Position);
    else if (id >= H_SEG && id < H_SEG + 3) SelectTab(id - H_SEG);
    else if (id >= H_ROW && id < H_ROW + 5) Toggle(id - H_ROW);
    else if (id == H_CLEAN && busy == 0 && cleanable > 0) {
      if (DateTime.Now < confirmUntil) { confirmUntil = DateTime.MinValue; StartClean(); }
      else confirmUntil = DateTime.Now.AddSeconds(4);   // destructive: a second click confirms, no dialog
    }
    else if (id == H_FULL) OpenFull();
    else if (id == H_SITE) try { Process.Start(new ProcessStartInfo("https://konkomaji.com") { UseShellExecute = true }); } catch { }
  }

  // ---------- tray icon ----------
  void UpdateIcon() {
    var sys = SysDrive(); int st = sys == null ? 0 : Status(sys);
    string tip = sys == null ? "Lethe" : "Lethe \u00B7 " + sys.Letter + ": " + Fmt(sys.Free) + " free";
    tray.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
    if (st == iconState) return; iconState = st;
    using (var bmp = Art.Render(32, st == 0 ? Art.Memory : StColor(st))) {
      IntPtr h = bmp.GetHicon(); var old = tray.Icon; tray.Icon = Icon.FromHandle(h);
      if (iconHandle != IntPtr.Zero) DestroyIcon(iconHandle); iconHandle = h; if (old != null) old.Dispose();
    }
  }

  // ---------- rendering ----------
  void Push() {
    if (!IsHandleCreated) return;
    int pw = (int)Math.Ceiling((W + 2 * M) * S), ph = (int)Math.Ceiling((H + 2 * M) * S);
    using (var bmp = new Bitmap(pw, ph, PixelFormat.Format32bppPArgb)) {
      try { using (var g = Graphics.FromImage(bmp)) Render(g); }
      catch (ExternalException) { return; }   // a failed draw skips this frame; the tray guard keeps running
      double t = Math.Max(0, Math.Min(1, open.Value));
      IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen), hb = bmp.GetHbitmap(Color.FromArgb(0)), old = SelectObject(mem, hb);
      try {
        var size = new SIZE(pw, ph); var src = new POINT(0, 0);
        var dst = new POINT(baseX, baseY + (int)Math.Round((1 - t) * 16 * S));   // rises 16 px out of the taskbar
        var bl = new BLEND { Op = 0, Flags = 0, Alpha = (byte)Math.Round(255 * t), Format = 1 };
        UpdateLayeredWindow(Handle, screen, ref dst, ref size, mem, ref src, 0, ref bl, 2);
      } finally { SelectObject(mem, old); DeleteObject(hb); DeleteDC(mem); ReleaseDC(IntPtr.Zero, screen); }
    }
  }

  void RenderDocs(string path) {   // --render: one PNG per tab, with real alpha, for the README
    open.Target = 1; open.Snap(); var dirName = Path.GetDirectoryName(Path.GetFullPath(path)); var stem = Path.GetFileNameWithoutExtension(path);
    string[] names = { "", "-activity", "-drives" };
    for (int t = 0; t < 3; t++) {
      tab = t; seg.Target = t; seg.Snap();
      int pw = (int)Math.Ceiling((W + 2 * M) * S), ph = (int)Math.Ceiling((H + 2 * M) * S);
      using (var bmp = new Bitmap(pw, ph, PixelFormat.Format32bppArgb)) {
        using (var g = Graphics.FromImage(bmp)) Render(g);
        bmp.Save(Path.Combine(dirName, stem + names[t] + ".png"), ImageFormat.Png);
      }
    }
  }

  void Render(Graphics g) {
    g.Clear(Color.Transparent);
    g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
    g.ScaleTransform(S, S);
    var panel = new RectangleF(M, M, W, H);
    for (int i = 12; i >= 1; i--) {   // soft shadow: stacked, expanding, faint layers
      float k = i * 1.6f; var r = new RectangleF(panel.X - k, panel.Y - k + 8, panel.Width + 2 * k, panel.Height + 2 * k);
      using (var p = Art.Round(r, 16 + k)) using (var b = new SolidBrush(Color.FromArgb((int)(5 + 1.2 * (12 - i)), 0, 0, 0))) g.FillPath(b, p);
    }
    using (var p = Art.Round(panel, 16)) {
      using (var b = new SolidBrush(Bg)) g.FillPath(b, p);
      using (var pen = new Pen(Color.FromArgb(28, 255, 255, 255), 1f / S)) g.DrawPath(pen, p);
    }
    g.TranslateTransform(M, M);
    hits.Clear();

    var sys = SysDrive(); int st = sys == null ? 0 : Status(sys); Color sc = StColor(st);

    // header
    T(g, "Lethe", fTitle, Label, 18, 15);
    var menuR = new RectangleF(W - 18 - 30, 12, 30, 30); AddHit(menuR, H_MENU);
    if (hover == H_MENU || pressed == H_MENU) using (var b = new SolidBrush(pressed == H_MENU ? Pressed : Group)) g.FillEllipse(b, menuR);
    using (var b = new SolidBrush(Label2)) for (int i = -1; i <= 1; i++) g.FillEllipse(b, menuR.X + 15 + i * 6 - 1.6f, menuR.Y + 15 - 1.6f, 3.2f, 3.2f);

    // hero: the one thing that matters
    if (sys != null) {
      T(g, Fmt(sys.Free), fHero, Label, 15, 48);
      string label = st == 2 ? "Nearly full" : st == 1 ? "Low" : "Healthy";
      float lw = g.MeasureString(label, fCapS).Width; var pill = new RectangleF(W - 18 - lw - 22, 60, lw + 22, 22);
      using (var p = Art.Round(pill, 11)) using (var b = new SolidBrush(Color.FromArgb(40, sc))) g.FillPath(b, p);
      using (var b = new SolidBrush(sc)) g.FillEllipse(b, pill.X + 9, pill.Y + 8, 6, 6);
      T(g, label, fCapS, sc, pill.X + 17, pill.Y + 4);
      T(g, "free of " + Fmt(sys.Size) + " on " + sys.Letter + ":" + (sys.Kind != "" ? " \u00B7 " + sys.Kind : ""), fBody, Label2, 18, 92);
      Bar(g, new RectangleF(18, 118, W - 36, 6), 1 - (float)sys.Free / Math.Max(1, sys.Size), sc);
    }
    bool fresh = note != "" && (DateTime.Now - noteAt).TotalSeconds < 8;
    int onCount = (routed ? 1 : 0) + (optCompress ? 1 : 0) + (optDedupe ? 1 : 0) + (optReserve ? 1 : 0) + (autoClean ? 1 : 0);
    T(g, Fit(g, fresh ? note : onCount + " of 5 protections on \u00B7 writing " + Fmt(nowRate) + "/s", fCap, W - 36), fCap, fresh ? Green : Label3, 18, 132);

    // segmented control
    var segR = new RectangleF(16, 158, W - 32, 32);
    using (var p = Art.Round(segR, 9)) using (var b = new SolidBrush(Group)) g.FillPath(b, p);
    float pw2 = (segR.Width - 4) / 3f;
    var pillR = new RectangleF(segR.X + 2 + (float)seg.Value * pw2, segR.Y + 2, pw2, segR.Height - 4);
    using (var p = Art.Round(pillR, 7)) using (var b = new SolidBrush(Seg)) g.FillPath(b, p);
    string[] tabs = { "Protection", "Activity", "Drives" };
    for (int i = 0; i < 3; i++) {
      var r = new RectangleF(segR.X + 2 + i * pw2, segR.Y, pw2, segR.Height); AddHit(r, H_SEG + i);
      Center(g, tabs[i], fCapS, i == tab ? Label : Label2, r.X + r.Width / 2, r.Y + 9);
    }

    float y0 = 206;
    if (tab == 0) RenderProtection(g, y0, sys);
    else if (tab == 1) RenderActivity(g, y0);
    else RenderDrives(g, y0);

    // signature: a quiet line on every tab; the name opens konkomaji.com
    using (var pen = new Pen(Sep, 1f / S)) g.DrawLine(pen, 18, H - 30, W - 18, H - 30);
    string by = "Built by", name = "Konko Maji";
    float bw = g.MeasureString(by, fCap).Width + 4, nw = g.MeasureString(name, fCapS).Width, bx = (W - bw - nw) / 2 + 2;
    T(g, by, fCap, Label3, bx, H - 23);
    var nr = new RectangleF(bx + bw, H - 25, nw, 18); AddHit(nr, H_SITE);
    T(g, name, fCapS, hover == H_SITE ? Blue : Label2, nr.X, H - 23);
  }

  void RenderProtection(Graphics g, float y0, DriveRow sys) {
    long need = sys == null ? 0 : Math.Max(0, sys.Size * 15 / 100 - sys.Free);
    string[] titles = { "Lifetime router", "Compress history", "Collapse duplicates", "Keep 15% free", "Auto-clean leftovers" };
    string[] subs = {
      routerBusy == 1 ? "Switching\u2026" : routed ? "Scratch \u2192 " + spillRoot + "HarnessSpill" : "Scratch still lands on this SSD",
      cmpLogical > 0 ? Fmt(cmpLogical) + " stored in " + Fmt(cmpDisk) : "Shrinks transcripts, keeps every byte",
      dedupSaved > 0 ? Fmt(dedupSaved) + " saved with hard links" : "Links identical downloads",
      need > 0 ? Fmt(need) + " short of the reserve" : "Reserve met",
      "Deletes old scratch every 6 hours" };
    const float rh = 54;
    var card = new RectangleF(16, y0, W - 32, rh * 5);
    using (var p = Art.Round(card, 12)) using (var b = new SolidBrush(Group)) g.FillPath(b, p);
    for (int i = 0; i < 5; i++) {
      var row = new RectangleF(card.X, y0 + i * rh, card.Width, rh); AddHit(row, H_ROW + i);
      if (pressed == H_ROW + i) using (var p = RowPath(row, 12, i == 0, i == 4)) using (var b = new SolidBrush(Pressed)) g.FillPath(b, p);
      T(g, titles[i], fBody, Label, 32, row.Y + 9);
      T(g, Fit(g, subs[i], fCap, W - 32 - 16 - 70), fCap, Label2, 32, row.Y + 29);
      Switch(g, new RectangleF(card.Right - 16 - 44, row.Y + 14, 44, 26), (float)sw[i].Value);
      if (i < 4) using (var pen = new Pen(Sep, 1f / S)) g.DrawLine(pen, 32, row.Bottom, card.Right, row.Bottom);
    }

    // primary action, with a second-click confirm because deleting cannot be undone
    var btn = new RectangleF(16, card.Bottom + 16, W - 32, 44); AddHit(btn, H_CLEAN);
    bool confirm = DateTime.Now < confirmUntil, can = busy == 0 && cleanable > 0;
    Color bc = !can ? Group : confirm ? Red : Blue;
    string bt = busy == 1 ? "Cleaning\u2026" : cleanable < 0 ? "Measuring leftovers\u2026" : cleanable == 0 ? "No leftovers to clean"
              : confirm ? "Click again to delete " + Fmt(cleanable) : "Clean " + Fmt(cleanable) + " of leftovers";
    var st = g.Save();
    if (pressed == H_CLEAN && can) { float k = 1 - 0.03f * (float)press.Value; g.TranslateTransform(btn.X + btn.Width / 2, btn.Y + btn.Height / 2); g.ScaleTransform(k, k); g.TranslateTransform(-(btn.X + btn.Width / 2), -(btn.Y + btn.Height / 2)); }
    using (var p = Art.Round(btn, 12)) using (var b = new SolidBrush(hover == H_CLEAN && can ? Lighten(bc, 14) : bc)) g.FillPath(b, p);
    Center(g, bt, fBtn, can ? Label : Label2, btn.X + btn.Width / 2, btn.Y + 13);
    g.Restore(st);

    float cy = btn.Bottom + 12;
    T(g, keptCount + " folders kept by the guard", fCap, Label3, 18, cy);
    if (scriptPath != null) {
      string link = "Full cleaner\u2026"; float lw = g.MeasureString(link, fCap).Width;
      var lr = new RectangleF(W - 18 - lw, cy - 2, lw, 18); AddHit(lr, H_FULL);
      T(g, link, fCap, hover == H_FULL ? Lighten(Blue, 30) : Blue, lr.X, cy);
    }
  }

  void RenderActivity(Graphics g, float y0) {
    T(g, "Writing to " + sysLetter + ": now", fCap, Label2, 18, y0);
    T(g, Fmt(nowRate) + "/s", fNum, Label, 16, y0 + 14);
    RT(g, "Since start", fCap, Label2, W - 18, y0);
    RT(g, Fmt(writtenTotal), fSemi, Label, W - 18, y0 + 18);

    var r = new RectangleF(18, y0 + 58, W - 36, 54);
    float max = 1; foreach (var v in hist) if (v > max) max = v;
    var pts = new PointF[60];
    for (int i = 0; i < 60; i++) { float v = hist[(histPos + i) % 60]; pts[i] = new PointF(r.X + r.Width * i / 59f, r.Bottom - 2 - (r.Height - 4) * v / max); }
    using (var path = new GraphicsPath()) {
      path.AddCurve(pts, 0.4f); path.AddLine(r.Right, r.Bottom, r.X, r.Bottom); path.CloseFigure();
      using (var b = new LinearGradientBrush(r, Color.FromArgb(70, Blue), Color.FromArgb(0, Blue), 90f)) g.FillPath(b, path);
    }
    using (var p = new Pen(Blue, 1.6f) { LineJoin = LineJoin.Round }) g.DrawCurve(p, pts, 0.4f);
    using (var p = new Pen(Sep, 1f / S)) g.DrawLine(p, r.X, r.Bottom, r.Right, r.Bottom);
    RT(g, "Peak " + Fmt(max) + "/s \u00B7 last minute", fCap, Label3, W - 18, r.Bottom + 4);

    float hy = r.Bottom + 26;
    T(g, "Written by", fCap, Label2, 18, hy);
    Src[] snap; lock (sync) snap = srcs.Select(z => new Src(z.Name, z.Col) { Bytes = z.Bytes }).ToArray();
    const float rh = 28;
    var card = new RectangleF(16, hy + 18, W - 32, rh * snap.Length);
    using (var p = Art.Round(card, 12)) using (var b = new SolidBrush(Group)) g.FillPath(b, p);
    for (int i = 0; i < snap.Length; i++) {
      float ry = card.Y + i * rh;
      using (var b = new SolidBrush(snap[i].Col)) g.FillEllipse(b, 32, ry + 10, 8, 8);
      T(g, snap[i].Name, fBody, Label, 48, ry + 6);
      RT(g, snap[i].Bytes > 0 ? Fmt(snap[i].Bytes) : "\u2014", fCap, Label2, card.Right - 16, ry + 8);
      if (i < snap.Length - 1) using (var pen = new Pen(Sep, 1f / S)) g.DrawLine(pen, 48, ry + rh, card.Right, ry + rh);
    }
    string last; lock (sync) last = feed.Count > 0 ? feed.First.Value : "Watching harness folders\u2026";
    T(g, Fit(g, last, fCap, W - 36), fCap, Label3, 18, card.Bottom + 10);
  }

  void RenderDrives(Graphics g, float y0) {
    var dl = drives; const float rh = 60;
    var card = new RectangleF(16, y0, W - 32, Math.Max(1, dl.Count) * rh);
    using (var p = Art.Round(card, 12)) using (var b = new SolidBrush(Group)) g.FillPath(b, p);
    for (int i = 0; i < dl.Count; i++) {
      var d = dl[i]; float ry = card.Y + i * rh; int s = Status(d); Color c = StColor(s);
      T(g, d.Letter + ":", fSemi, Label, 32, ry + 11);
      T(g, (d.Kind + " " + d.Health).Trim(), fCap, Label2, 60, ry + 13);
      RT(g, Fmt(d.Free) + " free", fCap, s == 0 ? Label2 : c, card.Right - 16, ry + 13);
      Bar(g, new RectangleF(32, ry + 37, card.Width - 32, 5), 1 - (float)d.Free / Math.Max(1, d.Size), s == 0 ? Seg : c);
      if (i < dl.Count - 1) using (var pen = new Pen(Sep, 1f / S)) g.DrawLine(pen, 32, ry + rh, card.Right, ry + rh);
    }
    float cy = card.Bottom + 12;
    T(g, "Router target: " + (Spill.PickRoot() ?? "none with 50 GB free"), fCap, Label3, 18, cy);
    if (scriptPath != null) {
      string link = "Full report\u2026"; float lw = g.MeasureString(link, fCap).Width;
      var lr = new RectangleF(W - 18 - lw, cy - 2, lw, 18); AddHit(lr, H_FULL);
      T(g, link, fCap, hover == H_FULL ? Lighten(Blue, 30) : Blue, lr.X, cy);
    }
  }

  // ---------- drawing helpers ----------
  void AddHit(RectangleF r, int id) { hits.Add(new Hit { R = r, Id = id }); }
  void Switch(Graphics g, RectangleF r, float v) {
    v = Math.Max(0, Math.Min(1, v));
    using (var p = Art.Round(r, r.Height / 2)) using (var b = new SolidBrush(Mix(SwitchOff, Green, v))) g.FillPath(b, p);
    float d = r.Height - 4, x = r.X + 2 + (r.Width - r.Height) * v;
    using (var b = new SolidBrush(Color.FromArgb(50, 0, 0, 0))) g.FillEllipse(b, x, r.Y + 3, d, d);
    using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, x, r.Y + 2, d, d);
  }
  static void Bar(Graphics g, RectangleF r, float f, Color c) {
    f = Math.Max(0, Math.Min(1, f));
    using (var p = Art.Round(r, r.Height / 2)) using (var b = new SolidBrush(Sep)) g.FillPath(b, p);
    if (f > 0) using (var p = Art.Round(new RectangleF(r.X, r.Y, Math.Max(r.Height, r.Width * f), r.Height), r.Height / 2)) using (var b = new SolidBrush(c)) g.FillPath(b, p);
  }
  static GraphicsPath RowPath(RectangleF r, float rad, bool top, bool bottom) {
    var p = new GraphicsPath(); float d = rad * 2;
    if (top) { p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); } else { p.AddLine(r.X, r.Y, r.Right, r.Y); }
    if (bottom) { p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); } else { p.AddLine(r.Right, r.Bottom, r.X, r.Bottom); }
    p.CloseFigure(); return p;
  }
  static Color Mix(Color a, Color b, float t) { return Color.FromArgb(255, (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t)); }
  static Color Lighten(Color c, int k) { return Color.FromArgb(c.A, Math.Min(255, c.R + k), Math.Min(255, c.G + k), Math.Min(255, c.B + k)); }
  static void T(Graphics g, string s, Font f, Color c, float x, float y) { using (var b = new SolidBrush(c)) g.DrawString(s, f, b, x, y); }
  static void RT(Graphics g, string s, Font f, Color c, float right, float y) { T(g, s, f, c, right - g.MeasureString(s, f).Width, y); }
  static void Center(Graphics g, string s, Font f, Color c, float cx, float y) { T(g, s, f, c, cx - g.MeasureString(s, f).Width / 2, y); }
  static string Fit(Graphics g, string s, Font f, float max) {
    if (g.MeasureString(s, f).Width <= max) return s;
    while (s.Length > 1 && g.MeasureString(s + "\u2026", f).Width > max) s = s.Substring(0, s.Length - 1);
    return s + "\u2026";
  }
  static string Fmt(double b) {
    if (b >= 1073741824) return (b / 1073741824).ToString("0.0") + " GB";
    if (b >= 1048576) return (b / 1048576).ToString("0.0") + " MB";
    if (b >= 1024) return (b / 1024).ToString("0") + " KB";
    return b.ToString("0") + " B";
  }
}
