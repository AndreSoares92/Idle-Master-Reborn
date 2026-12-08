# Changelog

All notable changes to **Idle Master Reborn** are documented in this file.

## [1.0.4] - 2026-12-06

### Added
- **Automatic config migration on folder move:** Moving `IdleMasterReborn.exe` to a new folder now automatically migrates the most recent `user.config` from `%LocalAppData%\IdleMasterReborn\` so settings are preserved.
- **Single-instance window activation:** Launching Idle Master Reborn while it is already running now restores and focuses the existing window (including from the system tray) instead of exiting silently.

### Fixed
- **Crash-safe logging in AppData:** Moved `error.log` from the application directory to `%LocalAppData%\IdleMasterReborn\error.log` and wrapped log writes in a `try/catch`, preventing crashes when running from read-only folders.
- **Async HTTP response handling:** Fixed `CookieClient.GetWebResponse` async override calling the synchronous `base.GetWebResponse(request)` and added null guards for `HttpWebResponse` and `ResponseUri`.
- **Menu state sync:** Fixed `tmrCheckSteam_Tick` unconditionally re-enabling `Skip`, `Pause`, and `Resume` menu items regardless of active mode or button visibility.
- **Null guards:** Added `CurrentBadge == null` checks in `blacklistCurrentGameToolStripMenuItem_Click` and `lblGameName_LinkClicked`.
- **Working directory independence:** Resolved `steam-idle.exe` and `steam_api.dll` relative to `AppDomain.CurrentDomain.BaseDirectory` instead of `Environment.CurrentDirectory`.
- **Resource disposal:** Properly disposed `CookieClient`, `WebClient`, `Process`, WMI objects, and modal dialogs.
- **Release build configuration:** Removed the `DEBUG` constant from `Release|AnyCPU` and `Release|x86` configurations.

## [1.0.3] - 2026-12-01

### Added
- **Farm selected to target:** Added option to farm only selected games up to a target hour goal in Hour Booster.
- **Unvetted games support:** Included unvetted apps when loading the Steam library.

### Improved
- **Hour Booster:** Added 2-minute checks, continuous backfill for exited/completed games, and prioritized games closest to the target hours.
- **Main window & UI:** Enforced minimum `ListView` column widths so headers never clip, delayed showing the *Stop Hour Boost* link until the library finishes loading, and displayed total remaining games below target hours on the main screen.

## [1.0.2] - 2026-11-28

### Improved
- Improved Hour Booster accuracy, continuous backfill, dark `ListView` polish, and added the main-screen *Stop Hour Boost* link.

## [1.0.1] - 2026-11-26

### Added
- **Automatic token refresh:** Added silent Steam token refresh using `steamRefresh_steam`.
- **Account mismatch warning:** Added warning when the local Steam client is logged into a different account.
- **Legacy config migration:** Automatically migrates legacy `IdleMasterExtended` `user.config` section names on startup.

### Improved
- **Dark theme & UI:** Added dark scrollbars, headers, and title bars; eliminated the white header gap in dark `ListView` controls; improved contrast for disabled controls and inputs; fixed right-edge label clipping and dark search box border.
- **System tray:** Single left-click on the tray icon now restores the window.
- **Security:** Made the advanced authentication dialog write-only (removed cookie reveal button).

### Fixed
- Fixed GitHub Releases update checker HTTP 403 error.
- Fixed main window layout and Hour Booster override bug.
- Removed unused progress bar from the status strip.

## [1.0.0] - 2026-11-24

### Added
- Initial release of **Idle Master Reborn** with WebView2 Steam login, DPAPI-encrypted multi-account switcher, Hour Booster & Game Library browser, Auto/Light/Dark themes, 25 languages, system tray & window position persistence, and GitHub Releases update checker.
