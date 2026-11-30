[Setup]
AppId=CopyBuffalo-AI
AppName=CopyBuffalo AI
AppVersion={#PackVersion}
AppPublisher=Arkanoidvfx
AppPublisherURL=https://github.com/Arkanoidvfx/CopyBuffalo
DefaultDirName={localappdata}\ArkCopyBuffer\ai
DisableDirPage=yes
UsePreviousAppDir=no
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.17763
SetupMutex=CopyBuffalo-AI-Setup
LicenseFile=MiniCPM5-LICENSE.txt
SetupIconFile=..\Assets\App.ico
OutputBaseFilename=CopyBuffalo-AI-Setup
OutputDir={#OutputDir}
Compression=lzma2/fast
SolidCompression=yes
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"

[Files]
Source: "{#AiDir}\cpu\*"; DestDir: "{app}\cpu"; Flags: ignoreversion recursesubdirs
Source: "{#AiDir}\cuda\*"; DestDir: "{app}\cuda"; Flags: ignoreversion recursesubdirs
Source: "{#AiDir}\licenses\llama-LICENSE.txt"; DestDir: "{app}\licenses"; Flags: ignoreversion
Source: "{#AiDir}\licenses\CUDA-EULA.html"; DestDir: "{app}\licenses"; Flags: ignoreversion
Source: "{#AiDir}\licenses\VC-REDIST.txt"; DestDir: "{app}\licenses"; Flags: ignoreversion
Source: "MiniCPM5-LICENSE.txt"; DestDir: "{app}\licenses"; Flags: ignoreversion
Source: "THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "{src}\{#ModelName}"; DestDir: "{app}\models"; Hash: "{#ModelHash}"; ExternalSize: {#ModelSize}; Flags: external ignoreversion; Check: LocalModel
Source: "https://github.com/Arkanoidvfx/CopyBuffalo/releases/download/{#PackTag}/{#ModelName}"; DestName: "{#ModelName}"; DestDir: "{app}\models"; Hash: "{#ModelHash}"; ExternalSize: {#ModelSize}; Flags: external download ignoreversion; Check: not LocalModel

[Code]
function LocalModel(): Boolean;
begin
  Result := FileExists(ExpandConstant('{src}\{#ModelName}'));
end;
