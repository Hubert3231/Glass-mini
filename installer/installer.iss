[Setup]
AppName=Glass Mini
AppVersion=1.0
DefaultDirName={localappdata}\Programs\GlassMini
PrivilegesRequired=lowest
OutputDir=..\out
OutputBaseFilename=GlassMini-Setup
[Files]
Source: "..\dist\GlassMini.exe"; DestDir: "{app}"
[Icons]
Name: "{userprograms}\Glass Mini"; Filename: "{app}\GlassMini.exe"
Name: "{userdesktop}\Glass Mini"; Filename: "{app}\GlassMini.exe"
