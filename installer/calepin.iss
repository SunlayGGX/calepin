; Calepin installer, compiled by build.ps1:  ISCC /DAppVersion=x.y.z installer\calepin.iss
#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#define AppName "Calepin"
#define AppURL "https://github.com/SunlayGGX/calepin"
#define AppExe "Calepin.exe"
#define ProgId "Calepin.Text"

[Setup]
AppId={{C2B7A0D4-6E0B-4B6E-9B0E-3C4D7F1A52E9}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=SunlayGGX
AppPublisherURL={#AppURL}
AppSupportURL={#AppURL}/issues
AppUpdatesURL={#AppURL}/releases
AppComments=Text editor for plain text
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
AllowNoIcons=yes
LicenseFile=..\LICENSE
OutputDir=..\build\installer
OutputBaseFilename=Calepin-{#AppVersion}-setup
SetupIconFile=..\src\Calepin\calepin.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
VersionInfoVersion={#AppVersion}.0
VersionInfoProductName={#AppName}
VersionInfoDescription={#AppName} Setup
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
WizardImageFile=wizard.bmp
WizardSmallImageFile=wizard-small.bmp
; "Install for all users" or "only for me": asked first. Updates keep the earlier answer.
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=dialog commandline
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
ChangesAssociations=yes
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "french"; MessagesFile: "compiler:Languages\French.isl"

[CustomMessages]
english.Windows=Windows integration:
english.ContextMenu=Add "Edit with {#AppName}" to the right-click menu of files
english.OpenWith=Offer {#AppName} for text files (.txt, .log, .md, .csv, .ini and more)
english.EditWith=Edit with {#AppName}
english.DefaultApps=Open Windows Default apps, to make {#AppName} your default text editor
english.RemoveData=Also delete your {#AppName} settings, its session and any unsaved text it still keeps?
french.Windows=Intégration à Windows :
french.ContextMenu=Ajouter « Modifier avec {#AppName} » au clic droit sur les fichiers
french.OpenWith=Proposer {#AppName} pour les fichiers texte (.txt, .log, .md, .csv, .ini et autres)
french.EditWith=Modifier avec {#AppName}
french.DefaultApps=Ouvrir « Applications par défaut » de Windows, pour faire de {#AppName} l'éditeur de texte par défaut
french.RemoveData=Supprimer aussi les réglages de {#AppName}, sa session et les textes non enregistrés qu'il conserve ?

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "contextmenu"; Description: "{cm:ContextMenu}"; GroupDescription: "{cm:Windows}"
Name: "openwith"; Description: "{cm:OpenWith}"; GroupDescription: "{cm:Windows}"

[InstallDelete]
; Files of an earlier version that this one no longer has.
Type: files; Name: "{app}\*.dll"

[Files]
Source: "..\build\app\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion
Source: "..\native\bin\License.txt"; DestDir: "{app}"; DestName: "Scintilla-license.txt"; Flags: ignoreversion

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{group}\{cm:UninstallProgram,{#AppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; Right-click menu
Root: HKA; Subkey: "Software\Classes\*\shell\{#AppName}"; ValueType: string; ValueName: ""; ValueData: "{cm:EditWith}"; Flags: uninsdeletekey; Tasks: contextmenu
Root: HKA; Subkey: "Software\Classes\*\shell\{#AppName}"; ValueType: string; ValueName: "Icon"; ValueData: """{app}\{#AppExe}"",0"; Tasks: contextmenu
Root: HKA; Subkey: "Software\Classes\*\shell\{#AppName}\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""; Tasks: contextmenu
; Document type, "Open with", and Settings > Default apps
Root: HKA; Subkey: "Software\Classes\{#ProgId}"; ValueType: string; ValueName: ""; ValueData: "Text Document"; Flags: uninsdeletekey; Tasks: openwith
Root: HKA; Subkey: "Software\Classes\{#ProgId}\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\{#AppExe},0"; Tasks: openwith
Root: HKA; Subkey: "Software\Classes\{#ProgId}\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#AppExe}"" ""%1"""; Tasks: openwith
Root: HKA; Subkey: "Software\{#AppName}"; Flags: uninsdeletekey; Tasks: openwith
Root: HKA; Subkey: "Software\{#AppName}\Capabilities"; ValueType: string; ValueName: "ApplicationName"; ValueData: "{#AppName}"; Tasks: openwith
Root: HKA; Subkey: "Software\{#AppName}\Capabilities"; ValueType: string; ValueName: "ApplicationDescription"; ValueData: "Text editor for plain text"; Tasks: openwith
Root: HKA; Subkey: "Software\RegisteredApplications"; ValueType: string; ValueName: "{#AppName}"; ValueData: "Software\{#AppName}\Capabilities"; Flags: uninsdeletevalue; Tasks: openwith
#define Ext(str E) \
  'Root: HKA; Subkey: "Software\Classes\' + E + '\OpenWithProgids"; ValueType: string; ValueName: "' + ProgId + '"; ValueData: ""; Flags: uninsdeletevalue; Tasks: openwith' + NewLine + \
  'Root: HKA; Subkey: "Software\' + AppName + '\Capabilities\FileAssociations"; ValueType: string; ValueName: "' + E + '"; ValueData: "' + ProgId + '"; Tasks: openwith'
#emit Ext(".txt")
#emit Ext(".text")
#emit Ext(".log")
#emit Ext(".md")
#emit Ext(".markdown")
#emit Ext(".csv")
#emit Ext(".tsv")
#emit Ext(".ini")
#emit Ext(".cfg")
#emit Ext(".conf")
#emit Ext(".inf")
#emit Ext(".nfo")
#emit Ext(".srt")

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent runasoriginaluser
Filename: "ms-settings:defaultapps?registeredAppMachine={#AppName}"; Description: "{cm:DefaultApps}"; Flags: shellexec postinstall skipifsilent nowait unchecked runasoriginaluser; Tasks: openwith; Check: IsAdminInstallMode
Filename: "ms-settings:defaultapps?registeredAppUser={#AppName}"; Description: "{cm:DefaultApps}"; Flags: shellexec postinstall skipifsilent nowait unchecked; Tasks: openwith; Check: not IsAdminInstallMode
; Started by the in-app updater: come back with the same tabs.
Filename: "{app}\{#AppExe}"; Flags: nowait runasoriginaluser; Check: Relaunch

[Code]
function Relaunch: Boolean;
var
  I: Integer;
begin
  Result := False;
  for I := 1 to ParamCount do
    if CompareText(ParamStr(I), '/RELAUNCH') = 0 then Result := True;
end;

// Offer to remove per-user data on uninstall. The default is to keep it: it can hold text that was never saved.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usPostUninstall) and not UninstallSilent and DirExists(ExpandConstant('{userappdata}\Calepin')) then
    if MsgBox(CustomMessage('RemoveData'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      DelTree(ExpandConstant('{userappdata}\Calepin'), True, True, True);
end;