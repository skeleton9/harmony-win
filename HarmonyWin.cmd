@echo off
setlocal
cd /d "%~dp0"
set "DOTNET_ROOT=%~dp0.sdk"
set "DOTNET_CLI_HOME=%~dp0.build"
set "DOTNET_CLI_TELEMETRY_OPTOUT=1"
if not exist "%DOTNET_ROOT%\dotnet.exe" (
    echo Run setup.ps1 before starting the CLI.
    exit /b 1
)
"%DOTNET_ROOT%\dotnet.exe" build HarmonyWin.csproj -c Release -p:RestoreConfigFile="%~dp0Desktop\NuGet.Config" -p:UseSharedCompilation=false --nologo
if errorlevel 1 exit /b 1
"%DOTNET_ROOT%\dotnet.exe" "bin\Release\net10.0\HarmonyWin.dll" %*
if not "%~1"=="--test" pause
