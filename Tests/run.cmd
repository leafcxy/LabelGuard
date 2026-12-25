@echo off
setlocal
cd /d "%~dp0.."
set "WPF=%ProgramFiles(x86)%\Reference Assemblies\Microsoft\Framework\v3.0"
if not exist "%WPF%\PresentationCore.dll" set "WPF=%ProgramFiles%\Reference Assemblies\Microsoft\Framework\v3.0"
if not exist bin\Tests mkdir bin\Tests
copy /y lib\net35\zxing.dll bin\Tests\ >nul || exit /b 1
"%WINDIR%\Microsoft.NET\Framework\v3.5\csc.exe" /nologo /langversion:default /codepage:65001 /out:bin\Tests\Checks.exe /r:lib\net35\zxing.dll /r:System.Drawing.dll /r:"%WPF%\WindowsBase.dll" /r:"%WPF%\PresentationCore.dll" Tests\Checks.cs BarcodeText.cs ImageReader.cs CodeLocator.cs PhotoRegions.cs MatrixRegion.cs QrPerspective.cs ScreenQr.cs || exit /b 1
bin\Tests\Checks.exe %*
exit /b %errorlevel%
