@echo off
REM Draws the main pages from sample data into bin\preview (light and dark). Needs no domain. See tests\UiPreview.cs.
setlocal
cd /d "%~dp0.."
set "FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
if not exist bin mkdir bin
"%FW%\csc.exe" /nologo /target:exe /platform:anycpu /codepage:65001 /nowarn:1668 /out:bin\UiPreview.exe /main:ADDoctor.UiPreview ^
  /lib:"%FW%" /lib:"%FW%\WPF" /r:System.dll /r:System.Core.dll /r:System.Xml.dll /r:System.Xml.Linq.dll /r:System.Xaml.dll ^
  /r:System.DirectoryServices.dll /r:System.Management.dll /r:System.Web.Extensions.dll /r:Microsoft.CSharp.dll ^
  /r:WindowsBase.dll /r:PresentationCore.dll /r:PresentationFramework.dll /recurse:src\*.cs tests\UiPreview.cs tests\BigSite.cs || exit /b 1
bin\UiPreview.exe bin\preview
