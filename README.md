# iPhoner — Fast Windows USB iPhone Photo Copier

A lightweight, zero-dependency Windows utility (`iPhoner.exe`, ~90 KB) that connects directly to an iPhone over USB via the native **Windows Portable Devices (WPD)** COM API, examines all photos and their capture years in seconds, and copies selected years to your PC at maximum USB throughput.

## Features

- **Native Windows WPD Bulk Scanning**: Uses `IPortableDevicePropertiesBulk` to read metadata for thousands of iPhone photos in seconds (no iTunes or third-party drivers required).
- **Year-Based Filtering**: Groups all detected photos, videos, and `.AAE` edit sidecars by year taken, with checkboxes for choosing any combination of years.
- **High-Speed Pipelined Transfer**: Streams directly from `IPortableDeviceResources::GetStream` using large pooled buffers (`256 KB–2 MB`) and an asynchronous background disk writer so USB reads never stall waiting on disk flushes, atomic renames, or timestamp updates.
- **Safe & Resumable**: Writes to temporary `.iphoner.tmp` files before renaming, skips already-copied files by filename and size on repeat runs, automatically disambiguates duplicate filenames across DCIM folders, and preserves original capture timestamps.
- **Flexible Organization**:
  - `Year` subfolders (`2024\IMG_1234.HEIC`) — default
  - `Year\Month` subfolders (`2024\2024-06\IMG_1234.HEIC`)
  - `Flat` folder
  - `Preserve iPhone folders` (`Internal Storage\202406__\...`)
- **Dual Mode**: Launch `iPhoner.exe` directly for the desktop GUI, or pass flags from PowerShell/Command Prompt for scripted CLI runs.

## Quick Start (GUI)

1. Download the latest release zip from the **Releases** page and extract both `iPhoner.exe` and `iPhoner.exe.config` into the same folder (or build from source with `build.ps1`).
2. Plug your iPhone into your PC over USB, unlock it, and tap **Trust** if prompted.
3. Double-click `iPhoner.exe`.
4. Click **Scan iPhone** to examine all photos by year.
5. Check the years you want to copy (and optionally enable **Videos** or **Edit Sidecars (.AAE)**).
6. Choose your destination folder and click **Copy Selected Photos**.

## Speed Tips

- **Keep Originals (biggest speedup!)**: On your iPhone, go to **Settings → Photos → Transfer to Mac or PC** and select **Keep Originals**. The default *Automatic* mode forces the iPhone to transcode HEIC photos to JPEG on the fly over USB, which dramatically reduces transfer speed.
- **Use a fast cable/port**: On USB-C iPhones (iPhone 15 Pro / 16 Pro and newer), a USB 3 (5–10 Gbps) cable plugged into a blue/SS USB 3 port can transfer much faster than a USB 2.0 charging cable.
- **Keep the screen awake**: Keeping the iPhone unlocked during large transfers avoids iOS pausing PTP access.

## Command-Line Usage (CLI)

When run from PowerShell or Command Prompt with arguments, `iPhoner.exe` runs in CLI mode:

```powershell
# List connected USB portable devices
.\iPhoner.exe --list

# Scan iPhone and display a breakdown table by year
.\iPhoner.exe --scan

# Copy only photos from 2024 and 2025 into Year subfolders (default)
.\iPhoner.exe --copy --years 2024,2025 --dest "D:\iPhoneBackup"

# Copy photos AND videos from a year range into Year\Month subfolders
.\iPhoner.exe --copy --years 2022-2025 --include-videos --layout year-month --dest "D:\iPhoneBackup"

# Copy all media (photos, videos, .AAE sidecars) from all years
.\iPhoner.exe --copy --all-media --dest "D:\iPhoneBackup"

# Run built-in automated self-tests
.\iPhoner.exe --self-test
```

### CLI Options

| Flag | Description |
| --- | --- |
| `--list`, `-l` | List connected USB portable devices |
| `--scan`, `-s` | Scan device and print media breakdown by year |
| `--copy`, `-c` | Copy matching files to `--dest` |
| `--device`, `-d <index\|name>` | Select device by index from `--list` or partial name (default: first iPhone) |
| `--dest`, `-o <folder>` | Destination directory on PC |
| `--years`, `-y <spec>` | Years to copy: single (`2024`), list (`2022,2024`), range (`2021-2024`), `unknown`, or `all` |
| `--include-videos` | Include videos (`.MOV`, `.MP4`, etc.) |
| `--include-sidecars` | Include edit sidecars (`.AAE`, `.XMP`) |
| `--videos-only` | Copy videos only (exclude photos) |
| `--all-media` | Copy photos, videos, and sidecars |
| `--layout <mode>` | `year` (default), `year-month`, `flat`, or `dcim` |
| `--overwrite` | Overwrite existing destination files instead of skipping |
| `--no-timestamps` | Do not apply original capture dates to copied files |
| `--self-test` | Run built-in automated verification tests |
| `--help`, `-h` | Show usage help |

## Rebuilding from Source

No Visual Studio or external SDK is required — `build.ps1` compiles directly using the `.NET Framework 4.x` C# compiler built into Windows:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

### Source Files

- `src/WpdInterop.cs` — Native Windows Portable Devices (WPD) COM interfaces, `PROPVARIANT` marshaling, and date parsing.
- `src/MediaModels.cs` — Data models, media classification, year summary aggregation, and formatting helpers.
- `src/WpdDeviceClient.cs` — USB device discovery, bulk WPD metadata scanner (with graceful fallback), and raw COM `IStream` reader.
- `src/FastPhotoCopier.cs` — Pipelined producer-consumer USB-to-disk copier with pooled buffers, collision handling, resume skip, retry logic, and timestamp preservation.
- `src/MainForm.cs` — High-DPI Windows Forms desktop GUI (`PerMonitorV2`).
- `src/CliRunner.cs` — Optional CLI runner.
- `src/SelfTests.cs` — Built-in automated self-tests.
- `src/Program.cs` — Dual-mode entry point (GUI when launched without arguments, CLI when arguments are passed).
- `src/app.manifest` & `src/app.config` — Per-Monitor V2 DPI awareness configuration.

## License

MIT — see [LICENSE](LICENSE).
