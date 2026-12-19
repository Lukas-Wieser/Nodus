; Inno Setup script (https://jrsoftware.org/isinfo.php) for the Windows build of Parametrus.
; Build:  iscc /DAppVersion=0.4.0 /DSourceDir=..\publish\win-x64 installer\parametrus.iss
; Result: publish\parametrus-v0.4.0_win-x64-setup.exe
;
; Install mode: the setup asks "Install for all users" (Program Files, needs admin rights) or
; "Install for me only" (%LocalAppData%\Programs\Parametrus, no admin rights). Silent: /ALLUSERS or /CURRENTUSER.
#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\publish\win-x64"
#endif

[Setup]
; fixed id: later versions update the same installation
AppId={{B7E4C2A1-5D3F-4E8A-9C61-2F0A7D1B8E34}
AppName=Parametrus
AppVersion={#AppVersion}
AppPublisher=Lukas Wieser
AppPublisherURL=https://github.com/Lukas-Wieser/Parametrus
AppSupportURL=https://github.com/Lukas-Wieser/Parametrus/issues
AppUpdatesURL=https://github.com/Lukas-Wieser/Parametrus/releases
VersionInfoVersion={#AppVersion}
DefaultDirName={autopf}\Parametrus
DefaultGroupName=Parametrus
UninstallDisplayIcon={app}\Parametrus.exe
SetupIconFile=..\src\Parametrus.Editor\Assets\parametrus.ico
LicenseFile=..\LICENSE
OutputDir=..\publish
OutputBaseFilename=parametrus-v{#AppVersion}_win-x64-setup
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
; ask for the install mode (all users = admin, current user = no admin rights)
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog commandline
; a running Parametrus is closed (and not restarted: Parametrus has to be started after Tekla)
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "german"; MessagesFile: "compiler:Languages\German.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
; AI agents: add the MCP server to Claude Desktop (merged into its settings, backup first). Other programs, folder and options: Parametrus > Help > Connect AI agent (MCP).
Name: "mcp"; Description: "Connect Claude Desktop to Parametrus (AI agent, MCP server)"; GroupDescription: "AI agents:"; Flags: unchecked

[InstallDelete]
; update of an installation made under the old name "Nodus": remove the old program files and shortcuts
Type: files; Name: "{app}\Nodus*"
Type: filesandordirs; Name: "{autoprograms}\Nodus"
Type: files; Name: "{autodesktop}\Nodus.lnk"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\Parametrus"; Filename: "{app}\Parametrus.exe"
Name: "{group}\{cm:UninstallProgram,Parametrus}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Parametrus"; Filename: "{app}\Parametrus.exe"; Tasks: desktopicon

[Run]
; the agent may use the graphs in Documents; propose mode (changes are shown first). runasoriginaluser: the settings of the user who installs, not of the administrator account of a UAC prompt
Filename: "{app}\mcp\parametrus-mcp.exe"; Parameters: "install --client claude-desktop --root ""{userdocs}"" --apply-mode propose"; Tasks: mcp; Flags: runhidden runasoriginaluser
; no automatic start: Parametrus must be started after Tekla (otherwise it cannot connect)
; user settings, components and graphs in %AppData%\Parametrus stay when uninstalling (the old %AppData%\Nodus is copied there at the first start)

[UninstallRun]
; take the server out of the settings of the AI programs it was connected to (nothing happens if it was never connected)
Filename: "{app}\mcp\parametrus-mcp.exe"; Parameters: "uninstall"; Flags: runhidden skipifdoesntexist; RunOnceId: "RemoveMcp"
