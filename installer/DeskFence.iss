; DeskFence Windows Kurulum Betiği (Inno Setup 6)
; Derleme: ISCC.exe /DAppVersion=0.8.2 installer\DeskFence.iss

#ifndef AppVersion
  #define AppVersion "0.8.2"
#endif

#ifndef SourceExe
  #define SourceExe "..\publish\self-contained\DeskFence.exe"
#endif

#ifndef OutputDir
  #define OutputDir "..\release-assets"
#endif

[Setup]
AppId={{8F6D4A1E-5B7C-4D2A-9E31-7C4E2B9A1D05}
AppName=DeskFence
AppVersion={#AppVersion}
AppVerName=DeskFence {#AppVersion}
AppPublisher=DeskFence
AppPublisherURL=https://github.com/soldierdem/deskfence
AppSupportURL=https://github.com/soldierdem/deskfence/issues
AppUpdatesURL=https://github.com/soldierdem/deskfence/releases
DefaultDirName={autopf}\DeskFence
DefaultGroupName=DeskFence
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
SetupIconFile=..\src\DeskFence\Assets\DeskFence.ico
UninstallDisplayIcon={app}\DeskFence.exe
UninstallDisplayName=DeskFence
LicenseFile=..\LICENSE
OutputDir={#OutputDir}
OutputBaseFilename=DeskFence-{#AppVersion}-Setup-x64
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "turkish"; MessagesFile: "compiler:Languages\Turkish.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "autostart"; Description: "Windows açıldığında DeskFence'i otomatik başlat"; GroupDescription: "Ek seçenekler:"
Name: "desktopicon"; Description: "Masaüstüne kısayol ekle"; GroupDescription: "Ek seçenekler:"; Flags: unchecked

[Files]
Source: "{#SourceExe}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\DeskFence"; Filename: "{app}\DeskFence.exe"
Name: "{autodesktop}\DeskFence"; Filename: "{app}\DeskFence.exe"; Tasks: desktopicon

[Registry]
; StartupRegistration.cs ile birebir aynı kayıt defteri değeri
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "DeskFence"; ValueData: """{app}\DeskFence.exe"""; Tasks: autostart; Flags: uninsdeletevalue

[Run]
Filename: "{app}\DeskFence.exe"; Description: "DeskFence'i şimdi başlat"; Flags: nowait postinstall skipifsilent

[Code]
procedure StopRunningDeskFence();
var
  ResultCode: Integer;
  ExePath: String;
begin
  ExePath := ExpandConstant('{app}\DeskFence.exe');
  if FileExists(ExePath) then
  begin
    // Önce --exit sinyaliyle temiz kapanmasını iste (layout.json kaydedilsin, simgeler geri gelsin).
    Exec(ExePath, '--exit', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Sleep(300);
  end;
  // Eski sürümler (0.8.1 ve öncesi) --exit desteklemiyorsa veya hâlâ açıksa zorla kapat.
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/IM DeskFence.exe /F', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(250);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopRunningDeskFence();
  Result := '';
end;

function InitializeUninstall(): Boolean;
begin
  StopRunningDeskFence();
  Result := True;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    DataDir := ExpandConstant('{userappdata}\DeskFence');
    if DirExists(DataDir) then
    begin
      if MsgBox('Kayıtlı kutu düzeniniz ve ayarlarınız (' + DataDir + ') da silinsin mi?' + #13#10 +
                'Hayır derseniz yeniden kurduğunuzda kutularınız aynen korunur.',
                mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      begin
        DelTree(DataDir, True, True, True);
      end;
    end;
  end;
end;
