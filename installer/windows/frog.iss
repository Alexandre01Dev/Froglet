; The Windows setup of frog: frog-setup-<version>-win-x64.exe, built by installer/release/build-release.sh with
; Inno Setup 6 (ISCC). Per user, without administrator rights: frog goes to %USERPROFILE%\.frog\bin, as install.ps1
; puts it, and that folder joins the user's PATH. The optional parts are copied to %USERPROFILE%\.frog\share and set
; up by `frog setup` itself, so the setup and the command line install them the same way:
;
;   registry    writes the frogpkg registry to ~\.frog\config
;   lsp         the standalone language server, ~\.frog\bin\froglet-lsp.exe (no .NET needed)
;   vscode      the VS Code extension (shown only when VS Code is found)
;   froglight   FrogLight, ~\.frog\bin\froglight.exe (when the release carries it), and the libraries its archive
;               carries beside it (Engine.dll, libwinpthread-1.dll), which the setup copies to ~\.frog\bin itself
;
; Running a newer setup upgrades in place (same AppId); Settings > Apps uninstalls. The uninstaller removes what it
; installed and the extension, and leaves the user's data: ~\.frog\cache, ~\.frog\registry, ~\.frog\config.
;
;   ISCC /DFrogVersion=0.1.0 /DPayload=<folder> /DOutputDir=<folder> installer\windows\frog.iss
;
; <Payload> holds frog.exe, release.json and the release's files for the optional parts, and froglight-libs\ with
; the libraries of froglight-win-x64.zip other than froglight.exe.
; Unattended: frog-setup-….exe /VERYSILENT /COMPONENTS="lsp,vscode" (frog itself is always installed).

#ifndef FrogVersion
  #error Pass /DFrogVersion=<version>
#endif
#ifndef Payload
  #error Pass /DPayload=<folder holding frog.exe and the release files>
#endif
#ifndef OutputDir
  #define OutputDir "."
#endif
; Keep it equal to FrogToolchain.RegistryUrl (Froglet.Packages/FrogToolchain.cs).
#define RegistryUrl "http://192.168.0.81:8790"
#define HasFrogLight FileExists(AddBackslash(Payload) + "froglight-win-x64.zip")
#define HasFrogLightLibs DirExists(AddBackslash(Payload) + "froglight-libs")
#define VsixFile FindFirst(AddBackslash(Payload) + "froglet-language-*.vsix", 0)
#if VsixFile
  #define Vsix FindGetFileName(VsixFile)
#else
  #define Vsix ""
#endif

