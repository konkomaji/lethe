<p align="center">
  <img src="docs/banner.png" alt="Lethe: Forgets the scratch. Keeps the memory." width="100%">
</p>

<p align="center">
  <a href="https://github.com/konkomaji/lethe/releases/latest"><img alt="Download" src="https://img.shields.io/badge/download-Lethe.zip-0A84FF?style=for-the-badge&logo=windows&logoColor=white"></a>
</p>

<p align="center">
  <img alt="Windows 10 | 11" src="https://img.shields.io/badge/Windows-10%20%7C%2011-1C1C1E?style=flat-square&logo=windows&logoColor=white">
  <img alt="No dependencies" src="https://img.shields.io/badge/dependencies-none-30D158?style=flat-square">
  <img alt="RAM" src="https://img.shields.io/badge/RAM-~45%20MB-64D2FF?style=flat-square">
  <a href="https://github.com/konkomaji/lethe/actions/workflows/ci.yml"><img alt="CI" src="https://img.shields.io/github/actions/workflow/status/konkomaji/lethe/ci.yml?branch=main&style=flat-square&label=CI"></a>
  <a href="https://github.com/konkomaji/lethe/releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/konkomaji/lethe?style=flat-square&color=0A84FF"></a>
  <a href="LICENSE"><img alt="MIT License" src="https://img.shields.io/badge/license-MIT-FF9F0A?style=flat-square"></a>
  <a href="#research-basis"><img alt="12 papers" src="https://img.shields.io/badge/research-12%20arXiv%20papers-BF5AF2?style=flat-square"></a>
</p>

<p align="center">
  <a href="#install"><b>Install</b></a> &nbsp;·&nbsp;
  <a href="#how-it-works"><b>How it works</b></a> &nbsp;·&nbsp;
  <a href="#architecture"><b>Architecture</b></a> &nbsp;·&nbsp;
  <a href="#safety-guarantees"><b>Safety</b></a> &nbsp;·&nbsp;
  <a href="#research-basis"><b>Research</b></a> &nbsp;·&nbsp;
  <a href="CONTRIBUTING.md"><b>Contribute</b></a>
</p>

<br>

<h2 align="center">Claude Code, Cursor and Codex are quietly filling your SSD.<br>Lethe stops it, without deleting a single chat.</h2>

<p align="center">
  Lethe is a free Windows tray app. It moves AI-agent temp files off your SSD, compresses chat history<br>
  instead of deleting it, and keeps 15% of your drive free. Your memory files and transcripts are never touched.
</p>

<br>

<table>
  <tr>
    <td align="center" width="33%"><img src="docs/screenshot.png" alt="Lethe Protection tab: lifetime router, compress history, collapse duplicates, keep 15% free"><br><b>Gave back 610 MB of chat history space.</b><br><sub>Every transcript still opens, line for line.</sub></td>
    <td align="center" width="33%"><img src="docs/screenshot-activity.png" alt="Lethe Activity tab: live SSD write rate per AI coding agent"><br><b>See which agent is writing, live.</b><br><sub>Claude Code, Codex, Cursor, Gemini, agent browsers.</sub></td>
    <td align="center" width="33%"><img src="docs/screenshot-drives.png" alt="Lethe Drives tab: free space, SSD or HDD, and health for every drive"><br><b>Every drive, at a glance.</b><br><sub>SSD or HDD, health and free space.</sub></td>
  </tr>
</table>

<br>

## Your AI coding agent never cleans up

