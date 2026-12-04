# Windows App SDK: Storage.Pickers ignore `IAsyncOperation.Cancel()` while the dialog is open

`Microsoft.Windows.Storage.Pickers` (`FileSavePicker`, `FolderPicker`, `FileOpenPicker`) do not react to `Cancel()` on the returned `IAsyncOperation`. The modal dialog stays open and its owner window stays disabled until the person closes the dialog, and `Completed` fires only then. This repro runs on Windows only.

## Reproduce locally (Windows x64)

Prerequisites: PowerShell 7, .NET SDK 11.0.100 (`global.json`), an interactive desktop (the app shows real file dialogs).

```powershell
./eng/repro.ps1 -Leg bug       # the bug
./eng/repro.ps1 -Leg control   # the control
./eng/repro.ps1 -Leg fix       # the fix, applied from user code
```

Each command builds the app, runs it, writes `results/<leg>/` and asserts the outcome.

## Observed vs expected

After `Cancel()`, the app waits 10 s, then records the state:

| Picker | Observed on `bug` | Expected |
| --- | --- | --- |
| `FileSavePicker`, `FolderPicker`, `FileOpenPicker` | `Completed` has not fired, the dialog is still visible, the owner window is disabled | the dialog closes, `Completed` fires as `Canceled`, the owner is enabled |

The app then posts `WM_CLOSE` to the dialog as cleanup; only then does `Completed` fire (as `Canceled`).

## Versions

- `Microsoft.WindowsAppSDK` 2.7.0 (current stable), unpackaged, self-contained, `net11.0-windows10.0.19041.0`, win-x64
- .NET SDK 11.0.100 (`global.json`), runner `windows-2025`
- Not claimed: whether the old `Windows.Storage.Pickers` close their dialog on `Cancel()`. The same code is in `main` and in the 2.7.0 sources.

## Legs

`.github/workflows/repro.yml` runs one job per leg. The WinForms app creates an owner window, starts each of the three pickers on it, waits up to 30 s for a visible `#32770` dialog owned by that window, applies the leg's trigger, and writes `results.json` plus screenshots. `eng/repro.ps1` (its Assert phase runs `eng/assert-results.ps1`) compares them with the expectations and writes the job summary table.

| Leg | Trigger | Expected |
| --- | --- | --- |
| `bug` | `Cancel()` | not completed after 10 s, dialog visible, owner disabled (for all 3 pickers) |
| `control` | no `Cancel()`; the dialog is closed with `WM_CLOSE`, like a person closing it | completes as `Completed` with a null result, dialog gone, owner enabled |
| `fix` | `Cancel()` plus `WM_CLOSE` to the dialog, from user code | completes as `Canceled`, dialog gone, owner enabled |

Nothing passes vacuously: a missing `results.json`, a missing `D13-REPRO-DONE` marker line, a dialog that never appeared (an infrastructure problem), or fewer than 3 pickers fails the leg. The workflow is green only when the bug leg shows the bug and the control and fix legs are clean.

CI: https://github.com/TheCodeTraveler/winappsdk-picker-cancel-repro/actions/runs/47255421894 (green = the bug job shows the bug; control and fix jobs are clean)

Upstream issue: https://github.com/microsoft/WindowsAppSDK/issues/7021

## Root cause and recommended fix

Each `Pick*Async` is a C++/WinRT coroutine. It checks its cancellation token before creating the `IFileDialog`, blocks in `IFileDialog::Show`, and checks the token again only after `Show` returns. It registers no `cancellation_token::callback` and never calls `IFileDialog::Close`, so `Cancel()` only marks the operation `Canceled`.

Recommended fix: after creating the dialog, register a cancellation callback that ends `Show`, either by posting `WM_CLOSE` to the dialog (its `HWND` from `IOleWindow::GetWindow` in the `IFileDialogEvents` sink) or by calling `IFileDialog::Close(HRESULT_FROM_WIN32(ERROR_CANCELLED))` on the dialog's thread. The `fix` leg shows the `WM_CLOSE` half from user code; user code cannot make `Cancel()` itself do this, so the leg posts it right after `Cancel()`.
