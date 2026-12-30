; Inno Setup script for the Self-contained iCasting installer.
; Build with:
;   ISCC /DAppVersion=1.0.0 /DSourceDir=<staged release files> /O<output dir> installer\iCasting.iss

#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\dist\iCasting-Portable-x64"
#endif

; ▼ アプリ名・リポジトリ名を変更する場合は AppBranding.cs と合わせて更新してください
#define AppName "iCasting"
#define AppExe "iCasting.exe"
#define AppPublisher "xiaomi-ops710"
#define RepoUrl "https://github.com/xiaomi-ops710/iCasting"

[Setup]
; 元フォーク（xenos1337/AirPlayServer）とは独立した新規 GUID
AppId={{7C8B5D9E-42A1-4F36-9B68-3E2A1F0C84D2}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#RepoUrl}
AppSupportURL={#RepoUrl}/issues
AppUpdatesURL={#RepoUrl}/releases
DefaultDirName={autopf}\{#AppName}
DisableProgramGroupPage=yes
LicenseFile=..\LICENSE
OutputBaseFilename=iCasting-Setup-x64
SetupIconFile=..\AirPlayServer\iCasting.ico
UninstallDisplayIcon={app}\{#AppExe}
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
PrivilegesRequired=admin
AppMutex=Local\iCasting.Instance
CloseApplications=yes
UsedUserAreasWarning=no

[Languages]
Name: "japanese"; MessagesFile: "compiler:Languages\Japanese.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; アンインストール時にサインイン時自動起動エントリを削除する
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "iCasting"; ValueType: none; Flags: uninsdeletevalue dontcreatekey

[Run]
; プライベート / ドメインネットワークでの受信通信を許可（Self-contained のため .NET 導入は不要）
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=all dir=in program=""{app}\{#AppExe}"""; Flags: runhidden waituntilterminated
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall add rule name=""{#AppName}"" dir=in action=allow program=""{app}\{#AppExe}"" enable=yes profile=private,domain"; StatusMsg: "Windows ファイアウォールの規則を設定しています..."; Flags: runhidden waituntilterminated
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent runasoriginaluser

[UninstallRun]
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=all dir=in program=""{app}\{#AppExe}"""; Flags: runhidden waituntilterminated; RunOnceId: "RemoveFirewallRule"