[Setup]
; Never change the AppId: it is how a newer setup finds the installed frog to upgrade.
AppId={{6B0F3C52-9E1D-4C8A-A7F4-2D51F0C8E9B3}
AppName=Froglet
AppVersion={#FrogVersion}
AppVerName=Froglet {#FrogVersion}
AppPublisher=Froglet
AppComments=frog, the command-line tool of the Froglet language, and its editor tools
DefaultDirName={%USERPROFILE}\.frog
; frog, its scripts and its editor tools all expect ~\.frog (or FROG_HOME): the folder is not offered.
DisableDirPage=yes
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

[CustomMessages]
en.TypeFull=Everything
en.TypeCompact=frog only
en.TypeCustom=Choose
en.CompFrog=frog, the command-line tool
en.CompRegistry=Use the package registry {#RegistryUrl}
en.CompLsp=Language server (froglet-lsp), for every editor
en.CompVsCode=VS Code extension
en.CompFrogLight=FrogLight (LilyFrame pages in a window)
en.TaskPath=Add frog to my PATH
en.SettingUp=Setting up the language server, the extension and FrogLight...
en.SetupFailed=frog setup could not install every part (code %1). Its log: %2%nRun "frog doctor" in a new terminal to see what is missing.
en.IconDoctor=frog doctor
en.IconUninstall=Uninstall Froglet
fr.TypeFull=Tout
fr.TypeCompact=frog seulement
fr.TypeCustom=Choisir
fr.CompFrog=frog, l'outil en ligne de commande
fr.CompRegistry=Utiliser le registre de paquets {#RegistryUrl}
fr.CompLsp=Serveur de langage (froglet-lsp), pour tous les éditeurs
fr.CompVsCode=Extension VS Code
fr.CompFrogLight=FrogLight (pages LilyFrame dans une fenêtre)
fr.TaskPath=Ajouter frog à mon PATH
fr.SettingUp=Installation du serveur de langage, de l'extension et de FrogLight...
fr.SetupFailed=frog setup n'a pas pu tout installer (code %1). Son journal : %2%nLancez « frog doctor » dans un nouveau terminal pour voir ce qui manque.
fr.IconDoctor=frog doctor
fr.IconUninstall=Désinstaller Froglet

[Types]
Name: "full"; Description: "{cm:TypeFull}"
Name: "compact"; Description: "{cm:TypeCompact}"
Name: "custom"; Description: "{cm:TypeCustom}"; Flags: iscustom

[Components]
Name: "frog"; Description: "{cm:CompFrog}"; Types: full compact custom; Flags: fixed
Name: "registry"; Description: "{cm:CompRegistry}"; Types: full custom
Name: "lsp"; Description: "{cm:CompLsp}"; Types: full
#if Vsix != ""
Name: "vscode"; Description: "{cm:CompVsCode}"; Types: full; Check: VsCodeFound
#endif
#if HasFrogLight
Name: "froglight"; Description: "{cm:CompFrogLight}"; Types: full
#endif

[Tasks]
Name: "path"; Description: "{cm:TaskPath}"

[Files]
Source: "{#Payload}\frog.exe"; DestDir: "{app}\bin"; Flags: ignoreversion; Components: frog
Source: "{#Payload}\release.json"; DestDir: "{app}\share"; Flags: ignoreversion; Components: frog
; What an AI agent reads offline, the ai folder of frog's archive: ~\.frog\ai, replaced whole at each install.
Source: "{#Payload}\ai\*"; DestDir: "{app}\ai"; Flags: ignoreversion recursesubdirs createallsubdirs skipifsourcedoesntexist; Components: frog
Source: "{#Payload}\froglet-lsp-win-x64.zip"; DestDir: "{app}\share"; Flags: ignoreversion; Components: lsp
#if Vsix != ""
Source: "{#Payload}\{#Vsix}"; DestDir: "{app}\share"; Flags: ignoreversion; Components: vscode
#endif
#if HasFrogLight
Source: "{#Payload}\froglight-win-x64.zip"; DestDir: "{app}\share"; Flags: ignoreversion; Components: froglight
#endif
#if HasFrogLight && HasFrogLightLibs
; FrogLight loads the engine from beside its executable first; a machine without FrogEngine has it nowhere else.
; Copied here, not left to `frog setup`: frog 0.1.0's setup installs FrogLight's executable alone.
Source: "{#Payload}\froglight-libs\*"; DestDir: "{app}\bin"; Flags: ignoreversion recursesubdirs createallsubdirs; Components: froglight
#endif

[Icons]
Name: "{group}\{cm:IconDoctor}"; Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; \
  Parameters: "-NoExit -NoLogo -Command ""& '{app}\bin\frog.exe' doctor"""; WorkingDir: "{%USERPROFILE}"
Name: "{group}\{cm:IconUninstall}"; Filename: "{uninstallexe}"

[UninstallRun]
#if Vsix != ""
Filename: "{cmd}"; Parameters: "/c """"{code:VsCodeLauncher}"" --uninstall-extension frogengine.froglet-language"""; \
  Flags: runhidden; RunOnceId: "RemoveVsCodeExtension"; Components: vscode
#endif

[InstallDelete]
Type: filesandordirs; Name: "{app}\ai"

[UninstallDelete]
; What frog setup and frog update --self put beside frog.
Type: files; Name: "{app}\bin\froglet-lsp.exe"
Type: files; Name: "{app}\bin\froglight.exe"
Type: files; Name: "{app}\bin\*.dll"
Type: files; Name: "{app}\bin\*.old"
Type: files; Name: "{app}\bin\*.new"
Type: files; Name: "{app}\bin\.installed"
; The project window frog new --gui opens (FrogLight's archive carries it).
Type: filesandordirs; Name: "{app}\bin\project-window"
Type: filesandordirs; Name: "{app}\ai"
Type: files; Name: "{app}\setup.log"
Type: dirifempty; Name: "{app}\bin"
Type: dirifempty; Name: "{app}\share"

[Code]
const
  EnvironmentKey = 'Environment';

function VsCodeLauncher(Param: String): String;
var
  Candidate: String;
begin
  Result := '';
  Candidate := ExpandConstant('{localappdata}\Programs\Microsoft VS Code\bin\code.cmd');
  if FileExists(Candidate) then begin Result := Candidate; Exit; end;
  Candidate := ExpandConstant('{commonpf64}\Microsoft VS Code\bin\code.cmd');
  if FileExists(Candidate) then begin Result := Candidate; Exit; end;
  Result := FileSearch('code.cmd', GetEnv('PATH'));
end;

function VsCodeFound: Boolean;
begin
  Result := VsCodeLauncher('') <> '';
end;

{ The user's PATH, without the variable's expansion: a REG_EXPAND_SZ stays one. }
function PathHasEntry(Path, Entry: String): Boolean;
begin
  Result := Pos(';' + Uppercase(RemoveBackslashUnlessRoot(Entry)) + ';',
    ';' + Uppercase(Path) + ';') > 0;
  if not Result then
    Result := Pos(';' + Uppercase(AddBackslash(Entry)) + ';', ';' + Uppercase(Path) + ';') > 0;
end;

procedure AddToPath(Entry: String);
var
  Path: String;
begin
  if not RegQueryStringValue(HKCU, EnvironmentKey, 'Path', Path) then
    Path := '';
  if PathHasEntry(Path, Entry) then
    Exit;
  if (Path <> '') and (Copy(Path, Length(Path), 1) <> ';') then
    Path := Path + ';';
  RegWriteExpandStringValue(HKCU, EnvironmentKey, 'Path', Path + Entry);
end;

procedure RemoveFromPath(Entry: String);
var
  Path, Rest, Part, Kept: String;
  Separator: Integer;
begin
  if not RegQueryStringValue(HKCU, EnvironmentKey, 'Path', Path) then
    Exit;
  Rest := Path;
  Kept := '';
  while Rest <> '' do
  begin
    Separator := Pos(';', Rest);
    if Separator = 0 then
    begin
      Part := Rest;
      Rest := '';
    end else
    begin
      Part := Copy(Rest, 1, Separator - 1);
      Rest := Copy(Rest, Separator + 1, Length(Rest));
    end;
    if (Part <> '') and (CompareText(RemoveBackslashUnlessRoot(Part), RemoveBackslashUnlessRoot(Entry)) <> 0) then
    begin
      if Kept <> '' then Kept := Kept + ';';
      Kept := Kept + Part;
    end;
  end;
  if Kept <> Path then
    RegWriteExpandStringValue(HKCU, EnvironmentKey, 'Path', Kept);
end;

{ The parts frog setup sets up: those ticked, in frog setup's names. }
function SetupParts: String;
begin
  Result := '';
  if WizardIsComponentSelected('registry') then Result := Result + ',registry';
  if WizardIsComponentSelected('lsp') then Result := Result + ',lsp';
#if Vsix != ""
  if WizardIsComponentSelected('vscode') then Result := Result + ',vscode';
#endif
#if HasFrogLight
  if WizardIsComponentSelected('froglight') then Result := Result + ',froglight';
#endif
  if Result <> '' then
    Result := Copy(Result, 2, Length(Result));
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Parts, Log, Frog: String;
  ResultCode: Integer;
begin
  if CurStep <> ssPostInstall then
    Exit;
  if WizardIsTaskSelected('path') then
    AddToPath(ExpandConstant('{app}\bin'));
  { Installed elsewhere than ~\.frog (/DIR=): frog finds its folder through FROG_HOME. }
  if CompareText(RemoveBackslashUnlessRoot(ExpandConstant('{app}')), ExpandConstant('{%USERPROFILE}\.frog')) <> 0 then
    RegWriteStringValue(HKCU, EnvironmentKey, 'FROG_HOME', ExpandConstant('{app}'));
  Parts := SetupParts;
  if Parts = '' then
    Exit;
  WizardForm.StatusLabel.Caption := CustomMessage('SettingUp');
  Frog := ExpandConstant('{app}\bin\frog.exe');
  Log := ExpandConstant('{app}\setup.log');
  { frog setup updates the parts it installed when this release is newer, and keeps a registry the user chose.
    The output goes to a log, the window stays hidden. }
  if not Exec(ExpandConstant('{cmd}'), '/c "set "FROG_HOME=' + ExpandConstant('{app}') + '" && "' + Frog + '" setup --yes --plain --only ' + Parts +
      ' > "' + Log + '" 2>&1"', ExpandConstant('{app}'), SW_HIDE, ewWaitUntilTerminated, ResultCode) then
    ResultCode := -1;
  if (ResultCode <> 0) and not WizardSilent then
    MsgBox(FmtMessage(CustomMessage('SetupFailed'), [IntToStr(ResultCode), Log]), mbError, MB_OK);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Home: String;
begin
  if CurUninstallStep <> usPostUninstall then
    Exit;
  RemoveFromPath(ExpandConstant('{app}\bin'));
  if RegQueryStringValue(HKCU, EnvironmentKey, 'FROG_HOME', Home) and
     (CompareText(RemoveBackslashUnlessRoot(Home), RemoveBackslashUnlessRoot(ExpandConstant('{app}'))) = 0) then
    RegDeleteValue(HKCU, EnvironmentKey, 'FROG_HOME');
end;
