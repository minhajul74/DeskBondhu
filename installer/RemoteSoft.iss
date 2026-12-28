; Builds RemoteSoft-Setup.exe. "dotnet publish" runs this file, see RemoteSoft.App.csproj.
; Installs for the current Windows user only, so no administrator password is needed.

#define Version GetStringFileInfo(AppExe, "FileVersion")

[Setup]
AppId={{6E0C6A0B-3B53-4B53-9C43-0D4E0F6F6B52}
AppName=RemoteSoft
AppVersion={#Version}
AppVerName=RemoteSoft
AppPublisher=Md Minhajul Islam
AppPublisherURL=https://github.com/minhajul74/RemoteSoft
VersionInfoVersion={#Version}
PrivilegesRequired=lowest
MinVersion=10.0
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
DefaultDirName={localappdata}\Programs\RemoteSoft
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
CloseApplications=no
WizardStyle=modern
SetupIconFile=..\src\RemoteSoft.App\RemoteSoft.ico
UninstallDisplayIcon={app}\RemoteSoft.exe
OutputBaseFilename=RemoteSoft-Setup

[Messages]
WizardSelectTasks=Install RemoteSoft
SelectTasksDesc=See and control a friend's PC, with their permission.
SelectTasksLabel2=Press Install to continue. Your sign-in and address stay the same when you update.

[Tasks]
Name: desktopicon; Description: "Put an icon on the desktop"

[Files]
Source: "{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\RemoteSoft"; Filename: "{app}\RemoteSoft.exe"
Name: "{autodesktop}\RemoteSoft"; Filename: "{app}\RemoteSoft.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\RemoteSoft.exe"; Description: "Open RemoteSoft"; Flags: nowait postinstall skipifsilent
Filename: "{app}\RemoteSoft.exe"; Flags: nowait; Check: IsUpdate

; .NET unpacks the exe into this folder and leaves the files of older versions there.
[InstallDelete]
Type: filesandordirs; Name: "{%TEMP}\.net\RemoteSoft"

[UninstallDelete]
Type: filesandordirs; Name: "{%TEMP}\.net\RemoteSoft"

[Code]
const
  Synchronize = $100000;
  ErrorAccessDenied = 5;

function OpenEvent(Access: Cardinal; Inherit: Boolean; Name: String): THandle;
  external 'OpenEventW@kernel32.dll stdcall';
function CloseHandle(Handle: THandle): Boolean;
  external 'CloseHandle@kernel32.dll stdcall';

// The app holds this event while it is open. Access is denied when it runs as administrator.
function IsRunning: Boolean;
var
  Handle: THandle;
begin
  Handle := OpenEvent(Synchronize, False, 'Local\RemoteSoft-running');
  if Handle <> 0 then
  begin
    CloseHandle(Handle);
    Result := True;
  end
  else
    Result := DLLGetLastError = ErrorAccessDenied;
end;

// True when the app started this setup after the person pressed Update.
function IsUpdate: Boolean;
begin
  Result := ExpandConstant('{param:update|0}') = '1';
end;

// The person closes the app, so a session never ends by surprise.
function WaitUntilClosed: Boolean;
begin
  Result := True;
  while Result and IsRunning do
    Result := SuppressibleMsgBox('RemoteSoft is open. Close it, then press OK.',
      mbInformation, MB_OKCANCEL, IDCANCEL) = IDOK;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Attempt: Integer;
begin
  // After Update, the app needs a moment to close itself.
  for Attempt := 1 to 75 do
    if IsUpdate and IsRunning then
      Sleep(200);

  if not WaitUntilClosed then
    Result := 'Close RemoteSoft and start the setup again.';
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = wpSelectTasks then
    WizardForm.NextButton.Caption := SetupMessage(msgButtonInstall);
end;

function InitializeUninstall: Boolean;
begin
  Result := WaitUntilClosed;
end;
