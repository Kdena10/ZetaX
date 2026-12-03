@echo off
rem Builds without Visual Studio, using the compiler that ships with Windows (.NET Framework 4.x).
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
if not exist bin mkdir bin
"%CSC%" /nologo /optimize+ /platform:x64 /target:winexe /codepage:65001 ^
  /r:System.Windows.Forms.dll /r:System.Drawing.dll /win32icon:assets\zetax.ico ^
  /out:bin\ZetaX.exe src\*.cs
if errorlevel 1 (echo. & echo BUILD FAILED & pause & exit /b 1)
echo.
echo OK: bin\ZetaX.exe
pause
