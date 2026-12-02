# The new PcmSuite interface: plan and rules for the coding agent

This is the brief for building the new interface in `src/PcmSuite.App`. The owner reviews every step; follow the rules and stop at the
checkpoints. If something here turns out to be wrong or impossible, stop and say so instead of working around it.

## 1. What this is, and why

PcmSuite today (`src/PcmSuite.Desktop`) embeds PCM Hammer's own Flash and Logger screens and the Tuner's screen in tabs. It works, but it
feels like three applications in one window. The goal is one polished application whose pages are designed together, with PCM Hammer
and the Tuner as **engines underneath**:

- **PCM Hammer's `PcmLibrary`**: the interface (`Device`), the vehicle (`Vehicle`), reading (`ReadManager`), writing (`WriteManager`),
  verify, kernels, checksum validation (`FileValidator`), and logging (`PcmLibrary/Logging`: `LoggingController`, `LogSession`,
  `ParameterDatabase`, `LogProfileReader`/`Writer`, `LogFileWriter`, trouble codes).
- **The Tuner's engine**: `PcmSuite.Tuning.Core` (definitions, XDF parsing, checksum correction for every family but E92/E39, the GM CVN
  check, projects) and `PcmSuite.Tuning` (`TuneViewModel` and the other view models, `ChecksumService`).

The new app is built **beside** the current one. The current suite stays as it is and is the one released, until the new one does
everything it does; then the release switches and `src/PcmSuite.Desktop` is deleted. Later the Tuner is expected to move into the PCM
Hammer repository, and PCM Hammer's Windows Forms apps to go away, at which point `PcmLibrary` can move from `netstandard2.0` to
`net10.0`. Write code so that move costs little (see the rules).

## 2. Where things are

| What | Where | Notes |
|---|---|---|
| This repository (PcmSuite) | `E:\Python Apps\PcmSuite`, GitHub `GT238/PcmHammerSuite`, branch `main` | Commit and push to `main` |
| **The new app** | `src/PcmSuite.App` (`PcmSuiteApp.exe`) | Shell exists: navigation (Vehicle, Read and write, Log, Tune, Settings), placeholder pages, status line |
| The current suite | `src/PcmSuite.Desktop` | Do not change, except to fix a bug the owner asks about |
| PCM Hammer | submodule `extern/PcmHammer` = fork `GT238/PcmHammer`, branch `suite-integration` | Engine changes go on this branch, only with the owner's OK (rule 4) |
| PcmTuner | submodule `extern/PcmTuner` = `GT238/PcmTuner`, branch `main`; also checked out at `E:\Python Apps\PcmTuner` | Tuner engine changes go there, then the submodule pointer is moved |
| Suite tests | `tests/PcmSuite.Desktop.Tests` (xunit 2, Avalonia headless) | New app tests go in a new `tests/PcmSuite.App.Tests` |
| Tuner tests | `extern/PcmTuner/tests/PcmSuite.Tests` | Run after any Tuner change |
| Kernels | built into the app by `build/PcmHammerKernels.targets` | Needs `C:\SysGCC\m68k-elf`. Never ship them in a shared build (rule 6) |

New code for the app goes under `src/PcmSuite.App`, one folder per page (`Pages/Vehicle`, `Pages/ReadWrite`, `Pages/Log`, `Pages/Tune`,
`Pages/Settings`) and the shared services in `Services` (section 4).

## 3. Rules

1. **Engines only.** The new app references `PcmLibrary`, `J2534DotNet`, `PcmLibraryWindowsApi`, `PcmSuite.Tuning.Core` and
   `PcmSuite.Tuning`. It must **not** reference `PCMHammerAvalonia`, `PCMLoggerAvalonia` or `PcmSuite.Tuning.Views`, and must not use the
   host hooks added for the current suite (`HostDevice`, `BeforeBusUse`, `IsHostManaged`, ...). If a page needs something that today
   only exists in one of those screen projects, write the new app's own version (it is usually small; see section 5) rather than
   referencing the screen project.
2. **No logic in the views.** Pages are views plus view models. Anything that talks to the PCM, reads files or decides something goes in
   a service or view model, so it can be tested without a window and later moved into an engine.
