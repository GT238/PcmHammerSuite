# Small additions to PCM Hammer for hosting its screens (for discussion with Antus)

PcmSuite shows PCM Hammer's Avalonia Flash and Logger screens in tabs beside a Tuner, and needs them to share one interface
connection and one project folder. That takes a few small additions to the two view models. They are made on the
`suite-integration` branch of the [GT238/PcmHammer](https://github.com/GT238/PcmHammer) fork, which is what the `extern/PcmHammer`
submodule points at, so they can be offered to PCM Hammer as they are. **With none of them set, both screens behave exactly as
before.** The Uno app's `ConnectionService` / `ConnectionLease` was the reference for the same idea.

## 1. A shared interface connection

Both view models get a `HostDevice` hook: `Func<Task<(Device Device, bool Enable4x)?>>`.

- **Flash** (`PCMHammerAvalonia/ViewModels/MainWindowViewModel.cs`): when `HostDevice` is set, Select Device asks the host for the
  interface instead of showing the picker (null: none connected, said in the status bar), and builds its `Vehicle`, `PcmReader` and
  `PcmFlasher` around it as usual (`InitializeDeviceAndVehicle`). New `ReleaseDevice()` drops the interface; it closes it only if the
  flasher opened it itself, and refuses while an operation runs.
- **Logger** (`PCMLoggerAvalonia/ViewModels/MainWindowViewModel.cs`): when `HostDevice` is set, Connect takes the host's interface
  instead of finding one, and Disconnect lets go of it without closing it. The part of Connect after the device is open moved into
  `CompleteConnection`, shared by both paths; a host's interface is first put back on VPW (a CAN flash can leave it on CAN), and is
  given back if the PCM does not answer.
- The host owns the interface and closes it. It makes sure one screen talks at a time: Flash calls `BeforeBusUse` before every
  operation that talks to the PCM (read, write, verify, read properties, change VIN, unlock, halt kernel; not Test File Checksums)
  and `AfterBusUse` when it is done, so PcmSuite pauses the Logger only then and reconnects it afterwards. Switching tabs changes
  nothing. PCM Hammer's own clean-up after every read or write already returns
  the interface to standard VPW speed, so a 4x operation does not leave it unusable for the Logger.

## 2. A project folder and a chosen BIN for the flasher

- `HostReadsFolder`: Read's save dialog opens there, with a dated name (`PCM_Read_yyyyMMdd_HHmmss.bin`). `SaveBinFileDialog` gained
  optional start-folder and file-name arguments for it.
- `HostBinFolder`: the BIN picker (Write, Verify, Test File Checksums) starts there instead of the last BIN folder
  (`FileDialogService.HostBinFolder`).
- `PreselectedBinPath`: a file the host chose (PcmSuite: Send to Flash from the Tuner) is used once by the next Write, Verify or Test
  File Checksums instead of the picker, then cleared. Every check after a picked file still runs (OS ID warning, validation, the
  power warning). This replaces the earlier draft patch.

## Tests

`tests/PcmSuite.Desktop.Tests` in PcmSuite drives both view models with PCM Hammer's `MockDevice`: each takes the host's interface,
lets it go without closing it (and the flasher still closes an interface it opened itself), says so when none is connected, and the
flasher uses a preselected BIN once without a picker. Removing either "do not close the host's interface" guard makes the tests fail.
Not yet tried on a vehicle.
