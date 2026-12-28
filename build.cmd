@echo off
setlocal EnableExtensions DisableDelayedExpansion
cd /d "%~dp0"
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo Microsoft .NET Framework 4.8 is required.
    exit /b 1
)
if not exist bin mkdir bin
set "ICON="
if exist web\app.ico set "ICON=/win32icon:web\app.ico"
"%CSC%" /nologo /target:winexe /platform:anycpu /unsafe+ /optimize+ /codepage:65001 /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.FileSystem.dll %ICON% /out:bin\ClipStudio.exe app\*.cs
exit /b %errorlevel%
