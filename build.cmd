@echo off
rem Builds TrackpadZones.exe with the C# compiler that is part of Windows. Nothing to install.
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /warn:4 /optimize+ /target:winexe /platform:x64 /win32icon:app.ico /out:TrackpadZones.exe /r:System.Management.dll /r:Microsoft.CSharp.dll /r:"%WINDIR%\System32\WinMetadata\Windows.Media.winmd" /r:"%WINDIR%\System32\WinMetadata\Windows.Foundation.winmd" /r:System.Runtime.dll /r:System.Runtime.InteropServices.WindowsRuntime.dll src\*.cs
if errorlevel 1 (echo Build failed. If Trackpad Zones is running, exit it first. & exit /b 1)
echo Built TrackpadZones.exe
