; Lockwren's Windows installer, built with Inno Setup 6 (jrsoftware.org).
;
;   ISCC /DAppVersion=26.3.0-build.7 /DNumericVersion=26.3.0 /DArch=x64 /DSource=<staged folder> /O<output folder> lockwren.iss
;
; Arch: x64 or arm64. Source: a folder made by installer/stage.sh.
; It installs for the current user without asking for admin rights; the
; first page offers to install for everyone instead.

#ifndef AppVersion
  #error Pass /DAppVersion=<version>
#endif
#ifndef NumericVersion
  #define NumericVersion AppVersion
#endif
#ifndef Arch
  #error Pass /DArch=x64 or /DArch=arm64
#endif
#ifndef Source
  #error Pass /DSource=<staged folder>
#endif

[Setup]
AppId={{7030E709-2015-4439-8B85-B0E5AAAB281F}
AppName=Lockwren
AppVersion={#AppVersion}
AppVerName=Lockwren {#AppVersion}
AppPublisher=Lockwren
AppPublisherURL=https://github.com/millikens/lockwren
AppSupportURL=https://github.com/millikens/lockwren/blob/main/docs/user-guide/README.md
AppUpdatesURL=https://github.com/millikens/lockwren/releases
VersionInfoVersion={#NumericVersion}
DefaultDirName={autopf}\Lockwren
DefaultGroupName=Lockwren
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
#if Arch == "arm64"
ArchitecturesAllowed=arm64
ArchitecturesInstallIn64BitMode=arm64
#else
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif
MinVersion=10.0.17763
OutputBaseFilename=Lockwren-{#AppVersion}-win-{#Arch}-setup
SetupIconFile=..\..\branding\lockwren\lockwren.ico
UninstallDisplayIcon={app}\Lockwren.exe
UninstallDisplayName=Lockwren
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
; Closes a running Lockwren before replacing its files
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#Source}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Lockwren"; Filename: "{app}\Lockwren.exe"
Name: "{autodesktop}\Lockwren"; Filename: "{app}\Lockwren.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Lockwren.exe"; Description: "{cm:LaunchProgram,Lockwren}"; Flags: nowait postinstall skipifsilent

; Before its files go, Lockwren takes itself out of the browsers (for the
; user uninstalling), puts back KeePassXC's registration if it replaced it,
; and deletes its copy of the browser proxy from %LOCALAPPDATA%\Lockwren.
[UninstallRun]
Filename: "{app}\Lockwren.exe"; Parameters: "--unregister-browsers"; Flags: runhidden; RunOnceId: "UnregisterBrowsers"

; Databases are wherever you saved them, and settings stay in
; %APPDATA%\Lockwren for a reinstall.
