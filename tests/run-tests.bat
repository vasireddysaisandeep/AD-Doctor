@echo off
REM Builds and runs the Microsoft 365 checks against an invented tenant. No network, tenant or Visual Studio needed.
setlocal
cd /d "%~dp0.."
set "FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
if not exist bin mkdir bin
"%FW%\csc.exe" /nologo /codepage:65001 /out:bin\CloudTests.exe /r:System.Web.Extensions.dll src\Cloud\*.cs src\Audit\AuditModel.cs tests\CloudTests.cs tests\BigSite.cs || exit /b 1
bin\CloudTests.exe
