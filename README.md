# PcmSuite (prototype)

Tools for tuning a GM PCM, in two forms:

- **PCM Tuner** (`PcmSuiteTuner`): the Tuner on its own, in its own repository, [PcmTuner](https://github.com/GT238/PcmTuner). It needs no adapter and no kernels, and it cannot talk to a PCM, so it is the safe thing to try first. Its releases are on that repository's Releases page.
- **PcmSuite** (this repository): one window with **Flash**, **Logger** and **Tuner** tabs, tied together by a per-vehicle project folder.

This is an independent prototype built on [PCM Hammer](https://github.com/PcmHammer/PcmHammer). It is not an official PCM Hammer release. The suite puts together two git submodules:

- `extern/PcmHammer`: **Flash** and **Logger** are PCM Hammer's own Avalonia screens. The submodule is the `suite-integration` branch of the [GT238/PcmHammer](https://github.com/GT238/PcmHammer) fork: PCM Hammer plus small hooks that let a host share one interface connection and a project folder with those screens (see [docs/UPSTREAM-PROPOSALS.md](docs/UPSTREAM-PROPOSALS.md)).
- `extern/PcmTuner`: the **Tuner** tab is the PCM Tuner: open a BIN with its XDF, edit tables, compare, correct the checksums and save. Here it builds against `extern/PcmHammer` (set in `PcmHammer.Location.props`), so the suite has one copy of PCM Hammer.

Clone, then fetch the two submodules: `git clone https://github.com/GT238/PcmHammerSuite.git`, then `git submodule update --init` inside it. Without that step both submodules are empty and the build fails. PcmTuner's own PCM Hammer (`extern/PcmTuner/extern/PcmHammer`) is not needed here.

The Tuner's tests are in PcmTuner: `dotnet test extern/PcmTuner/tests/PcmSuite.Tests`.

## The new interface (in progress)

`src/PcmSuite.App` (`PcmSuiteApp.exe`) is a new interface being built beside the current suite, one page at a time. It is built on the engines only: PCM Hammer's `PcmLibrary` for the interface, reading, writing, kernels and logging, and the Tuner's engine, without PCM Hammer's own screens. The current suite (`src/PcmSuite.Desktop`) stays as it is and is the one released, until the new one does everything it does.

```
dotnet run --project src/PcmSuite.App -c Release
```

## Build the full suite

```
dotnet build PcmSuite.sln -c Release
dotnet run --project src/PcmSuite.Desktop -c Release
```

PCM Hammer's own Avalonia projects also target Android, so building the suite needs the Android workload (`dotnet workload install android`). On Linux, build the two projects directly instead of the whole solution (a solution build also asks for the Android SDK):

```
dotnet build src/PcmSuite.Desktop -c Release
dotnet run --project src/PcmSuite.Desktop -c Release
```

The standalone Tuner does not need the Android workload.

**PCM Hammer's kernels.** Reading or writing a PCM needs PCM Hammer's PCM-side kernels. A build on Windows makes them from PCM Hammer's own source in `extern/PcmHammer/Kernels` and embeds them in the suite, so they always match the PCM Hammer code it is built with (see `build/PcmHammerKernels.targets`). That needs the m68k-elf toolchain from http://gnutoolchains.com/m68k-elf/, installed to its default folder `C:\SysGCC\m68k-elf` (or pass `-p:M68kToolchain=<its bin folder>`); without it the build stops and says so. `-p:PcmHammerKernels=false` builds without them.

PCM Hammer only allows its kernels to be redistributed inside its official releases, so the suite's download on the Releases page and the CI builds do **not** include them. To read or write a PCM with the download, put the `Kernel-*.bin` files from an official PCM Hammer release in the folder that contains `PcmSuite.exe`. A loose kernel file there always takes precedence over a built-in one. The Tuner works without kernels.

**BIN and XDF files are not included.** Bring your own.

Developed and tested on Windows. On Linux (Pop!_OS 24.04) it builds, the tests pass and the window starts; see [docs/LINUX-BUILD-RESULTS.md](docs/LINUX-BUILD-RESULTS.md). The Tuner window and its tabs open there, but the built-in Help viewer stayed blank on a Wayland desktop in a virtual machine (Pop!_OS 24.04); the **Open in your browser** button at the top of Help and Credits shows the same pages in your web browser. Other Linux screens and macOS are untried.

## What the Tuner does

- Opens a BIN with its XDF (found by operating system ID, or chosen by hand). A BIN with no XDF still opens for the hex view, checksums and segment swap.
- Table editor with spreadsheet-style selection, fill, scale, interpolate, smooth, undo and redo, pins, tags and notes. A right-click menu on the table list pins, tags and copies a table's name or address.
- Compare against another BIN: marks the changed tables and cells. The **compare workbench** lists every table that differs and copies chosen tables into the open BIN, with undo.
- A shared **Reference BINs** folder: compare dialogs start there, and an opened BIN is matched to a file in it by its GM part numbers, with a one-click **Compare with**.
- **Hex view** with go-to, search, the table that covers a byte, and a list of every difference from another BIN.
- Patches from the XDF, and segment swap between BINs with an operating-system mismatch warning.
- **Save As** corrects the P01/P59 checksums and checks the result with PCM Hammer's own validator. In the suite, a valid file can be sent to the Flash tab.
- A **log map** of where a logged drive went on a table, and a **VE wizard** that suggests corrections from a log (leaving out cold-engine, fuel-cut, moving-throttle and unsteady samples). In the suite there are also ready-made logging profiles and a live trace of the cell the engine is in.
- Trouble codes in the BIN with descriptions and search.
- **Your own definitions.** **Save as my definition** keeps the tables on screen as a plain, unprotected XDF in the XDF library, named for the BIN's operating system, so the next BIN with that OS opens with them. **Edit definition...** (right-click a table, or the Definition... button) changes where a table's values are, their size, scaling and headings, with a live preview from the open BIN; **New table...** adds one the XDF lacks. Headings can be read from the BIN itself.
- **Find tables from a similar BIN.** For a BIN with no XDF: the Tuner suggests the best reference among your own BINs (the Reference BINs folder and every project; same size, an XDF it can read), compares the two BINs and works out where each of that XDF's tables went, showing what it found and how sure it is before adding anything. On a real pair (Impala 12212156 to Truck 12208322) about 300 of 363 tables were placed and 97% of the ones that could be checked against the Truck's own XDF landed on a real table. These are the Tuner's best guesses, not an XDF author's work: check that the numbers look believable.
- A change log of every edit, and a built-in Help tab.

## Where things are kept

- Projects, the XDF library and the Reference BINs folder: `Documents\PcmSuite Projects`, or another folder chosen on the Setup tab (kept in `projects-folder.txt` in the settings folder).
- Settings, and crash logs: `%APPDATA%\PcmSuite` (on Linux, the matching folder under `~/.config`).

## Reporting a problem

Open the **Logs** tab. Press **Copy build details for a bug report** and paste the result into your message: it names the version and the exact PcmSuite, PcmTuner and PCM Hammer builds. If the program closed by itself, it left a crash log on the same tab. Read it, then copy it into your message. A crash log can include file paths (and so your user name), never the contents of your BIN files.

## Status

A prototype, built by one person. Please read this before you flash anything.

- The checksum fixing is tested against PCM Hammer's own validator on real P01 files (P59 uses the same code but has had less testing), but **the Tuner's edits are suggestions you are responsible for**. Flash only to a PCM you can recover.
- Not yet tried on a real vehicle log: the log map and the VE wizard (the log reader itself has been run on real Logger files, which were engine-off logs).
- **Find tables from a similar BIN** has been measured on one pair of operating systems (two P01 families). Other families (P59, E38...) are untried. Please say how it does on yours.
- Not yet tried in the live app: a BIN opened without its XDF.
- **One connection and one project for every tab, on the Setup tab** (the bar at the top shows them): the interface (connect once; Flash and Logger both use it) and the project (Flash reads are saved in its `reads` folder and its file picker starts there, the Logger records into its `logs` folder, the Tuner opens its BINs). One screen talks to the PCM at a time: the Logger keeps logging across tabs and pauses only while a Flash operation runs, then reconnects by itself. This needs small additions to PCM Hammer's Flash and Logger screens, on the `suite-integration` branch of the PCM Hammer fork the submodule points at (see [docs/UPSTREAM-PROPOSALS.md](docs/UPSTREAM-PROPOSALS.md)). Tested with PCM Hammer's mock interface, and on a bench P01 with an OBDX Pro VT: connect, log, record into the project, and a Verify on Flash with logging paused and resumed by itself.
- Not done yet: equation overrides for a bad XDF scaling, and a settings screen.

## Credits and licence

PcmSuite is licensed under the **GNU General Public License, version 3**, the same licence as the open-source part of PCM Hammer (see [LICENSE](LICENSE)). The PCM-side kernel files are not part of this repository and are not covered by it; they stay under PCM Hammer's own terms.

See [CREDITS.md](CREDITS.md) for the people and projects this builds on.
