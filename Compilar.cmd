@echo off
setlocal
cd /d "%~dp0"
set "FRAMEWORK=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%FRAMEWORK%\csc.exe" set "FRAMEWORK=%WINDIR%\Microsoft.NET\Framework\v4.0.30319"
"%FRAMEWORK%\csc.exe" /nologo /target:winexe /platform:anycpu /codepage:65001 /optimize+ /win32manifest:WindowsEmDia.manifest /win32icon:WindowsEmDia.ico /out:WindowsEmDia.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Net.Http.dll Core.cs Design.cs Tweaks.cs Network.cs App.cs Experience.cs Pages.cs Internet.cs
exit /b %errorlevel%
