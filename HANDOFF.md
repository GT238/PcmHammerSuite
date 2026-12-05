# Handoff: where PcmSuite stands (read this first)

Last updated 2026-12-05. Read `docs/NEW-INTERFACE-PLAN.md` for the rules; this file
says what has happened since and what is open. If the two disagree, the plan's rules win and this file is out of date.

## 1. What the project is

PcmSuite is a GM PCM tuning suite that combines three things:

- **PCM Hammer** (flash and logger engine): submodule `extern/PcmHammer`, the fork GT238/PcmHammer, branch
  `suite-integration-v2`, rebased on upstream `develop`.
- **The Tuner** (definitions, BIN and XDF, checksums, GM CVN check): its own repo GT238/PcmTuner, branch `main`,
  submodule `extern/PcmTuner`. The local standalone copy is `E:\Python Apps\PcmTuner`.
- **The new interface**, `src/PcmSuite.App` (Avalonia 12, net10.0): built on the two engines only, no logic in views.
  The old Suite (`src/PcmSuite.Desktop`) is kept as is until the new one replaces it.

Remote: GT238/PcmHammerSuite, branch `main`. The owner (the user) bench-tests on real hardware (bench P01, OBDX Pro VT
on COM5, project "My Impala P01") and reviews each page before the next one starts.

## 1a. Engines and UI: how a change reaches the suite

The suite is a UI on top of the engines. The engines are separate apps in separate repos; the suite only consumes them.

- **PcmTuner** (`GT238/PcmTuner`, submodule `extern/PcmTuner`) is the tuning engine: models, parsers, checksums, CVN and
  the view models. Its own screens (`src/PcmSuite.Tuning.Views`) are the standalone Tuner's UI, not the suite's.
- **PCM Hammer** (`GT238/PcmHammer`, submodule `extern/PcmHammer`, branch `suite-integration-v2`) is the flash and
  logger engine, including the Logger app.
- **The suite UI** is `src/PcmSuite.App`. It references `PcmSuite.Tuning.Core` and `PcmSuite.Tuning` (the view models) and
  PCM Hammer's library, and none of the engines' screens. `src/PcmSuite.Desktop` (the old suite) still embeds the Tuner's
  screens and is transitional.

What follows from that:

1. **Logic changes go in the engine repo, never in the suite.** If it is not a view, it belongs in PcmTuner or PCM Hammer.
   Commit and push it there first.
2. **The suite gets engine changes by moving the submodule pointer.** A pointer to an unpushed commit breaks everyone else,
   so push the engine commit first. Pointers move only with the owner's approval.
3. **Suite UI changes go in `PcmSuite.App`, once.** Do not add suite windows or logic to `PcmSuite.Tuning.Views`; that is
   the standalone Tuner. A feature that appears in both is two views over one shared view model.
4. **Manuals and help pages live in the engine repo** (`src/PcmSuite.Tuning.Views/Help`), so a doc edit there reaches the
   standalone app and the suite's Help at the next pointer move.
5. **Bump procedure:** `git -C extern/PcmTuner fetch`, `git -C extern/PcmTuner checkout <sha>`, then
   `git add extern/PcmTuner`, build, test, commit, push. `git submodule status` must show the new commit.

Current: `extern/PcmTuner` at `0a2e62c` (atomic Save As, segment file export/restore with sidecar-first saving, and its
manual section).

## 2. Done

- Tuner split into its own repo (history kept); the Suite uses it as a submodule. The pointer now carries atomic Save As,
  segment file export/restore and the matching manual section; the new app's Tune page has **Segment files...**.
- Checksum correction for P01/P59, P04, P05 family, P08, P10, P11, P12/P12b, E38, E54, BlackBox. GM CVN check
  shown in the Tune tab.
- Kernels are built from source into **local** Suite builds (`build/PcmHammerKernels.targets`, m68k-elf at
  `C:\SysGCC\m68k-elf`).
- One shared interface connection and a global project folder (Setup tab in the old Suite; Vehicle and Settings in the
  new app). The Logger keeps the connection across tabs and pauses only around Flash operations (`BusLease`).