3. **Keep the engines clean.** Do not add Avalonia or app-specific code to `PcmLibrary` or the Tuner's engine projects.
4. **Engine changes need the owner's OK.** If a page cannot be built without changing `PcmLibrary` or the Tuner's engine, stop, explain
   the change and why, and wait. Approved PCM Hammer changes go on `suite-integration` in the fork and must change nothing when not used
   (PCM Hammer's own apps must behave exactly as before). Never push to the upstream `PcmHammer/PcmHammer` repository.
5. **One connection, one talker.** There is one `Device` for the whole app (section 4). Only one thing talks to the PCM at a time:
   logging pauses (and its recording closes) while a read, write or verify runs, and resumes by itself afterwards. This already works in
   the current suite (`src/PcmSuite.Desktop/LoggerPause.cs`, `SuiteConnection.cs`); follow the same behaviour. **Nothing may close, dispose or re-initialize the interface, or end the program, while a lease is held** (`BusLease.IsHeld`): ending a flash half way can brick the PCM. Disconnect and closing the window refuse with a message, and stop logging first when they do go ahead (`BusLease.StopLoggingAsync`). After a write the PCM restarts for about ten seconds: anything that asks it something next must keep asking for a while, not give up on the first silence.
6. **Kernels and licence.** PCM Hammer's kernels may only be redistributed in official PCM Hammer releases. Local Windows builds build
   them in; CI and any release must pass `-p:PcmHammerKernels=false`. Do not change that.
7. **Never brick a PCM.** Writing goes through PCM Hammer's `WriteManager` and its checks only; never skip `FileValidator`, the OS ID
   check, or the confirmations PCM Hammer asks for. A write is offered only for a file whose checksums PCM Hammer's validator accepts.
8. **Tests.** Every service and view model gets tests (PCM Hammer's `MockDevice` and `MockPort` stand in for the interface and answer as
   a PCM). Views that matter get headless tests like `tests/PcmSuite.Desktop.Tests/HostManagedLoggerTests.cs`. After writing a test,
   break the code it protects once and check the test fails. Hardware behaviour is tested by the owner on the bench (section 7).
9. **House style.** Follow the existing code: comments say why, in plain sentences; `this.` on members; one class per file; British
   spelling in user-facing text as the rest of the app uses it. Keep each file's line endings and encoding (PCM Hammer's flash view model
   is CRLF with a byte-order mark; `sed -i` and some scripts turn CRLF into LF: check `git diff --stat` after editing).
10. **Commits.** Small commits with a message that says what changed and why. Push when a step is done and its tests pass. The current
    suite and the Tuner's tests must still pass.

## 4. Shared services (build these first)

In `src/PcmSuite.App/Services`, one instance each for the whole app:

- **`ConnectionService`**: owns the one `Device` and the `Vehicle` built on it (`new Vehicle(device, new Protocol(), logger,
  new ToolPresentNotifier(...), kernelBasePath)`; see `InitializeDeviceAndVehicle` in PCM Hammer's
  `PCMHammerAvalonia/ViewModels/MainWindowViewModel.cs`). Connect from a device selection (`DeviceFactory.CreateDevice(DeviceSelection,
  ...)` in `PcmLibraryWindowsApi`; ports from `PortDiscovery.GetPorts`; the saved choice from `DeviceFactory.SelectionFromSettings()`),
  disconnect, re-initialize, and the 4x setting. Raises a change event. The interface's own messages, including debug ones, go to the
  app's log (the current suite drops debug messages; do not repeat that).
- **`BusLease`**: the "one talker" rule. `Task<IDisposable> AcquireAsync(string purpose)` for read, write and verify: it pauses logging
  (remembering what was logged), and when disposed resumes logging in the background, retrying while the PCM restarts after a kernel
  operation. Port the behaviour of `src/PcmSuite.Desktop/LoggerPause.cs`, but on `LoggingController` directly. `LoggingController` also
  has `BorrowBusAsync`/`ReturnBus` for short exchanges (reading or clearing trouble codes) without stopping logging: use that for those.
