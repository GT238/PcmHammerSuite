# PcmSuite (development)

The GM PCM tuning suite, rebuilt around three modules: **Flash** (PCM Hammer), **Logger** (PCM Logger) and **Tuner** (PCM Tuner).
The rules for how they fit together are in [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md). Nothing here is released yet.

This repository holds the suite host, `src/PcmSuite.Desktop`, a thin wrapper around the Tuner screens in `extern/PcmTuner` (`PcmSuite.Tuner.UI`) ("PcmHammer Tuner" in the window title, built on Avalonia 12 and .NET 10).
It is the Tuner side so far: open a BIN with its XDF, edit tables, compare, patch, save with the checksums corrected, projects with a change log,
and the Live tab (PCM Hammer's logger) from PcmTuner. Flash is not part of it yet.

The engines come from one git submodule:

- `extern/PcmTuner` ([GT238/PcmTuner](https://github.com/GT238/PcmTuner)): the Tuner engine and the logger project. It carries its own PCM Hammer
  (`extern/PcmTuner/extern/PcmHammer`), which is the suite's one copy of PCM Hammer for now.

The previous suite (`src/PcmSuite.Desktop`, the earlier new interface and the old PCM Hammer submodule pin) is kept on the branch `archive/old-suite`.

## Build

```
git clone --recursive https://github.com/GT238/PcmHammerSuite.git
cd PcmHammerSuite
dotnet build src/PcmSuite.Desktop -c Release
src\PcmSuite.Desktop\bin\Release\net10.0\PcmSuite.exe
```

Without `--recursive` (or `git submodule update --init --recursive`) the submodules are empty and the build fails.
Tests for the Tuner engine are in PcmTuner: `dotnet test extern/PcmTuner/tests/PcmSuite.Tests`.

Your own settings, notes, pins and tags are kept in `%APPDATA%\PcmSuite` (the first run copies what the earlier GmPcmTuner build kept in `%APPDATA%\GmPcmTuner`). Set `PCMTUNER_DATA` and `PCMTUNER_DOCS` to run against other folders (for testing).

Licence: GPLv3, see [LICENSE](LICENSE). Credits: [CREDITS.md](CREDITS.md).
