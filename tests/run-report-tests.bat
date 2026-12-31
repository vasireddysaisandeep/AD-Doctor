@echo off
REM Checks the Reports page and the PDF, HTML and CSV export with made-up data. Run build.bat first; needs no domain.
setlocal
cd /d "%~dp0.."
set "FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
"%FW%\csc.exe" /nologo /codepage:65001 /out:bin\ReportTests.exe /lib:"%FW%\WPF" /r:WindowsBase.dll /r:PresentationCore.dll /r:PresentationFramework.dll /r:System.Xaml.dll /r:bin\ADDoctor.exe /r:System.DirectoryServices.dll /r:System.Core.dll tests\ReportTests.cs || exit /b 1
bin\ReportTests.exe || exit /b 1
"%FW%\csc.exe" /nologo /codepage:65001 /out:bin\ReportsPageTest.exe /lib:"%FW%\WPF" /r:bin\ADDoctor.exe /r:System.Xaml.dll /r:WindowsBase.dll /r:PresentationCore.dll /r:PresentationFramework.dll tests\ReportsPageTest.cs || exit /b 1
bin\ReportsPageTest.exe
