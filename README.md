# MetroZip

A Windows Metro UI archive manager built with C# / WPF (.NET 10), combining open-source **7-Zip**, **7-Zip-zstd**, **Brotli**, **Zstandard**, **LZ4**, **SharpCompress**, and **DiscUtils.Iso9660** with built-in **Zip Bomb Guard** protection and Windows Explorer context menu integration.

---

## Features

- **Broad Archive & Disk Image Support (60+ Formats)**
  - **Read & Extract**: `7z`, `zip`, `zipx`, `rar`, `rar5`, `iso`, `udf`, `wim`/`esd`, `tar`, `br`/`tbr`/`tar.br` (Brotli), `zst`/`tzst`/`tar.zst` (Zstandard), `lz4`/`tlz4`/`tar.lz4`, `lz`/`tlz`/`tar.lz` (LZip), `gz`/`tgz`, `bz2`/`tbz2`, `xz`/`txz`, `lzma`, `lz5`, `lizard`, `cab`, `chm`, `cpio`, `deb`, `rpm`, `dmg`, `hfs`, `ext2/3/4`, `ntfs`, `fat`, `vhd`/`vhdx`, `vmdk`, `vdi`, `qcow2`, `squashfs`, `nsis`, `msi`, `arj`, `lzh`, `xar`, `apk`, `jar`, `001`.
  - **Create & Modify**: `7z`, `zip`, `iso` (ISO-9660 + Joliet), `tar.br`, `tar.zst`, `tar.lz4`, `tar.gz`, `tar`, `wim`, `br`, `zst`, `lz4`, `gz`, `bz2`, `xz`, and self-extracting `.exe` (SFX).
- **Maximum Creation & Extraction Liberty**
  - Compression levels (`0 - Store` to `9 - Ultra`), methods (`LZMA2`, `FLZMA2`, `BROTLI`, `ZSTD`, `LZ4`, `LZ5`, `LIZARD`, `PPMd`, `BZip2`, `Deflate`, `Deflate64`, `Copy`), dictionary/word/solid sizes, CPU thread slider, split volumes (`10M`, `100M`, `700M`, `4092M`, custom), AES-256 / ZipCrypto encryption, header encryption (`-mhe=on`), update modes, symlinks/NTFS streams, custom raw 7z CLI flags, and live CLI preview.
  - Smart Extract (avoids redundant root folders), Flatten Paths, selective entry extraction, integrity testing, and CRC-32 / MD5 / SHA-1 / SHA-256 checksums.
- **Zip Bomb Guard & Pre-Extraction Warning Dialog**
  - Static and streaming checks for extreme compression ratios, oversized extractions, archive entry floods, nested archive bombs (`42.zip` patterns), Zip-Slip path traversal (`../`, rooted paths), and runtime decompression size explosions.
  - Halts extraction and presents a Metro warning dialog before proceeding or aborting.
- **Windows Metro UI**
  - Built on `MahApps.Metro` with flat command tiles, Dark/Light Metro themes, 8 accent colors, Home Panorama drag-and-drop, split folder-tree + file grid browser, and slide-in Settings & Shell flyout.
- **Windows Explorer Context Menu & Dual-Mode Installer**
  - Cascading right-click menu (`Open in MetroZip`, `Extract Here`, `Extract to Folder (Smart)`, `Extract Files...`, `Test Archive Integrity`, `Compress to .zip`, `Compress to .7z`, `Compress to .iso`, `Add to Archive...`) with multi-select IPC batching.
  - `MetroZipSetup.exe` supports **Current User (No Admin)** and **All Users (Admin / UAC)** installs, with explicit dependency disclosure and non-admin restrictions notice.

---

## Folder Structure

```text
MetroZip/
├── Engine/                      # Bundled 7-Zip binaries (7z.exe, 7z.dll, 7z.sfx, License.txt)
├── src/
│   ├── MetroZip.Core/           # Archive engine, Brotli/Zstd/LZ4/ISO codecs, Zip Bomb Guard, registry shell service
│   ├── MetroZip.App/            # Windows Metro WPF desktop app & dialogs
│   └── MetroZip.Installer/      # Dual-mode MetroZipSetup.exe installer with dependency disclosure
├── tests/
│   └── MetroZip.Tests/          # xUnit unit & integration tests
├── .env.example                 # Example environment variable configuration
├── .gitignore
├── LICENSE                      # MIT License
├── MetroZip.slnx                # .NET solution file
├── README.md
└── DEPENDENCIES.txt             # SDK, NuGet, and external tool dependency manifest (not a pip file)
```

---

## Requirements

