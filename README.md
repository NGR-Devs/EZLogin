# EZLogin

Compact auto-login utility for Silkroad online.

![EZLogin interface](docs/screenshot.png)

![EZLogin demo video](https://raw.githubusercontent.com/NGR-Devs/EZLogin/main/docs/demo.mp4)

## Features

- **Encrypted Account Vault**: add, edit (double-click), and delete multiple accounts. Credentials are encrypted locally with **AES-256-GCM + PBKDF2-SHA256** (`%LocalAppData%\EZLogin\accounts.dat`), never stored in plaintext.
- **Embedded Configuration**: default `config.json` is compiled directly inside the executable; user preferences persist to `%LocalAppData%\EZLogin\config.json`.
- **Smart Caret Detection & Field Filling**:
  - Waits at least 1 second after focusing the game window so input settles.
  - Detects the blinking text caret (`|`) in either `ID` or `PW` (pressing `Tab` or clicking if needed).
  - Fills whichever field currently holds the caret first, then switches to the other field and verifies the caret before typing.
  - Submits via `Enter` or by left-clicking the **`Connect`** button (configurable).
- **Accurate `Done` State**:
  - Marks the account button green **`Done`** only when the login screen actually fades out / leaves the login dialog cleanly.
  - Clicking **`Done`** resets it to **`Login`**. Clicking another account resets the previous one automatically.
- **Always-On-Top Without Stealing Focus**: stays above the game window using `SetWindowPos` with `SWP_NOACTIVATE`.
- **Safety Stop**: stops immediately on orange error messages (e.g., `"password entry has failed"`) via visual detection and WinRT OCR, unless the login has already advanced past the login screen.
- **Auto-Update & About**: built-in GitHub release checker and About dialog in the title bar.
- **Quick Cancel**: press `ESC` or click the status badge to cancel at any time.

## Project Structure

- `src/EZLogin.Core`: models, abstractions, config, AES-256-GCM vault, Win32 interop, visual detectors, state machine, automation engine, and GitHub updater.
- `src/EZLogin.Gui`: WPF desktop application (`net8.0-windows10.0.19041.0`) with embedded config and WinRT OCR.
- `tests/EZLogin.Core.Tests`: `xUnit` unit tests.

## Build & Test

```bash
dotnet restore EZLogin.sln
dotnet build EZLogin.sln --configuration Release --no-restore
dotnet test EZLogin.sln --configuration Release --no-build --verbosity normal
```

Publish a framework-dependent single-file `win-x64` executable:

```bash
dotnet publish src/EZLogin.Gui/EZLogin.Gui.csproj -c Release -r win-x64 -p:SelfContained=false -p:PublishSingleFile=true -o artifacts/net8
```
