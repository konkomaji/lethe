# Changelog

## 1.0.1 (2026-12-23)

### Fixed
- The panel could crash with "A generic error occurred in GDI+". The animation springs became unstable when a frame was slow. They now use the exact critically damped formula, which stays stable at any frame rate.
- A failed draw now skips one frame instead of closing Lethe.

## 1.0.0 (2026-12-23)

First public release.

### Added
- Tray panel with three tabs (Protection, Activity, Drives), designed after Apple's system principles:
  springs, per-pixel-alpha window, press feedback, reduced-motion support, Google Sans Code type.
- River icon drawn in code; the tray icon's dot shows the system drive's status.
- **Lifetime router:** moves harness scratch (`Temp\claude`, `cursor-sandbox-cache`) to a second drive with junctions.
- **Compress history:** in-place LZX (WOF) compression of idle transcripts, with an NTFS LZNT1 fallback.
- **Collapse duplicates:** SHA-256 matching and safe hard-link swaps for large binaries in harness scratch.
- **Keep 15 % free:** free-space reserve loop that runs the non-destructive steps first.
- **Auto-clean leftovers:** opt-in cleaner with a guard for memory, transcripts and browser data, and an in-use check.
- Live write rate, per-harness attribution and a feed of large writes.
- `scripts/lethe.ps1`: command-line report, all-drive scan and interactive eight-category cleaner.
- Built-in self-test (`Lethe.exe --selftest`).
- GitHub Actions: every push builds and self-tests Lethe. Every `v*` tag builds, tests, signs (when a certificate is set up), checksums and publishes a release with a build provenance attestation.
- Version, product and publisher details in `Lethe.exe` (Explorer > Properties > Details).
