# PcmSuite (prototype): notes for PCM Hammer's maintainers

This is the full suite: PCM Hammer's own Avalonia Flash and Logger screens, from your repository with small hooks added (the exact commit is on
the **About** tab), plus a new Tuner, in one window. It is an independent prototype, not a PCM Hammer release.

Unlike the standalone Tuner download, **this build can talk to a PCM and can flash it.** It is meant for you to look at and try, not for general testing.

## Running it

1. Unzip anywhere and run `PcmSuite.exe`. Nothing needs installing.
2. **Kernel files are not included in this download** (PCM Hammer only allows them in its own official releases). Copy the `Kernel-*.bin` files from an official PCM Hammer release into the folder that holds `PcmSuite.exe`. A suite you build yourself on Windows builds them in (see the README).
   Without them the Flash tab cannot read or write, and the status bar at the bottom says so. The Tuner and Logger do not need them.
3. On the **Setup** tab: **Connect...** the interface (your device picker; Flash and Logger both use it), and make or open a project. Reads, edits
   and logs for one vehicle then live in one folder under the projects folder (`Documents\PcmSuite Projects` unless changed there). Setup also
   holds the Logger's view settings and your settings window; in the suite the Logger's Connect button and Configuration tab, and the Flash tab's
   Device panel, are not shown.

## How it is put together

- `extern/PcmHammer` is your repository as a git submodule: the `suite-integration` branch of the GT238/PcmHammer fork, which is `develop` plus
  the hooks described below. `PCMHammerAvalonia` and
  `PCMLoggerAvalonia` are referenced as projects. The Logger tab is your `MainView` as it is.
- The Flash tab is our own copy of the desktop layout that lives inside your `MainWindow.axaml` (a window cannot be hosted in a tab). It is bound to your
  `MainWindowViewModel`. Delete it if that layout ever moves into a control.
- **One shared connection.** The suite opens the interface once (your device picker, from its own bar) and hands it to both view models through
  a small `HostDevice` hook added to each, on the `suite-integration` branch of the fork: they use it and let it go, but never close it. Switching tabs
  changes nothing; the flasher calls `BeforeBusUse` / `AfterBusUse` around every operation that talks to the PCM, and the suite pauses the Logger
  for it and reconnects it afterwards (same parameters, logging again if it was). The flasher also takes a project
  folder (`HostReadsFolder`, `HostBinFolder`) and a preselected BIN (`PreselectedBinPath`). With none of these set, both screens behave as before.
  See `docs/UPSTREAM-PROPOSALS.md` in the repository.

## What has not been tried

Please be careful with anything on this list. It has not been tested on hardware:

- The shared connection on real hardware: connect once, log, go to Flash, read or write, come back to the Logger.
- The device picker opened from the suite's bar.
- The Logger's live trace feeding the Tuner after the layout change.
- A real flash write started from this build. Read, write and verify are your code, but the hosting around them is new.

The Tuner's own checksum fixing is tested against your validator on real P01 files; P59 uses the same code with less testing. Anything you flash from a file
the Tuner saved is your own decision and risk.

## Reporting a problem

Open the **Logs** tab and press **Copy build details for a bug report**, then paste the result into your message. If the program closed by itself, the same tab lists a
crash log (it can include file paths, never the contents of your BIN files).

## Licence

GNU General Public License v3, the same as the open-source part of PCM Hammer (see `LICENSE.txt`). Kernel files are not part of this download and stay under
PCM Hammer's own terms.
