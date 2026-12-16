; Inno Setup 6 Script for Foundry AI ChatBot
; Target: 64-bit Windows (.NET 10 WPF + Microsoft AI Foundry Local + SQLite)

#define MyAppName "Foundry AI ChatBot"
#ifndef MyAppVersion
#define MyAppVersion "1.0.1"
#endif
#define MyAppPublisher "Foundry Local Solutions"
#define MyAppURL "https://learn.microsoft.com/azure/ai-foundry/foundry-local/"
#define MyAppExeName "FoundryChatBot.exe"

[Setup]
AppId={{D8197779-170F-4D2A-94B6-61D9835848C1}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
OutputDir=Output
OutputBaseFilename=FoundryChatBot-Setup-v{#MyAppVersion}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
ArchitecturesInstallIn64BitMode=x64compatible
ArchitecturesAllowed=x64compatible
PrivilegesRequired=lowest
DisableProgramGroupPage=auto
AppMutex=FoundryChatBot_App_Mutex

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[InstallDelete]
Type: files; Name: "{app}\*.dll"
Type: files; Name: "{app}\*.pdb"
Type: files; Name: "{app}\*.lib"
Type: files; Name: "{app}\*.deps.json"
Type: files; Name: "{app}\*.runtimeconfig.json"
Type: filesandordirs; Name: "{app}\runtimes"

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Excludes: "*.lib,*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

[Code]
function HasDotNet10DesktopRuntimeInHive(const RootKey: Integer): Boolean;
var
  SubKey: String;
  ValueNames: TArrayOfString;
  I: Integer;
begin
  Result := False;
  SubKey := 'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App';
  if RegGetValueNames(RootKey, SubKey, ValueNames) then
  begin
    for I := 0 to GetArrayLength(ValueNames) - 1 do
    begin
      if Copy(ValueNames[I], 1, 3) = '10.' then
      begin
        Result := True;
        Exit;
      end;
    end;
  end;
end;

function IsDotNet10DesktopRuntimeInstalled(): Boolean;
begin
  Result := False;
  // Check native 64-bit view (HKLM64) and 32-bit view (HKLM32 / WOW6432Node),
  // since .NET Windows Desktop Runtime x64 installers commonly register under WOW6432Node.
  if IsWin64 then
  begin
    if HasDotNet10DesktopRuntimeInHive(HKLM64) then
    begin
      Result := True;
      Exit;
    end;
  end;
  if HasDotNet10DesktopRuntimeInHive(HKLM32) then
    Result := True;
end;

function InitializeSetup(): Boolean;
var
  Msg: String;
begin
  if IsDotNet10DesktopRuntimeInstalled() then
  begin
    Result := True;
    Exit;
  end;

  Msg :=
    'The .NET 10 Windows Desktop Runtime (x64) does not appear to be installed on this computer.' + #13#10 + #13#10 +
    'Foundry AI ChatBot requires .NET 10 Windows Desktop Runtime (x64) to run.' + #13#10 +
    'Download it from: https://dotnet.microsoft.com/download/dotnet/10.0' + #13#10 + #13#10 +
    'Do you want to continue with the installation anyway?';

  Result := (SuppressibleMsgBox(Msg, mbConfirmation, MB_YESNO, IDNO) = IDYES);
end;
