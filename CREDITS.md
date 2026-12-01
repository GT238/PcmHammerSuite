# Credits

PcmSuite builds on the work of others. The app's **Credits** tab shows this list followed by PCM Hammer's own
credits page, which is read from the PcmHammer submodule (`Apps/UI/Shared/credits.html`) at build time, so
it stays current when the submodule is updated. The page text for PcmSuite's own part is in
`src/PcmSuite.Desktop/Credits/PcmSuite-credits.html`; keep the two in step.

- **PCMHammer** (https://github.com/PcmHammer/PcmHammer, GPLv3 except the PCM-side kernel): flashing,
  logging, protocol code, checksum validation, and the Avalonia user interface. Used unmodified as a
  git submodule in `extern/PcmHammer`. The PCM kernel files are not part of this repository; they come
  from PCMHammer's official releases, with its licence.
- **PCM Tuner** (https://github.com/GT238/PcmTuner, GPLv3): the Tuner tab, used as a git submodule in
  `extern/PcmTuner`. Its own credits (Universal Patcher, TunerPro, and the libraries it uses) are in its
  `CREDITS.md` and are shown on the Credits tab.
- **Avalonia**, **FluentAvalonia**: UI libraries.
