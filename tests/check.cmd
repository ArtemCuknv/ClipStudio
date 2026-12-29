@echo off
setlocal EnableExtensions DisableDelayedExpansion
cd /d "%~dp0.."
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
set "OUT=.work\check-local\bin"
if not exist "%OUT%" mkdir "%OUT%"
"%CSC%" /nologo /target:exe /main:ClipStudio.Verify /platform:anycpu /unsafe+ /codepage:65001 /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.FileSystem.dll /out:"%OUT%\Verify.exe" app\*.cs tests\*.cs
if errorlevel 1 exit /b 1
set "INPUT=%CD%\web\media"
if "%~1"=="--rings-check" set "INPUT=--rings-check"
if "%~1"=="--solo-check" set "INPUT=--solo-check"
"%OUT%\Verify.exe" "%INPUT%"
exit /b %errorlevel%