Every AI coding agent writes temp files, downloads tools, opens throwaway browsers and logs every conversation.
None of them deletes the leftovers. A study of the source code of eleven coding agents found
**no disk-cleanup or retention policy in any of them** ([2609.00006](#research-basis)).

These are real, public bug reports:

- Claude Code temp files filled an entire disk: **771 GB, in a crash loop.** ([report](https://claudeissues.com/issue/46479-claude-code-fills-entire-disk-via-tmp-claude-uid-temp-files-771-gb-crash-loop))
- On Windows, Claude Code left **32,900 native addon files (159 GB) in %TEMP%.** ([report](https://claudeissues.com/issue/24274-bug-windows-napi-rs-native-addon-temp-files-never-cleaned-up-accumulating-100-gb))
- Cursor's `cursor-sandbox-cache` grew to **2.9 GB** and broke the shell with "Disk quota exceeded." ([forum](https://forum.cursor.com/t/cursor-fills-tmp-with-2-9-gb-cursor-sandbox-cache-causing-shell-disk-quota-exceeded-errors/168528))
- A full disk can empty `~/.claude.json` and **wipe your settings and login.** ([report](https://claudeissues.com/issue/24207-bug-no-disk-space-management-claude-grows-unbounded-cascade-failure-destroys-set))

Most cleaners answer with a delete button. Lethe starts earlier: it keeps the temp files off your SSD in the first
place, shrinks what must stay, and deletes only what you allow.

<table>
  <tr>
    <td width="50%" valign="top">

**What piles up**

| | |
|---|---|
| 🗂️ Scratch | temp work folders, downloaded tools, sandboxes |
| 🌐 Throwaway browsers | a full profile per Playwright / CDP run |
| 📜 History | append-only JSONL transcripts, full of screenshots |
| 🧠 Memory | `MEMORY.md`, `CLAUDE.md`, SQLite stores |

</td>
    <td width="50%" valign="top">

**Found on the machine Lethe was built on**

| C: (240 GB SATA SSD) | |
|---|---:|
| Free space | **2 %** |
| Temp folder | 17.6 GB |
| Throwaway browser profiles | 5.2 GB |
| Old agent session scratch | 3.2 GB |
| Transcripts | 1.6 GB |

</td>
  </tr>
</table>

### Why a full SSD wears out faster

An SSD erases in large blocks. When short-lived temp files share a block with long-lived data, the drive must copy the
live data before every erase. This **write amplification** is about **3×** with mixed data and about **1×** when data
is separated by lifetime ([2610.02676](#research-basis)). It gets worse as the drive fills. A write amplification of 2
roughly halves the life of the flash ([2503.11665](#research-basis)).

<br>

## How Lethe protects your SSD without deleting your chats

Lethe sorts every harness file into one of three **lifetime classes**, and gives each class its own rule.
The classes come from the agentic file-system model in [2512.05470](#research-basis):
*"obsolete scratchpads can be pruned automatically, while historical logs may be compressed but never deleted."*

<table>
  <tr>
    <th width="20%">Class</th><th width="40%">Examples</th><th>Lethe's rule</th>
  </tr>
  <tr>
    <td>🌊 <b>Scratch</b><br><sub>minutes to days</sub></td>
    <td><code>Temp\claude\…</code> · <code>cursor-sandbox-cache</code> · <code>cdp-*</code> · <code>playwright*</code></td>
    <td>Route off the SSD · collapse duplicates · prune when old</td>
  </tr>
  <tr>
    <td>📜 <b>History</b><br><sub>forever, append-only</sub></td>
    <td><code>~/.claude/projects/*.jsonl</code> · <code>~/.codex/sessions</code> · Gemini chats</td>
    <td>Compress in place · <b>never delete</b></td>
  </tr>
  <tr>
    <td>⚪ <b>Memory</b><br><sub>forever, mutable</sub></td>
    <td><code>MEMORY.md</code> · <code>CLAUDE.md</code> · <code>AGENTS.md</code> · settings · SQLite</td>
    <td><b>Never touched</b></td>
  </tr>
</table>

### Five mechanisms

| | Mechanism | What it does | Deletes? |
|:-:|---|---|:-:|
| **1** | **Lifetime router** | Turns harness scratch folders into junctions to a roomy second drive. Harnesses keep their paths; the bytes land off the SSD. | No |
| **2** | **Compress history** | Compresses idle transcripts in place with Windows' built-in LZX. Same path, same bytes, same timestamp. | No |
| **3** | **Collapse duplicates** | Finds identical large binaries in harness scratch (SHA-256) and turns copies into hard links. | No |
| **4** | **Keep 15 % free** | Holds a free-space reserve on the system drive. Runs the safe steps every 6 h while below it. | No |
| **5** | **Auto-clean leftovers** | Deletes old harness scratch. **Off** until you switch it on. | Yes, opt-in |

### Live monitor

- **Write rate** to the system drive from the Windows performance counter, with a one-minute graph.
- **Who is writing:** bytes added per harness, attributed live by file-system watchers.
- **Drives:** every fixed drive with type (SSD / HDD), health and free space.
- **Tray icon:** the river icon's dot turns white, amber or red with the system drive's status.

<br>

## Install

### Option A: download (recommended)

1. Open **[Releases](https://github.com/konkomaji/lethe/releases/latest)** and download `Lethe.zip`.
2. Unzip it anywhere you keep apps, for example `C:\Apps\Lethe`. Keep the `fonts` and `scripts` folders next to `Lethe.exe`.
3. Double-click **`Lethe.exe`**. The river icon appears in the tray (check the `^` overflow arrow).
4. Optional: right-click the icon → **Start with Windows**.

> Every release is built, tested and packaged by [GitHub Actions](https://github.com/konkomaji/lethe/actions/workflows/release.yml),
> with SHA-256 checksums and a build provenance attestation ([how to verify](docs/signing.md#verify-a-release)).
> If Windows SmartScreen warns on first run, click **More info**, then **Run anyway**, or build it yourself (Option B).
### Option B: build from source (about 5 seconds)

No SDK, no Visual Studio. Lethe compiles with the C# compiler that ships with every Windows 10 / 11.

```bat
git clone https://github.com/konkomaji/lethe.git
cd lethe
build.cmd
Lethe.exe --selftest   &:: optional: runs the built-in checks, writes selftest.txt
Lethe.exe
```

### First run checklist

| Step | Where | Why |
|---|---|---|
| Open the panel | Left-click the tray icon | See free space and status |
| Leave **Compress history** and **Collapse duplicates** on | Protection tab | Frees space, deletes nothing |
| Switch on the **Lifetime router** | Close your AI harness first, then click the row | Moves scratch writes off the SSD |
| Decide on **Auto-clean** | Protection tab | Only if you want Lethe to delete old scratch |
| **Start with Windows** | Right-click menu | Keeps the guard running |

### Uninstall

1. Turn the **Lifetime router** off (this restores the normal scratch folders).
2. Right-click the tray icon → untick **Start with Windows** → **Quit Lethe**.
3. Delete the Lethe folder and `%APPDATA%\Lethe`.

Compressed transcripts stay compressed and keep working. Nothing else is left behind.

<br>

## Use

| Action | How |
|---|---|
| Open / close the panel | Left-click the tray icon · `Esc` closes |
| Switch tabs | Click, or `←` `→` / `Tab` |
| Turn a mechanism on or off | Click its row |
| Clean leftovers | Click the blue button, then click again to confirm |
| Settings menu | `•••` in the panel, or right-click the tray icon |

### Command-line companion

`scripts/lethe.ps1` reports every drive and offers an interactive cleaner with eight risk-labelled categories.

```powershell
powershell -ExecutionPolicy Bypass -File scripts\lethe.ps1              # report only, deletes nothing
powershell -ExecutionPolicy Bypass -File scripts\lethe.ps1 -Scan        # + biggest folders and files on every drive
powershell -ExecutionPolicy Bypass -File scripts\lethe.ps1 -Clean       # choose categories, confirm with YES
```

<details>
<summary><b>The eight categories</b></summary>

| # | Category | Risk |
|---|---|---|
| 1 | Harness session scratch | Safe |
| 2 | Harness sandbox & test leftovers | Safe |
| 3 | Agent automation browsers (throwaway profiles, not your browser) | Review |
| 4 | App updater / installer leftovers | Review |
| 5 | Other user temp files | Review |
| 6 | Windows temp | Review |
| 7 | Package & build caches (npm, pip, uv, Gradle, Go…) | Careful |
| 8 | Recycle Bins (shows the original file names) | Review |

</details>

<br>

## Architecture

```mermaid
flowchart LR
  subgraph Harnesses
    CC[Claude Code]:::h
    CX[Codex]:::h
    CU[Cursor]:::h
    GM[Gemini / Antigravity]:::h
    PW[Playwright / CDP]:::h
  end

  subgraph SSD["System SSD (C:)"]
    TMP[(Scratch)]
    HIS[(History .jsonl)]
    MEM[(Memory / settings)]
  end

  HDD[(Second drive<br/>HarnessSpill)]

  subgraph Lethe["Lethe.exe · tray · ~45 MB"]
    W[File-system watchers]
    PC[Disk write counter]
    G{Guard}
    R[1 Router]
    C[2 Compress LZX]
    D[3 Dedupe]
    RS[4 Reserve]
    CL[5 Cleaner · opt-in]
    UI[Panel]
  end

  Harnesses --> TMP & HIS & MEM
  TMP -. junction .-> HDD
  W --> UI
  PC --> UI
  RS --> C & D & CL
  R --> TMP
  C --> HIS
  D --> TMP
  CL --> G --> TMP
  MEM -. never touched .- G

  classDef h fill:#1e232c,stroke:#0A84FF,color:#e8eaed
```

<details>
<summary><b>Reserve decision loop</b></summary>

```mermaid
flowchart TD
  T([Every 30 min and at start]) --> Q{System drive<br/>below 15% free?}
  Q -- no --> DAY{24 h since last run?}
  DAY -- yes --> M[Compress history<br/>Collapse duplicates]
  DAY -- no --> AC
  Q -- yes --> SIX{6 h since last run?}
  SIX -- yes --> M
  SIX -- no --> AC
  M --> AC{Auto-clean on?}
  AC -- no --> END([Done · nothing deleted])
  AC -- yes --> CL[Delete leftovers older than<br/>1 day if low, else 3 days]
  CL --> GUARD{Guard match or<br/>recently used?}
  GUARD -- yes --> KEEP[Keep]
  GUARD -- no --> DEL[Delete]
```

</details>

<details>
<summary><b>Lifetime router</b></summary>

```mermaid
sequenceDiagram
  participant H as Harness
  participant P as %TEMP%\claude (junction)
  participant E as E:\HarnessSpill\claude
  Note over P,E: Lethe moves the contents with robocopy, then mklink /J
  H->>P: writes scratch (same path as before)
  P->>E: bytes land on the second drive
  Note over H: no config change, no restart
```

</details>

<details>
<summary><b>Source layout</b></summary>

| File | What's in it |
|---|---|
| `src/Lethe.cs` | Entry point · cleaner + guard · LZX compression · dedupe · router · self-test |
| `src/Panel.cs` | Tray panel · springs · per-pixel-alpha window · watchers · reserve loop |
| `src/Art.cs` | The icon, drawn in code · `.ico` writer |
| `scripts/lethe.ps1` | Command-line report and cleaner |
| `build.cmd` | One-line build with the Windows C# compiler |

</details>

### Design

The panel follows Apple's system design principles, built in plain GDI+:

- **One clear status first:** free space, a capacity bar and one sentence. Details live one level deeper, in tabs.
- **Familiar controls:** grouped lists, switches and a segmented control, in the Apple dark system palette.
- **Critically damped springs** (damping 1.0, response 0.25–0.32 s). Every animation starts from the on-screen value, so it can reverse mid-flight.
- **The panel rises from the tray and leaves the same way.**
- **Feedback on press, action on release.** Destructive actions confirm with a second click, not a dialog.
- **Respects "Show animations in Windows" (reduced motion).**
- **Per-pixel-alpha window** for smooth corners and a real soft shadow.
- Type: [Google Sans Code](https://github.com/googlefonts/googlesans-code).

<br>

## Safety guarantees

> [!IMPORTANT]
> Lethe never deletes or moves harness **memory, transcripts, sessions or settings**, and never touches browser or
> app profiles (passwords, cookies, logins, history, bookmarks).

- **Guard.** A scratch folder is kept whole if any file inside matches
  `memory · transcript · session · history · conversation · .jsonl · CLAUDE.md · AGENTS.md · GEMINI.md · cookie · login · password · credential · Local State · Web Data · Bookmarks · Preferences`.
- **In-use protection.** A folder counts as old only if the newest file *inside* it is old, so live sessions survive. Compression skips files another process has open for writing.
- **Timestamps untouched.** Compression never rewrites them. Setting one would also undo WOF compression.
- **Safe swaps.** Dedupe creates the hard link first and swaps second, so a full copy exists at every step.
- **Opt-in deletion.** Auto-clean and Start with Windows are off by default.
- **No junction following** during scans or deletes.

<br>

## What Lethe saved on a real machine

<table>
  <tr>
    <td align="center"><h3>−39 %</h3><sub>Claude Code transcripts on disk<br>1,567 MB → 957 MB</sub></td>
    <td align="center"><h3>−30 %</h3><sub>on an image-heavy transcript<br>(NTFS compression managed −4 %)</sub></td>
    <td align="center"><h3>90 MB</h3><sub>saved by collapsing<br>three copies of ffmpeg</sub></td>
    <td align="center"><h3>~45 MB</h3><sub>RAM · near-zero CPU<br>when hidden</sub></td>
  </tr>
</table>

<sub>Measured on the author's machine: Windows 10, 240 GB SATA SSD at 2 % free. 89 % of the largest transcript was base64
screenshot data, which is why LZX (with entropy coding) beats LZNT1 by so much.</sub>

<br>

## FAQ

<details>
<summary><b>Why is Claude Code using so much disk space?</b></summary>

Claude Code writes session scratch, background-task output and downloaded tools to your temp folder
(`%TEMP%\claude` on Windows), and it keeps every conversation as a JSONL transcript in `~/.claude/projects`.
It does not clean up the temp folder. Transcripts often contain screenshots encoded as base64 text, so they grow fast.
Lethe routes the temp folder to another drive and compresses the transcripts in place.
</details>

<details>
<summary><b>Is it safe to delete Claude Code, Codex or Cursor temp files?</b></summary>

Old scratch folders from finished sessions are safe to delete. Memory files, transcripts and settings are not.
Lethe's guard keeps any folder that contains memory, transcript, session, history, cookie or login files, and it
skips any folder with a recently used file inside, so a running session is never removed.
</details>

<details>
<summary><b>Will Lethe delete my chat history or memory?</b></summary>

No. Transcripts are compressed in place with Windows' built-in LZX compression: same file, same path, same content,
same timestamp. Memory files (`MEMORY.md`, `CLAUDE.md`, `AGENTS.md`) and settings are never touched.
</details>

<details>
<summary><b>How do I stop <code>cursor-sandbox-cache</code> from filling my drive?</b></summary>

Switch on the **Lifetime router** with Cursor closed. Lethe moves `cursor-sandbox-cache` to your roomiest second drive
and links the old path to it, so Cursor keeps working and the bytes stay off your SSD.
</details>

<details>
<summary><b>How do I reduce SSD writes on Windows?</b></summary>

Keep your SSD below about 85% full, move short-lived temp files to another drive, and avoid duplicate copies of the
same large files. Lethe does all three automatically for AI coding tools. Windows-wide tweaks such as turning off
hibernation (`powercfg /h off`) free several more gigabytes; Lethe leaves those choices to you.
</details>

<details>
<summary><b>Does Lethe work on macOS or Linux?</b></summary>

Not yet. Lethe uses Windows features: NTFS junctions, WOF compression and performance counters.
</details>

<details>
<summary><b>Which AI coding tools does Lethe support?</b></summary>

Claude Code, Codex, Cursor, Gemini CLI / Antigravity, Windsurf, Continue, Aider, Cline, Copilot, Qwen, Kiro,
OpenCode, Goose, and Playwright / Puppeteer / CDP browsers opened by agents. Adding another one takes a few lines:
see [CONTRIBUTING.md](CONTRIBUTING.md).
</details>

<br>

## Limitations

- Windows only (NTFS junctions, WOF, performance counters).
- The router covers `Temp\claude` and `cursor-sandbox-cache`, and needs the owning harness closed while it switches. Agent browser folders have random names and cannot be routed ahead of time.
- Lethe cannot reach a 15 % reserve alone when most of the drive is your own data. It shows how much is missing.
- Per-harness numbers count file growth seen by watchers. They are estimates, not per-process I/O.
- The write-amplification research uses enterprise NVMe drives. Applying it to consumer SATA SSDs is an extrapolation.

## Roadmap

- [ ] **Lifetime learner:** learn how long each folder's files live and suggest router rules ([2611.06461](#research-basis)).
- [ ] **Write budget:** a daily SSD write budget per harness, with an amber alert.
- [ ] **RAM scratch tier:** optional RAM-backed scratch, so short-lived files never reach flash.
- [ ] **More harnesses:** Windsurf, Kiro, OpenCode scratch locations in the router.

<br>

## Research basis

Lethe's design draws on these papers. BibTeX for all of them: [`docs/references.bib`](docs/references.bib).

<details open>
<summary><b>Storage and SSD endurance</b></summary>

1. **FDP: The Data Placement Promise of Modern NVMe SSDs.** arXiv:[2610.02676](https://arxiv.org/abs/2610.02676), 2026.<br><sub>Lifetime separation brings write amplification from ~3 to ~1.</sub>
2. **Towards Efficient Flash Caches with Emerging NVMe Flexible Data Placement SSDs.** arXiv:[2503.11665](https://arxiv.org/abs/2503.11665), 2025.<br><sub>A write amplification of 2 roughly halves flash lifetime.</sub>
3. **eBPF-Driven Adaptive Lifetime-Aware Data Placement for Shared FDP SSDs.** arXiv:[2611.06461](https://arxiv.org/abs/2611.06461), 2026.<br><sub>Lifetimes must be learned at runtime. This is the basis of the planned lifetime learner.</sub>
4. **Valet: Efficient Data Placement on Modern SSDs.** arXiv:[2501.00977](https://arxiv.org/abs/2501.00977), 2025.<br><sub>Clustering data with similar lifetimes improves endurance.</sub>

</details>

<details open>
<summary><b>Agent memory and harness engineering</b></summary>

5. **Everything is Context: Agentic File System Abstraction for Context Engineering.** arXiv:[2512.05470](https://arxiv.org/abs/2512.05470), 2025.<br><sub>History / memory / scratchpad classes and their lifecycle.</sub>
6. **Harness Engineering: Anatomy, Architecture, and Evolution of Coding Agents.** arXiv:[2609.00006](https://arxiv.org/abs/2609.00006), 2026.<br><sub>What harnesses persist to disk; no retention policies.</sub>
7. **Harness Engineering for Agentic AI Coding Tools: An Exploratory Study.** arXiv:[2602.14690](https://arxiv.org/abs/2602.14690), 2026.
8. **Building AI Coding Agents for the Terminal: Scaffolding, Harness, Context Engineering, and Lessons Learned.** arXiv:[2603.05344](https://arxiv.org/abs/2603.05344), 2026.<br><sub>Scratch files as overflow for tool output and compaction.</sub>
9. **MemGPT: Towards LLMs as Operating Systems.** arXiv:[2310.08560](https://arxiv.org/abs/2310.08560), 2023.<br><sub>OS-style memory tiers for agents.</sub>
10. **Memory in the Age of AI Agents: A Survey.** arXiv:[2512.13564](https://arxiv.org/abs/2512.13564), 2025.
11. **Memory for Autonomous LLM Agents: Mechanisms, Evaluation, and Emerging Frontiers.** arXiv:[2603.07670](https://arxiv.org/abs/2603.07670), 2026.
12. **How Memory Management Impacts LLM Agents: An Empirical Study of Experience-Following Behavior.** arXiv:[2505.16067](https://arxiv.org/abs/2505.16067), 2025.

</details>

<br>

## Contributing

Contributions are welcome: new harness locations, better attribution, translations, design polish.
Read **[CONTRIBUTING.md](CONTRIBUTING.md)** first: it explains the build, the self-test, and the one rule that is
never negotiable (memory and transcripts are never deleted).

## Cite Lethe

```bibtex
@software{maji_lethe_2026,
  author = {Maji, Konko},
  title  = {Lethe: Forgets the Scratch, Keeps the Memory},
  year   = {2026},
  url    = {https://github.com/konkomaji/lethe}
}
```

GitHub also shows a **Cite this repository** button from [`CITATION.cff`](CITATION.cff).

## License

Code: [MIT](LICENSE). Font: [Google Sans Code](https://github.com/googlefonts/googlesans-code), SIL Open Font License 1.1 ([`fonts/OFL.txt`](fonts/OFL.txt)).

<br>

<p align="center">
  <img src="assets/icon.png" width="64" alt="Lethe icon"><br>
  <sub>Built by <a href="https://konkomaji.com"><b>Konko Maji</b></a></sub><br>
  <sub><i>Lethe forgets the scratch, so your memory can stay.</i></sub>
</p>