- New app pages: Vehicle, Read and write, Logger, Trouble codes, Tune (including the VE wizard, table definition
  editor, hex view that writes), Help (both manuals plus the app's own pages), System Logs, Settings.
- Audit fixes: nothing closes or disconnects the interface, or ends the program, while a lease is held
  (`BusLease.IsHeld`); post-write rebuild retries; CI runs the app tests.
- Read and write: Browse to pick any `.bin`/`.phz`; the status text follows the running operation; a declined
  10-second power-on question never starts a write (tested).
- **Segment files GUI-tested in the new app** (2026-12-05, `b855958` plus the VE fix below): all 7 P01 segments listed
  and exported, `(2)` duplicate naming, byte-modified restore with `Undo segment swap` and `Check checksums` valid,
  and every refusal message seen in the window (missing, unreadable or wrong-length sidecar, wrong OS, whole-image
  entry, range mismatch, unknown segment index, does-not-fit). Save with nothing ticked and save to a read-only
  folder also show their messages. Run against an isolated copy (`PCMSUITE_DATA`/`PCMSUITE_DOCS`); the owner's
  project was not touched.
- **VE wizard crash fixed:** `VeWizardWindow` called `AvaloniaXamlLoader.Load`
  but read `x:Name` fields, which that call never populates, so opening the wizard always crashed (the owner's own
  click found it; crash log 2026-12-05 01:50). One-line fix: `this.InitializeComponent()`. Rebuilt, GUI-verified
  (window opens and renders; Segment files re-checked), tests 122 + 15 pass.
- Help: manuals load when picked (the view reacts to topic changes), shown on a white page, and fill the window.
  The duplicate About button was removed.

## 3. Open items

- **Not yet bench-tested in the new app:** the first real full write. A test write works.
- Offered, no answer yet: a hint on the Read and write page saying why Read/Verify/Write are grey when not connected;
  making the status message follow whichever file is selected. Auto-reconnect to the saved interface at start is a
  design decision for the owner.
- Layout is acceptable for a prototype; the owner may want it revisited.
- Cosmetic warnings: AVLN5001 (Watermark), AVLN3001, nullable warnings.
- The Tune page duplicates some grid code from the Tuner's own screens; decide when the Tuner's own screens retire.
- Pass the `Tmds.DBus` advisory on to Antus (PCM Hammer's maintainer).
- **Deferred:** checksum correction for E92 and E39/E39a, until someone has one to tune.

## 4. Things to know before touching anything

- **Never brick a PCM.** Anything that writes needs the owner's explicit OK. Do not interrupt a running read, write or
  verify; do not rebuild or close the app while one runs. Check for a running `PcmSuiteApp` before building Release,
  and ask before closing the owner's copy.
- **Kernels licence:** shared builds (CI, release zips) must not contain PCM Hammer's kernels; pass
  `-p:PcmHammerKernels=false`. Local builds include them. This flips when the Suite becomes an official PCM Hammer
  release (the owner's plan). See `docs/NEW-INTERFACE-PLAN.md` rule 5 and the memory note
  `pcmsuite-official-release-plan`.
- **Engines need the owner's OK to change** (PcmLibrary, the Tuner's engine). The app only calls them.
- **Line endings:** `ReadWriteViewModel.cs`, `MainWindow.axaml.cs` and PCM Hammer's Flash view model are CRLF;
  `sed -i` converts them to LF. Edit with the Edit tool or a script that keeps CRLF.
- **Tests:** `dotnet test tests/PcmSuite.App.Tests -c Debug` (122 passing), `tests/PcmSuite.Desktop.Tests` (15), the
  Tuner repo has 424. Avalonia headless allows one session per process; test classes touch `HeadlessUi.Session`.
  Headless tests cannot check the web view or real windows; look at those in the running app.
- **Build and run (Release):**
  `dotnet build src/PcmSuite.App -c Release`, then run
  `src/PcmSuite.App/bin/Release/net10.0/PcmSuiteApp.exe`.
- **Commits:** the owner approves commits and pushes; end commit messages with the attribution line the session gives.
- Submodule pointers move only when the owner says so (pointer update commits follow a push in the submodule repo).

## 5. Working style the owner expects

- Stop after each page or meaningful change for review; do not run ahead.
- Plain answers: what changed, what was and was not verified, and the one decision that is theirs.
- Say plainly when something was not tested on hardware or in the real window.

## 6. Uncommitted, waiting for the owner's review (2026-12-05)

- Tune page: a table's details (size, axes, equation, address, storage) are the hover tip on its name in the tree; there is no details block under the table any more, so the table keeps the full height. Covered by `ATablesDetails_AreTheHoverTipOnItsNameInTheTree_NotABlockUnderTheTable`; the tip opening on a real hover was not checked in the running app.
- After Save As or Check checksums the full report is the hover tip on the status line.
- Still pending from before: the status line no longer repeats the project and BIN name (PcmTuner `TuneViewModel` + `ProjectOpenTests`, uncommitted in the PcmTuner repo, so the suite's submodule copy does not have it yet).