; 프레임 점검기 설치 파일. build.ps1이 SourceExe와 OutputDir를 넘긴다.
#define Version GetVersionNumbersString(SourceExe)
#define ShortVersion Copy(Version, 1, RPos(".", Version) - 1)

[Setup]
AppId={{5B1A0C55-6C0C-4E0B-9C1D-7C1F3E0B7A41}
AppName=프레임 점검기
AppVersion={#ShortVersion}
AppPublisher=FrameDropChecker
AppPublisherURL=https://github.com/BACKUP-TEST-BOT/FrameDropChecker
VersionInfoVersion={#Version}
DefaultDirName={autopf}\FrameDropChecker
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
DisableWelcomePage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.18362
AppMutex=FrameDropChecker.SingleInstance
SetupIconFile=..\src\app.ico
UninstallDisplayIcon={app}\FrameDropChecker.exe
OutputDir={#OutputDir}
OutputBaseFilename=FrameDropChecker-Setup
WizardStyle=modern

[Languages]
Name: "korean"; MessagesFile: "compiler:Languages\Korean.isl"

[Files]
; 자동 업데이트도 이 설치 파일을 실행하므로, 여기에 넣은 파일은 이미 설치한 PC에도 함께 깔린다. 글꼴은 exe 안에 들어 있다.
Source: "{#SourceExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceExe}.config"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\src\fonts\LICENSE.txt"; DestDir: "{app}"; DestName: "Pretendard-LICENSE.txt"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\프레임 점검기"; Filename: "{app}\FrameDropChecker.exe"
Name: "{autodesktop}\프레임 점검기"; Filename: "{app}\FrameDropChecker.exe"

[Run]
Filename: "{app}\FrameDropChecker.exe"; Description: "프레임 점검기 실행"; Flags: nowait postinstall skipifsilent runascurrentuser
; 자동 업데이트로 설치했으면 새 버전을 다시 연다.
Filename: "{app}\FrameDropChecker.exe"; Flags: nowait runascurrentuser; Check: IsUpdate

[Code]
// 배그나 배그의 보안 프로그램이 켜져 있는 동안에는 설치도 제거도 하지 않는다. 다른 게임의 BEService_이름.exe는 보지 않는다.
function GameIsRunning(): Boolean;
var
  Locator, Service, Found: Variant;
begin
  Result := False;
  try
    Locator := CreateOleObject('WbemScripting.SWbemLocator');
    Service := Locator.ConnectServer('.', 'root\cimv2');
    Found := Service.ExecQuery('SELECT ProcessId FROM Win32_Process WHERE Name LIKE "TslGame%" OR Name = "BEService.exe" OR Name = "BEService_x64.exe" OR Name = "BEService_pubg.exe" OR Name = "ExecPubg.exe"');
    Result := Found.Count > 0;
  except
    Log('실행 중인 프로그램을 확인하지 못했습니다: ' + GetExceptionMessage);
  end;
end;

function GameIsClosed(): Boolean;
begin
  Result := not GameIsRunning();
  if not Result then
    SuppressibleMsgBox('배그가 켜져 있습니다.' + #13#10 + '배그를 완전히 끈 뒤 다시 실행해 주세요.', mbInformation, MB_OK, IDOK);
end;

function IsUpdate(): Boolean;
begin
  Result := ExpandConstant('{param:UPDATED|0}') = '1';
end;

function InitializeSetup(): Boolean;
begin
  Result := GameIsClosed();
end;

function InitializeUninstall(): Boolean;
begin
  Result := GameIsClosed();
end;

[UninstallDelete]
Type: filesandordirs; Name: "{app}\recording"
Type: filesandordirs; Name: "{app}\update"

[UninstallRun]
; 켜 둔 Windows 기록이 있으면 멈추고 임시 파일을 지운다.
Filename: "{app}\FrameDropChecker.exe"; Parameters: "--stop"; RunOnceId: "StopRecording"; Flags: runhidden
