Requires the wix tool be installed

```powershell
dotnet tool install --global wix --version 4.0.6
setx PATH "%PATH%;C:\Users\<USERNAME>\.dotnet\tools"
$dotnetToolsPath = "$env:USERPROFILE\.dotnet\tools"
$env:PATH += ";$dotnetToolsPath"
```

Use the [download_release](https://github.com/TownSuite-DevGroup/TownSuite.MsiCreator/blob/main/download_release.ps1) script as part of build pipelines to download specific releases of msicreator.

Examples

List available options
```powershell
.\TownSuite.MsiCreator.exe -Help
```

Basic msi with a main executable
```powershell
.\TownSuite.MsiCreator.exe -CompanyName "<CompanyName>" -Product "<Product>" -Version "<Version>" -SrcBinDirectory "<SrcBinDirectory>" -OutputDirectory "<OutputDirectory>" -MainExecutable "<MainExecutable>" -ProductGuid "<ProductGuid>" -Platform "x64"
```

with product url
```powershell
.\TownSuite.MsiCreator.exe -CompanyName "<CompanyName>" -Product "<Product>" -Version "<Version>" -SrcBinDirectory "<SrcBinDirectory>" -OutputDirectory "<OutputDirectory>" -MainExecutable "<MainExecutable>" -ProductGuid "<ProductGuid>" -Platform "x64" -UrlInfoAbout "<https://example.com>" -UrlUpdateInfo "<https://example.com>"
```

Without placeholders example
```powershell
.\TownSuite.MsiCreator.exe -CompanyName "Example" -Product "Example" -Version "1.0.0" -SrcBinDirectory "C:\\Source\Directory\With\Your\Exe" -OutputDirectory "C:\\OutputDirectory" -MainExecutable "Example.exe" -ProductGuid "ee85df4f-6f19-4d3a-85bd-91b94657650f" -Platform "x64" -UrlInfoAbout "https://example.com" -UrlUpdateInfo "https://example.com"
```

`-Src` takes the build to package as a folder, a `.zip`, or a tar archive compressed with Zstandard (`.tar.zst`), gzip (`.tar.gz`) or not at all (`.tar`). The format is read from the file's content, not its name. `-SrcZip` and `-SrcBinDirectory` still work and mean the same thing.

An archive is extracted to a temporary folder that is deleted afterwards; a folder is used in place and never deleted. When the source holds just one folder and `-MainExecutable` is inside it, as with TownSuite release packages whose files sit under `x64\`, that folder is used as the root.

Tar archives may be ustar, GNU or pax format (what GNU tar, bsdtar and .NET write). Entries that would land outside the extraction folder, links, and device files are rejected.

NSIS exe with main executable

```powershell
.\TownSuite.MsiCreator.exe -OutputType "exe" -CompanyName "<CompanyName>" -Product "<Product>" -Version "<Version>" -SrcBinDirectory "<SrcBinDirectory>" -OutputDirectory "<OutputDirectory>" -MainExecutable "<MainExecutable>" -ProductGuid "<ProductGuid>" -Platform "x64"
```

The exe installer and its uninstaller close a running copy of the product before they replace or remove any file, so an install over an older version, or an uninstall from Add/Remove Programs, works while the app is open. Only copies running from the install folder count, so a side-by-side install of another version or a copy elsewhere is left alone. The user is asked first; a silent run (`/S`) closes it without asking. The app gets a close request and a few seconds to exit on its own before it is killed. `-CloseProcesses "tsintel.exe;other.exe"` names further executables that ship in the same folder and hold its files open.

Copies in other users' sessions (a hosted desktop, a push running as SYSTEM) cannot be asked to close, so they stop the install with exit code 3 rather than being killed with unsaved work; `-CloseOtherSessions` opts into killing them. Exit code 1 means the user cancelled at the prompt, 3 that a process could not be closed or belongs to another session, and 4 (uninstall) that some files were still in use and were left in place. The matching is done by a small PowerShell script the installer carries (`CloseRunningApp.ps1`, written next to the `.nsi`); where PowerShell cannot run the script (blocked, or refused by an execution policy), the installer proceeds as it did before this step existed.

## msi and msix with nFPM (no WiX, runs on Linux)

`-MsiBackend nfpm` builds the msi with goreleaser's [nFPM](https://nfpm.goreleaser.com) instead of WixSharp and WiX, and `-OutputType msix` builds an MSIX the same way. nFPM writes the Windows Installer database and the MSIX container itself, so neither needs WiX, Wine or Windows. msicreator writes an nFPM config for the build and runs `nfpm pkg`.

Install nFPM 2.49 or later (`winget install goreleaser.nfpm`, `brew install goreleaser/tap/nfpm`, or a [release archive](https://github.com/goreleaser/nfpm/releases)). msicreator looks for it at `-NfpmPath`, then `NFPM_PATH`, then next to msicreator, then on the `PATH`.

The `net8.0` build is the cross-platform one (Linux, macOS, Windows). It has no WixSharp, so nfpm is its default and only msi backend. The `net8.0-windows` and `net48` builds keep WixSharp as the default.

```sh
# Linux build server
dotnet TownSuite.MsiCreator.dll -MsiBackend nfpm -CompanyName "Example" -Product "Example" -Version "1.0.0" -Src ./build.tar.zst -OutputDirectory ./out -MainExecutable "Example.exe" -ProductGuid "ee85df4f-6f19-4d3a-85bd-91b94657650f" -InstallScope perUser

# MSIX (signed, so it can be installed): the PFX password is read from NFPM_PASSPHRASE
NFPM_PASSPHRASE=... dotnet TownSuite.MsiCreator.dll -OutputType msix -Logo ./logo.png -SignPfx ./codesign.pfx -CompanyName "Example" -Product "Example" -Version "1.0.0" -Src ./build -OutputDirectory ./out -MainExecutable "Example.exe" -ProductGuid "ee85df4f-6f19-4d3a-85bd-91b94657650f"
```

| Option | Meaning |
|---|---|
| `-MsiBackend <wixsharp\|nfpm>` | What builds the msi. |
| `-NfpmPath <path>` | The nfpm executable. |
| `-InstallDir <folder>` | Install folder name, default the product name. `Company\Product` needs an nFPM release with [goreleaser/nfpm#1242](https://github.com/goreleaser/nfpm/pull/1242). |
| `-ShortcutIcon <path\|none>` | Shortcut icon: an exe or dll with icon resources. Default: the main executable when it has an icon. |
| `-Logo <png>` | MSIX package and tile logo (required for msix). |
| `-SignPfx <path>` | Sign the msi or msix. The password comes from the `NFPM_PASSPHRASE` environment variable, never the command line. |
| `-TimestampUrl <url>` | RFC 3161 timestamp server for the msi signature. |

The nfpm msi uses `-ProductGuid` as its upgrade code, as WixSharp does. It differs from the WixSharp msi in these ways, and msicreator prints a warning for each that applies:

- It installs to `%ProgramFiles%\<InstallDir>` or `%LOCALAPPDATA%\Programs\<InstallDir>` rather than `...\<Company>\<Product>`, so the first nfpm-built upgrade of an existing install moves it.
- The install wizard is minimal (welcome and licence, progress, finish) with no folder choice; `msiexec INSTALLFOLDER=...` still sets the folder. An RTF licence is shown as plain text and is also installed as `EULA.txt`.
- `perUserOrMachine` is built as per-machine; nFPM has no dual-scope package.
- `-SideBySide` is not supported: nFPM packages always upgrade older versions.
- Services get auto start, stop on upgrade and removal on uninstall, but not delayed auto start or restart-on-failure.
- Shortcuts are advertised shortcuts.

# MSI Info

The msi by default will install per user.

## Install Per User

Users can double click the msi or run it via powershell.

```powershell
msiexec /i "MyProduct.msi"
```

Install as a non admin the filepath will be

- C:\Users\[User]\AppData\Local\Programs\[CompanyName]\[Product]


## Install Per Machine

- C:\Program Files\[CompanyName]\[Product]


To install the application machine-wide:
```powershell
msiexec /i "MyProduct.msi" ALLUSERS=1
```

