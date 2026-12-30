@echo off
REM ---------------------------------------------------------------
REM  Builds ADDoctor.exe (WPF) with the C# compiler that ships
REM  with Windows (.NET Framework 4.x). No Visual Studio needed.
REM ---------------------------------------------------------------
setlocal
cd /d "%~dp0"

set "FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%FW%\csc.exe" set "FW=%WINDIR%\Microsoft.NET\Framework\v4.0.30319"
if not exist "%FW%\csc.exe" (
    echo [ERROR] .NET Framework 4.x C# compiler not found.
    pause
    exit /b 1
)

if not exist bin mkdir bin

"%FW%\csc.exe" /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 /nowarn:1668 ^
  /out:bin\ADDoctor.exe /win32icon:assets\ADDoctor.ico ^
  /lib:"%FW%" /lib:"%FW%\WPF" ^
  /r:System.dll /r:System.Core.dll /r:System.Xml.dll /r:System.Xml.Linq.dll /r:System.Xaml.dll ^
  /r:System.DirectoryServices.dll /r:System.Management.dll /r:Microsoft.CSharp.dll /r:System.Web.Extensions.dll ^
  /r:WindowsBase.dll /r:PresentationCore.dll /r:PresentationFramework.dll ^
  /recurse:src\*.cs

if errorlevel 1 (
    echo.
    echo [BUILD FAILED] See errors above.
    pause
    exit /b 1
)

echo.
echo [OK] Built %CD%\bin\ADDoctor.exe
echo      Copy that single file anywhere and run it.
echo      Options:  /readonly  (helpdesk mode)   /light  /dark  (theme)
pause
