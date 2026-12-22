@echo off
setlocal
cd /d "%~dp0"
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo Install .NET Framework 4.8 on x64 Windows to build.
    exit /b 1
)
if not exist build mkdir build
set "FLAGS=/nologo /platform:x64 /codepage:65001 /optimize+ /r:System.Core.dll /r:System.Runtime.Serialization.dll /r:System.Xml.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:Microsoft.CSharp.dll"
"%CSC%" %FLAGS% /target:winexe /win32manifest:src\app.manifest /win32icon:src\LeiRoute.ico /out:build\LeiRoute.exe src\*.cs
if errorlevel 1 exit /b 1
"%CSC%" %FLAGS% /target:exe /main:LeiRoute.TestProgram /out:build\Tests.exe src\*.cs tests\*.cs
if errorlevel 1 exit /b 1
build\Tests.exe
if errorlevel 1 exit /b 1
echo Built build\LeiRoute.exe
