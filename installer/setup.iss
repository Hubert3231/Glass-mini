[Setup]
AppName=Glass Mini
AppVersion=1.0.0
DefaultDirName={autopf}\Glass Mini
DefaultGroupName=Glass Mini
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
OutputDir=..\dist
OutputBaseFilename=GlassMini-Setup
Compression=lzma2
[Files]
Source: "..\out\*"; DestDir: "{app}"; Flags: recursesubdirs
[Icons]
Name: "{group}\Glass Mini"; Filename: "{app}\GlassMini.exe"
Name: "{autodesktop}\Glass Mini"; Filename: "{app}\GlassMini.exe"
[Run]
Filename: "{app}\GlassMini.exe"; Description: "Uruchom Glass Mini"; Flags: postinstall nowait
