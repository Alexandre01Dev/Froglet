; Native payload from an unpacked frog-win-x64.zip. Optional managed components remain at aa94f6bcfba4.
#ifndef Payload
  #error Supply /DPayload
#endif
#ifndef FrogVersion
  #error Supply /DFrogVersion
#endif
#ifndef OutputDir
  #define OutputDir "."
#endif
[Setup]
; Never change the AppId: it is how a newer setup finds the installed frog to upgrade.
AppId={{C0A2EE7B-BDE1-4359-835F-CFBA0539D67B}
AppName=Froglet
AppVersion={#FrogVersion}
AppVerName=Froglet {#FrogVersion}
AppPublisher=Froglet
AppComments=frog, the command-line tool of the Froglet language, and its editor tools
DefaultDirName={%USERPROFILE}\.frog-native
; frog, its scripts and its editor tools all expect ~\.frog (or FROG_HOME): the folder is not offered.
DisableDirPage=no
DefaultGroupName=Froglet
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#OutputDir}
OutputBaseFilename=frog-setup-{#FrogVersion}-win-x64
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ChangesEnvironment=yes
UninstallDisplayName=Froglet {#FrogVersion}
UninstallDisplayIcon={app}\bin\frog.exe
VersionInfoVersion={#FrogVersion}
VersionInfoProductName=Froglet
ShowLanguageDialog=auto

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "fr"; MessagesFile: "compiler:Languages\French.isl"

[Files]
Source: "{#Payload}\fletvm_*.dll"; DestDir: "{app}\bin"; Flags: ignoreversion
Source: "{#Payload}\frog.exe"; DestDir: "{app}\bin"; Flags: ignoreversion
Source: "{#Payload}\fletvm.exe"; DestDir: "{app}\bin"; Flags: ignoreversion
Source: "{#Payload}\runtime\*"; DestDir: "{app}\runtime"; Flags: ignoreversion recursesubdirs
Source: "{#Payload}\ai\*"; DestDir: "{app}\ai"; Flags: ignoreversion recursesubdirs
Source: "{#Payload}\LICENSE*"; DestDir: "{app}"
