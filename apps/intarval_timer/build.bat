@echo off
setlocal
cd /d "%~dp0"
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
"%FW%\csc.exe" /nologo /codepage:65001 /target:winexe /optimize+ /out:IntervalTimer.exe ^
  /lib:"%FW%\WPF" /win32icon:src\app.ico ^
  /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
  /r:PresentationCore.dll /r:WindowsBase.dll ^
  src\*.cs
if errorlevel 1 (
  echo.
  echo *** BUILD FAILED ***
  pause
  exit /b 1
)
echo Build OK: IntervalTimer.exe
