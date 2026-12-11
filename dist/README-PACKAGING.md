# AgriMunim 1.0.0 - packaging notes

## The installer (what you send to the shop)

    dist/AgriMunim-1.0.0-Setup.exe     (~75 MB, one file)

One file, everything inside: the app, the .NET runtime, the WPF libraries. The shop
PC needs no .NET install and no internet. Copy it on a pen drive, double-click:

- it copies itself to `%LOCALAPPDATA%\Programs\AgriMunim`,
- makes a desktop and Start-menu shortcut and a Settings > Apps > AgriMunim entry,
- starts the installed copy, which shows the **activation window**.

The file is not signed, so Windows SmartScreen may ask for "More info > Run anyway"
the first time.

## Activation - what makes a copied file useless

The setup exe itself can be copied freely; what stops reuse is the license check:

- On first start the app shows a Machine ID (a fingerprint of that PC's Windows
  MachineGuid) and refuses to go further without a matching license key.
- You generate the key with `tools/keygen.py` (kept with you, never shipped):

      python tools/keygen.py <the-machine-id-they-sent>

  it prints the key to give back. A key works only on that one PC: the same exe
  copied to another machine asks that machine's own ID and no existing key matches.

- The key is stored in `%LOCALAPPDATA%\AgriMunim\license.dat` and is re-checked
  against the machine on every start, so copying that file elsewhere does nothing.

## Other builds in dist/

| Folder / file | What it is |
|---|---|
| `AgriMunim-1.0.0-Setup.exe` | the installer described above |
| `AgriMunim/`, `AgriMunim-1.0.0-win64.zip` | older framework-dependent build, needs .NET 8 runtime on the PC |

## Where the shop's data lives

    %LOCALAPPDATA%\AgriMunim\agrimunim.db     database
    %LOCALAPPDATA%\AgriMunim\license.dat      activation key for this PC
    %LOCALAPPDATA%\AgriMunim\logs\*.log       one log file per day

Set `AGRIMUNIM_DATA_DIR` to keep all of it somewhere else (another drive, for
example). Nothing the app writes lives in the program folder, so upgrading is "run the
new setup exe" and uninstalling never touches invoices, stock or udhaar. Back up from
inside the app (Backup screen); the backup file is encrypted.

## Rebuilding the installer

    cd AgriMunim
    sh tools/dotnet.sh publish src/AgriMunim.Desktop/AgriMunim.Desktop.csproj -c Release -r win-x64 --self-contained \
        -p:PublishSingleFile=true -p:IncludeAllContentForSelfExtract=true -p:EnableCompressionInSingleFile=true \
        -p:EnableSingleFileAnalyzer=false -o dist/singlefile

`dist/singlefile/AgriMunim.exe` is the new installer: on first run it copies itself
into `%LOCALAPPDATA%\Programs\AgriMunim`, makes shortcuts and relaunches from there
(see `src/AgriMunim.Desktop/Services/SelfInstaller.cs`). Set `AGRIMUNIM_INSTALL_DIR`
to test the install into another folder.

The icon is generated from code, not hand-drawn: `python tools/make-icon.py`.

## Notes and open items

- The app now targets **.NET 10** (was .NET 8). The build machine only has the .NET 10
  SDK, and the .NET 8 targeting packs cannot be fetched offline; the runtime shipped in
  the installer is the machine's .NET 10.0.15.
- The runtime and targeting packs used by the offline build are regenerated locally by
  scripts in the session `tmp/` (`make-ref-packs.ps1`, `make-runtime-packs.ps1`) from
  `C:\Program Files\dotnet\shared\...`; they land in the session NuGet feed.
- The Inno Setup script `packaging/AgriMunim.iss` remains uncompiled - it needs Inno
  Setup installed - and is now only a fallback; the self-install exe is the shipped path.
- The exe is unsigned: SmartScreen shows "Windows protected your PC" once per PC.
