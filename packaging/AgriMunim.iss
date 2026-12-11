; Inno Setup 6 script for AgriMunim 1.0.0
; Compile with: iscc packaging\AgriMunim.iss
; Expects the published app in ..\dist\AgriMunim (see dist\README-PACKAGING.md).

#define AppName "AgriMunim"
#define AppVersion "1.0.0"
#define AppPublisher "AgriMunim"
#define AppExeName "AgriMunim.exe"
#define SourceDir "..\dist\AgriMunim"

[Setup]
AppId={{9F2C1B64-3E7A-4C0D-9B21-7A5E4D3C2B10}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher={#AppPublisher}
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
OutputDir=..\dist
OutputBaseFilename=AgriMunim-{#AppVersion}-setup
SetupIconFile=..\src\AgriMunim.Desktop\Assets\agrimunim.ico
UninstallDisplayIcon={app}\{#AppExeName}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
PrivilegesRequired=admin
; The shop's data lives in %LOCALAPPDATA%\AgriMunim and is never modified by setup or uninstall.

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts:"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExeName}"
Name: "{group}\Uninstall {#AppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExeName}"; Description: "Start {#AppName}"; Flags: nowait postinstall skipifsilent

[Code]
function RuntimeUnder(RootKey: Integer): Boolean;
var
  Names: TArrayOfString;
  I: Integer;
begin
  Result := False;
  if RegGetValueNames(RootKey, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App', Names) then
    for I := 0 to GetArrayLength(Names) - 1 do
      if Pos('8.', Names[I]) = 1 then
      begin
        Result := True;
        Exit;
      end;
end;

function DesktopRuntimePresent: Boolean;
begin
  { the runtime installer registers under the 64-bit view, the 32-bit view, or per-user }
  Result := RuntimeUnder(HKLM64) or RuntimeUnder(HKLM32)
         or RuntimeUnder(HKCU64) or RuntimeUnder(HKCU32);
end;

function InitializeSetup: Boolean;
var
  ErrorCode: Integer;
begin
  Result := True;
  if not DesktopRuntimePresent then
  begin
    if MsgBox('AgriMunim needs the Microsoft .NET 8 Desktop Runtime (x64), which is not installed on this PC.' + #13#10 + #13#10 +
              'Open the download page now? Install it, then run this setup again.',
              mbConfirmation, MB_YESNO) = IDYES then
      ShellExec('open', 'https://dotnet.microsoft.com/download/dotnet/8.0/runtime', '', '', SW_SHOWNORMAL, ewNoWait, ErrorCode);
    Result := False;
  end;
end;
