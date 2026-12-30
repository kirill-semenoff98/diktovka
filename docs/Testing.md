# Testing Diktovka

Run from the root in 64-bit PowerShell on Windows. The test runner puts each run under a unique test-output directory. Never use your personal dictation data for bug reports.

| Command | Coverage |
| --- | --- |
| `.\build.ps1` | Compile the Windows x64 executable with warnings treated as errors. |
| `.\build.ps1 -Tests` | Text targeting, WAV encoding, silence, six simulated UI cultures, history, DPAPI, rollback after failed edits, synthetic reboot, popup layout, vocabulary filtering and previews. No model download. |
| `.\build.ps1 -DesktopTests -Device` | Additional private clipboard, menu keys, isolated accessibility controls, competing windows and movement tests. WinMM queries input format support without recording. Requires a Windows session and compatible input device. |

The audio layer can be exercised with a synthetic mono 16 kHz 16-bit PCM sample. Copy the generated Check.exe from the test output next to the built executable and installed dependencies in a disposable folder. Run `Check.exe pipe` with the raw PCM bytes on stdin, without a WAV header. Use a binary-safe pipe or file redirect. The transcript goes to stdout and the backend to stderr.

## 1.0.0 local checks

- Russian, English and Mandarin synthetic speech on CPU and CUDA, with and without contextual hints. Language detection worked on the separate samples. Some words and characters differed. A recording containing both Russian and English sometimes produced translated or transliterated text.
- Clipboard replacement and restoration, a competing copy operation, password and disabled fields, input cancellation, original selection and closed fields.
- 6,770 flyout positions, 400 position checks with the history panel open, repeated topmost interruptions, loss of mouse capture and cancellation of a close request.
- Russian and English controls rendered from sample data. Japanese, Chinese and German UI cultures selected English. The simulations do not change Windows settings.

These checks do not certify every microphone, language, application or driver. Live dictation into an external account and a real Windows restart are outside this automated suite.
