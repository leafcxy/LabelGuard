@echo off
setlocal
cd /d "%~dp0.."
set "WPF=%ProgramFiles(x86)%\Reference Assemblies\Microsoft\Framework\v3.0"
if not exist "%WPF%\PresentationCore.dll" set "WPF=%ProgramFiles%\Reference Assemblies\Microsoft\Framework\v3.0"
call Tests\run.cmd || exit /b 1
set "BUILD=%WINDIR%\Microsoft.NET\Framework64\v3.5\MSBuild.exe"
if not exist "%BUILD%" set "BUILD=%WINDIR%\Microsoft.NET\Framework\v3.5\MSBuild.exe"
"%BUILD%" LabelGuard.csproj /tv:3.5 /nologo /v:minimal /t:Rebuild /p:Configuration=Release || exit /b 1
set "UI=bin\Tests\Standalone"
if not exist "%UI%" mkdir "%UI%"
if exist "%UI%\zxing.dll" exit /b 1
copy /y bin\Release\LabelGuard.exe "%UI%\" >nul || exit /b 1
"%WINDIR%\Microsoft.NET\Framework\v3.5\csc.exe" /nologo /out:%UI%\UiChecks.exe /r:%UI%\LabelGuard.exe /r:"%WPF%\WindowsBase.dll" /r:"%WPF%\PresentationCore.dll" /r:"%WPF%\PresentationFramework.dll" Tests\UiChecks.cs || exit /b 1
%UI%\UiChecks.exe %*
exit /b %errorlevel%
