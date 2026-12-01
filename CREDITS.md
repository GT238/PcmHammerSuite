# Credits

PcmSuite builds on the work of others. The app's **Credits** tab shows this list followed by PCM Hammer's own
credits page, which is read from the PcmHammer submodule (`Apps/UI/Shared/credits.html`) at build time, so
it stays current when the submodule is updated. The page text for PcmSuite's own part is in
`src/PcmSuite.Desktop/Credits/PcmSuite-credits.html`; keep the two in step.

- **PCMHammer** (https://github.com/PcmHammer/PcmHammer, GPLv3 except the PCM-side kernel): flashing,
  logging, protocol code, checksum validation, and the Avalonia user interface. Used as a git submodule
  in `extern/PcmHammer` (a fork with small hooks for sharing the connection and the project folder). The PCM kernel files are not part of this repository and stay
  under PCMHammer's own licence: a build on Windows makes them from PCMHammer's kernel source for that
  build's own use, and the suite's public downloads leave them out (PCMHammer only allows them to be
  redistributed in its official releases).
- **PCM Tuner** (https://github.com/GT238/PcmTuner, GPLv3): the Tuner tab, used as a git submodule in
  `extern/PcmTuner`. Its own credits (Universal Patcher, TunerPro, and the libraries it uses) are in its
  `CREDITS.md` and are shown on the Credits tab.
- **Avalonia**, **FluentAvalonia**: UI libraries.