- **OS**: Windows 10 or Windows 11 (x64)
- **For Building from Source**: [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (`10.0.100+`)
- **For Running `MetroZipSetup.exe`**: Standalone self-contained executable (no preinstalled .NET runtime required). Optional `7-Zip-zstd` modern codecs (~763 KB) can be downloaded during setup from GitHub.

---

## Installation

### Option 1: Using the Installer (`MetroZipSetup.exe`)
1. Run `dist\setup\MetroZipSetup.exe`.
2. Choose an installation mode:
   - **Current User Only (No Admin)**: Installs to `%LocalAppData%\Programs\MetroZip` with `HKCU` context menus. *(Restrictions: single Windows account only; cannot write to `Program Files` or `HKLM`; elevated apps may not show `HKCU` context menus due to UAC isolation; protected system destination folders remain restricted.)*
   - **All Users (Admin Privileges)**: Triggers UAC elevation and installs to `C:\Program Files\MetroZip` with machine-wide `HKLM` context menus.
3. Review the **Dependencies & Modern Codecs** list (`7-Zip 26.02 Core Engine`, `7-Zip-zstd Modern Codecs`, optional `.NET 10 Desktop Runtime` / `NanaZip`) and click **Install Now**.

Silent CLI install example:
```powershell
.\MetroZipSetup.exe --mode user --silent
```

### Option 2: Building from Source
```powershell
git clone <your-repo-url> MetroZip
cd MetroZip
dotnet restore
dotnet test -c Release
dotnet build src\MetroZip.App\MetroZip.App.csproj -c Release
```

---

## How to Run

- **GUI**: Launch `MetroZip.exe` from the Start Menu, Desktop shortcut, or `src\MetroZip.App\bin\Release\net10.0-windows\MetroZip.exe`.
- **Windows Explorer Context Menu**: Right-click any file or folder (on Windows 11 click **Show more options** / `Shift+F10`) → **MetroZip**.
- **CLI**:
  ```powershell
  MetroZip.exe --open "archive.7z"
  MetroZip.exe --extract-smart "bundle.tar.br"
  MetroZip.exe --compress-iso "D:\MyDiscFolder"
  MetroZip.exe --create-dialog "file1.txt" "folderA"
  MetroZip.exe --test "backup.zst"
  ```

---

## Configuration (Environment Variables)

Copy `.env.example` to `.env` next to `MetroZip.exe` (or set system/user environment variables). Never commit `.env` or real secrets.

| Variable | Default | Description |
| :--- | :--- | :--- |
| `METROZIP_ENGINE_PATH` | *(auto-detected)* | Custom path to `7z.exe` or `NanaZipC.exe` |
| `METROZIP_SETTINGS_DIR` | `%AppData%\MetroZip` | Custom directory for `settings.json` |
| `METROZIP_DEFAULT_FORMAT` | `7z` | Default format in Create Archive (`7z`, `zip`, `iso`, `tar.br`, `tar.zst`, `tar.lz4`, `tar.gz`) |
| `METROZIP_BOMB_GUARD_ENABLED` | `true` | Enable/disable Zip Bomb Guard (`true` / `false`) |
| `METROZIP_BOMB_MAX_SIZE_MB` | `4096` | Max allowed uncompressed size (MB) before warning dialog |
| `METROZIP_BOMB_MAX_RATIO` | `100` | Max allowed compression ratio (`N:1`) before warning dialog |
| `METROZIP_BOMB_MAX_ENTRIES` | `50000` | Max archive entry count before warning dialog |
| `METROZIP_BOMB_MAX_NESTED` | `15` | Max nested archive count before warning dialog |
| `METROZIP_CODECS_URL` | `github.com/mcmilk/7-Zip-zstd/...` | Override download URL for `Codecs-x64.7z` in installer |
| `METROZIP_API_KEY` | *(empty placeholder)* | Optional token placeholder for custom extensions (never hardcode secrets) |

---

## Short Usage Example (C# Core Library)

```csharp
using MetroZip.Core.Engine;
using MetroZip.Core.Models;

var service = new ArchiveService();

// 1. Create a Brotli TAR archive or ISO-9660 image
await service.CreateArchiveAsync(new CreateArchiveOptions
{
    OutputPath = @"D:\output\release.tar.br", // or release.iso
    InputPaths = [@"D:\input\app"],
    Format = "tar.br", // or "iso"
    CompressionLevel = 7
});

// 2. Extract with Zip Bomb Guard callback
var result = await service.ExtractAsync(
    new ExtractOptions
    {
        ArchivePath = @"D:\output\release.tar.br",
        DestinationDirectory = @"D:\extracted",
        PathMode = ExtractPathMode.SmartRootStrip
    },
    new ZipBombSettings(),
    onZipBombDetected: report =>
    {
        Console.WriteLine($"Warning: {report.Summary}");
        return Task.FromResult(ZipBombDecision.Abort);
    });
```

---

## License

Licensed under the [MIT License](LICENSE). Bundled third-party binaries (`7-Zip` and `7-Zip-zstd` codecs) remain under their respective open-source licenses (`LGPL-2.1` / `BSD-3-Clause` / `MIT`).
