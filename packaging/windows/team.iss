#if Milestone != "M0"
#define GestureExcludes "*.pyc,*.pyo,MODEL-STATUS.txt,libportaudio*-asio.dll,libportaudio32bit.dll,libportaudioarm64.dll,libportaudio.dylib"
#else
#define GestureExcludes "*.pyc,*.pyo,MODEL-STATUS.txt"
#endif

[Setup]
AppId=Hyperway.Interior.TeamTrial
AppName=维途
AppVerName=维途
AppVersion={#TrialVersion}
VersionInfoProductName=维途
VersionInfoProductVersion={#TrialVersion}
AppPublisher=Hyperway-Team
DefaultDirName={localappdata}\Programs\维途
UsePreviousAppDir=yes
DefaultGroupName=维途
UsePreviousGroup=no
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
MinVersion=10.0
DisableProgramGroupPage=yes
DisableWelcomePage=no
WizardStyle=modern
SetupIconFile=Hyperway.ico
OutputDir={#OutputRoot}
OutputBaseFilename=Weitu-Windows-x64-Setup
Compression=lzma2/fast
SolidCompression=yes
UninstallDisplayIcon={app}\Hyperway.exe
UninstallDisplayName=维途
SetupLogging=yes

[Languages]
Name: "zh"; MessagesFile: "{#LicenseInputs}\ChineseSimplified.isl"

[Files]
Source: "{#PlayerRoot}\Hyperway.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PlayerRoot}\TuanjiePlayer.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PlayerRoot}\TuanjieCrashHandler64.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PlayerRoot}\GFSDK_Aftermath_Lib.x64.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PlayerRoot}\Hyperway_Data\*"; DestDir: "{app}\Hyperway_Data"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#PlayerRoot}\MonoBleedingEdge\*"; DestDir: "{app}\MonoBleedingEdge"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#GestureRoot}\*"; Excludes: "{#GestureExcludes}"; DestDir: "{app}\Gesture"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\..\LICENSE"; DestDir: "{app}"; DestName: "Source-License.txt"; Flags: ignoreversion
Source: "{#GuideFile}"; DestDir: "{app}"; DestName: "操作指南.txt"; Flags: ignoreversion
Source: "Model-Notice.txt"; DestDir: "{app}\Gesture\ThirdParty"; Flags: ignoreversion
Source: "{#LicenseInputs}\flatbuffers-LICENSE.txt"; DestDir: "{app}\Gesture\ThirdParty\flatbuffers"; Flags: ignoreversion
Source: "{#EngineNotices}"; DestDir: "{app}\ThirdParty"; DestName: "Tuanjie-Notices.txt"; Flags: ignoreversion
#if Len(BuildRecord) > 0
Source: "{#BuildRecord}"; DestDir: "{app}"; DestName: "Build.txt"; Flags: ignoreversion
#endif

#if Milestone != "M0"
Source: "{#LicenseInputs}\opencv-ffmpeg\*.tar.xz"; DestDir: "{app}\ThirdParty\OpenCV-FFmpeg\sources"; Flags: ignoreversion recursesubdirs
Source: "Dependency-Sources.txt"; DestDir: "{app}\ThirdParty"; Flags: ignoreversion
Source: "{#LicenseInputs}\PortAudio-LICENSE.txt"; DestDir: "{app}\Gesture\ThirdParty"; Flags: ignoreversion
#endif

#if Milestone == "M3"
Source: "Interior-Asset-Credits.txt"; DestDir: "{app}\ThirdParty"; Flags: ignoreversion
#endif

[InstallDelete]
Type: files; Name: "{userprograms}\Hyperway 维途 M3\Hyperway 维途 M3.lnk"
Type: files; Name: "{userprograms}\Hyperway 维途 M3\操作指南.lnk"
Type: dirifempty; Name: "{userprograms}\Hyperway 维途 M3"
Type: files; Name: "{userdesktop}\Hyperway 维途 M3.lnk"

[Icons]
Name: "{group}\维途"; Filename: "{app}\Hyperway.exe"; WorkingDir: "{app}"
Name: "{group}\操作指南"; Filename: "{app}\操作指南.txt"
Name: "{userdesktop}\维途"; Filename: "{app}\Hyperway.exe"; WorkingDir: "{app}"

[Run]
Filename: "{app}\Hyperway.exe"; WorkingDir: "{app}"; Description: "启动维途"; Flags: nowait postinstall skipifsilent
