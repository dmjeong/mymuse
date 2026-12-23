@echo off
setlocal EnableExtensions DisableDelayedExpansion
chcp 65001 >nul
pushd "%~dp0" || exit /b 1
set "DOTNET_CLI_TELEMETRY_OPTOUT=1"
set "DOTNET_NOLOGO=1"
rem Use the SDK selected by dotnet. The target framework stays net10.0-windows.
set "SDK_HOME="
for %%D in (dotnet.exe) do call :probe "%%~$PATH:D"
if defined DOTNET_ROOT_X64 call :probe "%DOTNET_ROOT_X64%\dotnet.exe"
call :probe "%ProgramFiles%\dotnet\dotnet.exe"
call :probe "%CD%\.sdk\dotnet.exe"
if defined SDK_HOME goto build

rem Only the optional download is pinned to a known archive and checksum.
set "DOWNLOAD_VERSION=10.0.405"
set "MYMUSE_SDK=%LOCALAPPDATA%\MyMuse\tools\dotnet-%DOWNLOAD_VERSION%-x64"
if exist "%MYMUSE_SDK%\ready" call :probe "%MYMUSE_SDK%\dotnet.exe"
if defined SDK_HOME goto build

echo .NET 10 이상 SDK를 찾지 못했습니다.
echo Microsoft에서 Windows x64용 SDK를 한 번 받습니다. 약 304 MB입니다.
echo 저장 폴더 "%MYMUSE_SDK%"
echo 시스템 설정은 바꾸지 않습니다.
if defined CI goto failed
"%SystemRoot%\System32\choice.exe" /C YN /M "SDK를 다운로드하고 실행할까요?"
if errorlevel 2 goto cancelled
if not errorlevel 1 goto cancelled

rem Pinned Microsoft release metadata, win-x64 ZIP. Verify before extracting.
set "SDK_URL=https://builds.dotnet.microsoft.com/dotnet/Sdk/%DOWNLOAD_VERSION%/dotnet-sdk-%DOWNLOAD_VERSION%-win-x64.zip"
set "SDK_SHA512=0F6F74B00A3A610520F722AE54EF00FDD5039DF797EAE23F42ED705A0D7D156759CA4AEDBF888F5039D60D75E9A547E330E03E3F73A567A06C519FB09237C282"
echo SDK를 내려받아 검증하는 중입니다. 잠시 기다려 주세요.
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -NonInteractive -Command ^
  "$ErrorActionPreference='Stop'; $ProgressPreference='SilentlyContinue'; $file=[IO.Path]::GetTempFileName(); try {" ^
  "[Net.ServicePointManager]::SecurityProtocol=[Net.SecurityProtocolType]::Tls12; Invoke-WebRequest -UseBasicParsing -Uri $env:SDK_URL -OutFile $file;" ^
  "$sha=[Security.Cryptography.SHA512]::Create(); $stream=[IO.File]::OpenRead($file);" ^
  "try { $hash=[BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-','') } finally { $stream.Dispose(); $sha.Dispose() };" ^
  "if ($hash -ne $env:SDK_SHA512) { throw 'SDK SHA-512 mismatch' };" ^
  "[void][IO.Directory]::CreateDirectory($env:MYMUSE_SDK); & ($env:SystemRoot+'\System32\tar.exe') -xf $file -C $env:MYMUSE_SDK; if ($LASTEXITCODE) { throw 'SDK extraction failed' }" ^
  "} finally { Remove-Item -LiteralPath $file -Force }"
if errorlevel 1 goto failed

call :probe "%MYMUSE_SDK%\dotnet.exe"
if not defined SDK_HOME goto failed
>"%MYMUSE_SDK%\ready" echo %DOWNLOAD_VERSION%

:build
set "DOTNET_ROOT=%SDK_HOME%"
set "DOTNET_ROOT_X64=%SDK_HOME%"
set "PATH=%SDK_HOME%;%PATH%"
echo 선택한 SDK
dotnet --version || goto failed
set "SELF_CONTAINED=false"
dotnet --list-runtimes | "%SystemRoot%\System32\findstr.exe" /B /L /C:"Microsoft.WindowsDesktop.App 10." >nul
if errorlevel 1 (
  echo .NET 10 데스크톱 런타임을 앱 폴더에 함께 빌드합니다.
  set "SELF_CONTAINED=true"
)
echo MyMuse에 필요한 패키지를 복원하고 빌드합니다.
dotnet restore MyMuse.csproj --locked-mode -p:SelfContained=%SELF_CONTAINED% || goto failed
dotnet build MyMuse.csproj -c Release --no-restore --nologo -p:SelfContained=%SELF_CONTAINED% || goto failed
set "APP=bin\Release\net10.0-windows10.0.19041.0\win-x64\MyMuse.exe"
if not exist "%APP%" goto failed
if /I "%~1"=="--verify-install" goto verify
start "" "%APP%" || goto failed
goto done

:verify
"%APP%" --verify-install || goto failed
echo PASS MyMuse offline startup
:done
popd
exit /b 0

:failed
echo MyMuse 실행에 실패했습니다. 위 오류와 인터넷 연결을 확인하세요.
echo .NET 10 SDK를 직접 설치할 수도 있습니다.
echo https://dotnet.microsoft.com/download/dotnet/10.0
if /I not "%~1"=="--verify-install" pause
:cancelled
popd
exit /b 1

:probe
if defined SDK_HOME exit /b 0
if "%~1"=="" exit /b 0
if not exist "%~1" exit /b 0
"%~1" --version 2>nul | "%SystemRoot%\System32\findstr.exe" /B /R /C:"[1-9][0-9][0-9]*\." >nul
if not errorlevel 1 set "SDK_HOME=%~dp1"
exit /b 0
