@echo off
rem Builds and runs the automated checks in tests\Tests.cs.
setlocal
cd /d "%~dp0"
set "FW=C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
set "WINMD="
rem Use the newest installed Windows SDK, whatever its version number is.
for /d %%D in ("%ProgramFiles(x86)%\Windows Kits\10\UnionMetadata\10.*") do if exist "%%D\Windows.winmd" set "WINMD=%%D\Windows.winmd"
if not defined WINMD (echo Windows SDK not found: install the Windows 10/11 SDK for Windows.winmd. & exit /b 1)
"%FW%\csc.exe" /nologo /target:exe /codepage:65001 /optimize+ /out:tests\DeskPinTests.exe /main:DeskPinTests /r:System.dll /r:System.Core.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll "/r:%FW%\System.Runtime.WindowsRuntime.dll" "/r:%FW%\System.Runtime.dll" "/r:%WINMD%" "/r:%FW%\System.Threading.Tasks.dll" "/r:%FW%\System.Runtime.InteropServices.WindowsRuntime.dll" "/r:%FW%\System.Runtime.InteropServices.dll" AssemblyInfo.cs Desk.cs Overlay.cs Glyphs.cs Pin.cs Lang.cs CaptureModes.cs Feedback.cs Marks.cs Tables.cs Settings.cs Store.cs Stitch.cs Gif.cs Annotate.cs Editor.cs tests\Tests.cs
if errorlevel 1 exit /b 1
tests\DeskPinTests.exe
exit /b %ERRORLEVEL%