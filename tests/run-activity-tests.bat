@echo off
REM Checks the rules behind the Activity page. Needs bin\ADDoctor.exe (run build.bat first), no domain.
setlocal
cd /d "%~dp0.."
set "FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
"%FW%\csc.exe" /nologo /codepage:65001 /out:bin\ActivityTests.exe /r:bin\ADDoctor.exe tests\ActivityTests.cs || exit /b 1
bin\ActivityTests.exe %*
