# PcmSuite architecture and rules

Replaces the earlier `NEW-INTERFACE-PLAN.md` (kept in git history and on `archive/old-suite`). The owner reviews every step. If a rule
turns out to be wrong or impossible, stop and say so instead of working around it.

## 1. The shape

Three modules, each an **engine** (no UI) plus a **UI library** (Avalonia views and view models, no program of its own):

| Module | Engine | UI library | Standalone app |
|---|---|---|---|
| Flash (PCM Hammer) | `PcmLibrary` | `PCMHammerAvalonia` | PcmHammer |
| Logger (PCM Logger) | `PcmLibrary/Logging` | `PCMLoggerAvalonia` (desktop and mobile views) | PcmLogger |
| Tuner (PCM Tuner) | `PcmSuite.Tuning.Core`, `PcmSuite.Tuning` | the Tuner screens (`PcmSuite.Tuner.UI`, shared with the standalone PcmTuner) | PcmTuner |

A standalone app is a thin host around its UI library. **PcmSuite** is a bigger host around all three. There is one set of screens,
used by both. Mobile layouts are alternative views over the same view models; a host chooses which set to load.

## 2. Dependency direction

1. Engine, then UI library, then host. Engines never reference UI libraries; a host never references another app's program project.
2. The Tuner needs the Logger for live data, so the Tuner UI library may reference the Logger UI library, and the standalone PcmTuner is
   built with the whole Logger module. The Logger never references the Tuner, and Flash references neither.
3. Table code reaches live values through a small interface (what are RPM and MAP now?), not through Logger internals.
4. A library never chooses its own data folders: the host passes them in (as `PCMTUNER_DATA` and `PCMTUNER_DOCS` do today), so apps do not
   share files by accident.
5. The standalone Tuner starts and works with no Flash module and no vehicle.

## 3. Where the code lives (interim, then final)

- Today: PcmTuner is its own repository and carries PCM Hammer as a submodule; this repository takes PcmTuner as a submodule. The Tuner's
  Logger project is a copy of PCM Hammer's `PCMLoggerAvalonia` with Tuner changes (see its `PROVENANCE.md`).
- Final: PcmTuner moves into the PCM Hammer repository (development branch) as one more module. The suite then references one repository.
  Submodules and project paths are the interim part; the module boundaries above must survive the move.
- **One copy of PCM Hammer.** The suite must never build against two different versions. Today that is PcmTuner's own pin. The pin
  should move to PCM Hammer's `develop`, and the copied Logger code be folded back into the shared Logger UI library.

## 4. Rules that continue from the earlier plan

1. No logic in views: views plus view models; anything that talks to a PCM, reads files or decides something is a service or view model, testable without a window.
2. Keep the engines clean: no Avalonia or app code in `PcmLibrary` or the Tuner engine.
3. Engine changes need the owner's approval; never push to upstream `PcmHammer/PcmHammer`.
4. One connection, one talker. One `Device` for the whole app; logging pauses while a read, write or verify runs and resumes after. Nothing
   closes, disposes or re-initialises the interface, or ends the program, while a flash is running. After a write the PCM restarts for about
   ten seconds: whatever asks it next keeps asking for a while.
5. Kernels may only be redistributed in official PCM Hammer releases: public builds must not carry them.
6. Never brick a PCM: writing goes through PCM Hammer's `WriteManager` and its checks only.
7. Tests for every service and view model; after writing a test, break the code once and check the test fails.
8. House style: comments say why, in plain sentences; keep each file's line endings and encoding.

## 5. How work is done

- Never write to a vehicle or device without the owner's explicit approval; during a test, ask first and go on only when told.
  Bench tests that write are the owner's to run; the agent gives the steps.
- One small pull request at a time; the owner opens and merges them. Releases are tagged only when the owner says so.
- Never overwrite the owner's files: use scratch copies. Engine changes are pushed and merged before the suite moves its pointer to them.
- Close the app before building it.
