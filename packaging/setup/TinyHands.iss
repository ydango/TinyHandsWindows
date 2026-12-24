; The setup program, built with Inno Setup (https://jrsoftware.org/isinfo.php). Run scripts/build-setup.ps1 to build it.
; It installs for the current user only, so it never asks for administrator rights.

; The published app. build-setup.ps1 passes the folder.
#ifndef Source
  #define Source "..\..\publish\TinyHands"
#endif
#define Exe Source + "\TinyHands.exe"
#ifnexist Exe
  #error TinyHands.exe not found. Publish TinyHands first, or use build-setup.ps1.
#endif
; The exe says 1.2.3.0; the last number is always 0.
#define Version RemoveFileExt(GetVersionNumbersString(Exe))
; The processors it runs on: x64compatible, which includes ARM PCs that emulate, or arm64. build-setup.ps1 passes it.
#ifndef Processors
  #define Processors "x64compatible"
#endif
#define RunKey "Software\Microsoft\Windows\CurrentVersion\Run"

[Setup]
; Windows recognises an installed TinyHands by this ID. Changing it would break upgrades.
AppId={{84E40D2D-F20B-409B-96B0-1D02D88D4594}
AppName=TinyHands
AppVersion={#Version}
AppVerName=TinyHands {#Version}
AppPublisher=Bill Rivers
AppPublisherURL=https://github.com/ydango/TinyHandsWindows
AppSupportURL=https://github.com/ydango/TinyHandsWindows/issues
AppUpdatesURL=https://github.com/ydango/TinyHandsWindows/releases
VersionInfoVersion={#Version}
PrivilegesRequired=lowest
MinVersion=10.0
ArchitecturesAllowed={#Processors}
ArchitecturesInstallIn64BitMode={#Processors}
; For the current user this is %LOCALAPPDATA%\Programs\TinyHands.
DefaultDirName={autopf}\TinyHands
DisableProgramGroupPage=yes
UninstallDisplayName=TinyHands
UninstallDisplayIcon={app}\TinyHands.exe
SetupIconFile=..\..\src\TinyHands\TinyHands.ico
WizardStyle=modern
Compression=lzma2
SolidCompression=yes
RestartApplications=no

[Messages]
FinishedLabel=TinyHands is installed. Its hand icon is next to the clock, or behind the ^ arrow there.%n%nClick the icon or press Ctrl+Alt+H to turn the pointer on. Press Esc to turn it off.

[Files]
Source: "{#Source}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{autoprograms}\TinyHands"; Filename: "{app}\TinyHands.exe"

[Registry]
; "Start with Windows" may be on for a copy from the zip. Point it at this copy, so that deleting the zip's folder is safe.
Root: HKCU; Subkey: "{#RunKey}"; ValueType: string; ValueName: "TinyHands"; ValueData: """{app}\TinyHands.exe"""; Check: StartsWithWindows

[Run]
Filename: "{app}\TinyHands.exe"; Description: "Start TinyHands"; Flags: nowait postinstall skipifsilent
; A silent update has no such box, so it starts TinyHands again if it was running. Explorer does it, so that TinyHands doesn't
; run as administrator when the update does, and whoever waits for setup doesn't wait for TinyHands too.
Filename: "{win}\explorer.exe"; Parameters: """{app}\TinyHands.exe"""; Flags: nowait skipifnotsilent; Check: WasRunning

[Code]
const
  // The names SingleInstance.cs uses. Version 1.0.0 was called TinyHand.
  Mutexes = 'TinyHands.SingleInstance,TinyHand.SingleInstance';
  LinkKey = 'Software\Classes\tinyhands';
  GENERIC_WRITE = $40000000;
  OPEN_EXISTING = 3;
  IDENTIFY_ONLY = $00110000; // whoever listens can see who is calling, but can't act as this user
  INVALID_HANDLE = -1;

var
  ClosedCopy: Boolean;

function GetCurrentProcessId: DWORD; external 'GetCurrentProcessId@kernel32.dll stdcall';
function ProcessIdToSessionId(ProcessId: DWORD; var SessionId: DWORD): BOOL; external 'ProcessIdToSessionId@kernel32.dll stdcall';
function CreateFile(Name: String; Access, Share: DWORD; Security: Integer; Disposition, Flags: DWORD; Template: Integer): Integer; external 'CreateFileW@kernel32.dll stdcall';
function WriteFile(Handle: Integer; Data: AnsiString; Count: DWORD; var Written: DWORD; Overlapped: Integer): BOOL; external 'WriteFile@kernel32.dll stdcall';
function CloseHandle(Handle: Integer): BOOL; external 'CloseHandle@kernel32.dll stdcall';

// Sends "quit" over the pipe that a running copy listens on (see SingleInstance.cs).
procedure SendQuit(AppName: String);
var
  Session, Written: DWORD;
  Pipe: Integer;
begin
  if not ProcessIdToSessionId(GetCurrentProcessId, Session) then Exit;
  Pipe := CreateFile(Format('\\.\pipe\%s-%d-%s', [AppName, Session, GetUserNameString]), GENERIC_WRITE, 0, 0, OPEN_EXISTING, IDENTIFY_ONLY, 0);
  if Pipe = INVALID_HANDLE then Exit;
  WriteFile(Pipe, 'quit'#13#10, 6, Written, 0);
  CloseHandle(Pipe);
end;

// Closes the copy that is running, wherever it came from. Returns False if it is still there after 10 seconds.
function QuitRunningCopy: Boolean;
var
  I: Integer;
begin
  for I := 0 to 39 do
  begin
    Result := not CheckForMutexes(Mutexes);
    if Result then
    begin
      if I > 0 then Sleep(500); // it lets go of the mutex just before it ends
      Exit;
    end;
    if I mod 8 = 0 then
    begin
      SendQuit('TinyHands');
      SendQuit('TinyHand');
    end;
    Sleep(250);
  end;
end;

// Called when the user clicks Install. Setup shows the text we return and stops.
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  ClosedCopy := CheckForMutexes(Mutexes);
  if not QuitRunningCopy then
    Result := 'TinyHands is still running. Right-click its icon next to the clock, choose Quit, then try again.';
end;

function WasRunning: Boolean;
begin
  Result := ClosedCopy;
end;

function StartsWithWindows: Boolean;
begin
  Result := RegValueExists(HKCU, '{#RunKey}', 'TinyHands');
end;

// Removes the links and "Start with Windows", unless they belong to another copy of TinyHands.
procedure RemoveRegistryEntries;
var
  Exe, Value: String;
begin
  Exe := ExpandConstant('"{app}\TinyHands.exe"');
  if RegQueryStringValue(HKCU, LinkKey + '\shell\open\command', '', Value) and (CompareText(Value, Exe + ' "%1"') = 0) then
    RegDeleteKeyIncludingSubkeys(HKCU, LinkKey);
  if RegQueryStringValue(HKCU, '{#RunKey}', 'TinyHands', Value) and (CompareText(Value, Exe) = 0) then
    RegDeleteValue(HKCU, '{#RunKey}', 'TinyHands');
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
begin
  if Step = usUninstall then
  begin
    if not QuitRunningCopy then
    begin
      SuppressibleMsgBox('TinyHands is still running. Right-click its icon next to the clock, choose Quit, then try again.', mbError, MB_OK, IDOK);
      Abort;
    end;
    RemoveRegistryEntries;
  end;
end;