- **`ProjectService`**: the open project and the projects folder, on the Tuner's `ProjectInfo` and `ProjectsLocation`. Reads go to
  `ReadsFolder`, edits to `EditsFolder`, recordings to `LogsFolder`. Remembers the last project (the Tuner's `AppSettings.LastProject`).
- **`AppLog`**: user and debug messages from every engine (they all take PCM Hammer's `ILogger`), shown on a log page or panel, with
  "copy build details" from `BuildInfo`.

The status line in `MainWindow` shows the connection and the project from these services.

## 5. The pages, in order

Build one page at a time. After each, stop for review (section 7).

1. **Vehicle.** Connect: choose the interface (serial port and device type, or J2534; the app's own picker, a small dialog on
   `PortDiscovery` and `DeviceFactory`; PCM Hammer's picker is in a screen project and must not be referenced), 4x option, Connect,
   Disconnect, Re-initialize. Once connected, show what the PCM is: type, operating system, VIN, calibration ID, hardware ID, serial
   (`Vehicle.QueryOperatingSystemId`, `QueryVin`, and the other `Query*` methods; `OSIDInfo` for the type). Pick, make or open the
   project, and change the projects folder (the Tuner's `ProjectsView` and `NewProjectView` show what is needed; rebuild them as this
   app's own views). Done when: connect, see the PCM, pick a project, disconnect, reconnect; and the app remembers the device and
   project at the next start.
2. **Read and write.** Read the PCM into the project's reads folder with a dated name (`ReadManager`; its constructor takes callbacks
   for file paths, PCM type, alerts and yes/no questions: answer them from this page's dialogs, not PCM Hammer's). Verify a file against
   the PCM. Write a file from the project (`WriteManager`, with each `WriteType` PCM Hammer offers: calibration, OS + calibration +
   boot, parameters, full, test write), with PCM Hammer's checks and confirmations. Progress, time remaining and cancel. Every operation
   goes through `BusLease`. A file saved by the Tune page can be handed here directly. `PCMHammerAvalonia/Services/PcmFlasher.cs` and
   `PCMReader.cs` (about 80 lines each) show how PCM Hammer drives these; write the app's own equivalents. Done when: read, verify and
   write work on the bench, logging pauses and resumes around them, and a cancelled operation leaves the PCM recoverable.
3. **Log.** Parameters for the PCM's operating system (`ParameterDatabase`), profiles (`LogProfileReader`/`Writer`; the tuning profiles
   in `PcmSuite.Tuning`'s `LogProfileCatalog`), start and stop, live values, a chart, record to the project's logs folder, trouble codes
   (through `BorrowBusAsync`). Done when: log and record on the bench, switch pages without the logging stopping, and a read or write
   pauses and resumes it.
4. **Tune.** Open a BIN from the project with its XDF, the table tree, table editing, compare, Save As with the checksums corrected and
   the GM check shown (`ChecksumService`, `GmCvn`), and the live trace from the Log page on the table. `TuneViewModel` already holds this
   logic; the work is new views for it. The Tuner's current views (`PcmSuite.Tuning.Views`) are the reference for what the page must do,
   not code to reference. This is the biggest page; agree with the owner how to split it before starting.
5. **Settings.** Projects folder, interface defaults, theme.
6. **Help, credits, about, logs**, then the switch: the release workflow builds `PcmSuite.App`, and `src/PcmSuite.Desktop` is removed,
   only when the owner says so.

## 6. Known pitfalls (learned the hard way)

- **Avalonia has one UI thread per process.** PCM Hammer's view models post to it. In tests, start one headless session before any test
  makes a view model, the way `HeadlessUi` in `tests/PcmSuite.Desktop.Tests/HostManagedLoggerTests.cs` does. Do not start it from a
  module initializer: waiting on the UI thread while the assembly loads deadlocks.
- **Streaming loggers must be stopped.** On VPW PCMs logging uses a DPID stream; closing a session must halt it (fixed in
  `PcmParameterSource.Close`). If a new session after a stop gets no data, look there first.
- **After a kernel operation the PCM restarts** (about 10 seconds; PCM Hammer waits `PcmReadySeconds`). Anything that talks to it next
  must wait or retry.
- **A shared interface is never reset between sessions** the way a screen that opens and closes its own interface resets it. When the PCM
  does not answer through a shared interface, re-initializing it is what PCM Hammer's own Connect would have done.
- **cmd and `NoDefaultCurrentDirectoryInExePath`:** scripts run from a build must be called as `.\Script.cmd`.
- **A Release build cannot replace the files of a running app.** Close it before building.
- `PcmLibrary` is `netstandard2.0`; the Tuner and the apps are `net10.0`. Do not move Tuner code into `PcmLibrary` now.

## 7. How the owner stays in control

- **Stop after each page** (and after the services in section 4): summarise what was built, the tests, what could not be tested, and
  wait for the owner's review and bench test before starting the next page.
- **Ask before:** any change to `PcmLibrary` or the Tuner's engine, any new package, removing anything, changing the release or CI, or
  anything in section 3 you would like to bend.
- **Never:** write to a PCM yourself, push to upstream PCM Hammer, ship kernels in a shared build, delete the current suite, or merge
  anything the owner has not seen.
- **Bench tests** (connect, read, write, log on the P01 and the OBDX Pro VT) are the owner's. Give exact steps for each page.
- Report problems plainly, with the error text. Do not hide a failure behind a retry without saying so.
