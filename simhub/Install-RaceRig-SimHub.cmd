@echo off
setlocal
cd /d "%~dp0"

set "RIG_SIMHUB=%ProgramFiles(x86)%\SimHub"
if not exist "%RIG_SIMHUB%\SimHub.Plugins.dll" set "RIG_SIMHUB=%ProgramFiles%\SimHub"
if not exist "%RIG_SIMHUB%\SimHub.Plugins.dll" (
    set /p "RIG_SIMHUB=Angiv mappen hvor SimHub er installeret: "
)
if not exist "%RIG_SIMHUB%\SimHub.Plugins.dll" goto MissingSimHub
tasklist /FI "IMAGENAME eq SimHubWPF.exe" | find /I "SimHubWPF.exe" >nul
if not errorlevel 1 goto Running

set "RIG_FRAMEWORK=%WINDIR%\Microsoft.NET\Framework\v4.0.30319"
if not exist "%RIG_FRAMEWORK%\csc.exe" goto MissingCompiler

set "RIG_BUILD=%TEMP%\RaceRig.Intro.%RANDOM%.%RANDOM%"
mkdir "%RIG_BUILD%" || goto Failed
"%RIG_FRAMEWORK%\csc.exe" /nologo /codepage:65001 /target:library /optimize+ /out:"%RIG_BUILD%\RaceRig.Intro.dll" ^
 /lib:"%RIG_FRAMEWORK%\WPF" /reference:WindowsBase.dll /reference:PresentationCore.dll /reference:PresentationFramework.dll /reference:System.Xaml.dll ^
 /reference:"%RIG_SIMHUB%\SimHub.Plugins.dll" /reference:"%RIG_SIMHUB%\SimHub.Logging.dll" /reference:"%RIG_SIMHUB%\log4net.dll" /reference:"%RIG_SIMHUB%\GameReaderCommon.dll" ^
 /reference:System.Management.dll /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll ^
 RaceRigIntro.cs IntroMenu.cs IntroAudio.cs LiveTelemetry.cs UpdateCheck.cs IntroPack.cs FirmwareFlash.cs
if errorlevel 1 goto Failed

set "RIG_DATA=%RIG_SIMHUB%\RaceRig.Intro"
if not exist "%RIG_DATA%" mkdir "%RIG_DATA%"
if not exist "%RIG_DATA%\RaceRig.conf" (
    copy /Y "RaceRig.conf" "%RIG_DATA%\RaceRig.conf" >nul || goto Failed
)
copy /Y "%RIG_BUILD%\RaceRig.Intro.dll" "%RIG_SIMHUB%\RaceRig.Intro.dll" >nul || goto Failed
echo RaceRig Intro installeret. Start SimHub, og aktiver RaceRig Intro.
pause
exit /b 0

:MissingSimHub
echo SimHub blev ikke fundet.
goto Stop
:Running
echo Luk SimHub helt, og start denne fil igen.
goto Stop
:MissingCompiler
echo Windows-kompileren til .NET Framework blev ikke fundet.
goto Stop
:Failed
echo Installationen fejlede. Se fejlen ovenfor. Brug Koer som administrator ved adgangsfejl.
:Stop
pause
exit /b 1
