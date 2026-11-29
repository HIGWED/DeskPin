@echo off
setlocal
cd /d "%~dp0"
set "FW=C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
set "WINMD=C:\Program Files (x86)\Windows Kits\10\UnionMetadata\10.0.22621.0\Windows.winmd"
"%FW%\csc.exe" /nologo /target:winexe /codepage:65001 /optimize+ /out:DeskPin.exe /r:System.dll /r:System.Core.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll "/r:%FW%\System.Runtime.WindowsRuntime.dll" "/r:%FW%\System.Runtime.dll" "/r:%WINMD%" "/r:%FW%\System.Threading.Tasks.dll" "/r:%FW%\System.Runtime.InteropServices.WindowsRuntime.dll" "/r:%FW%\System.Runtime.InteropServices.dll" Desk.cs Overlay.cs Glyphs.cs Pin.cs Lang.cs CaptureModes.cs
exit /b %ERRORLEVEL%