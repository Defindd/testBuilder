@echo off
setlocal

set "ROOT=%~dp0"
set "TEMP=%ROOT%data\temp"
set "TMP=%ROOT%data\temp"
set "DOTNET_BUNDLE_EXTRACT_BASE_DIR=%ROOT%data\bundle"

if not exist "%TEMP%" mkdir "%TEMP%"
if not exist "%DOTNET_BUNDLE_EXTRACT_BASE_DIR%" mkdir "%DOTNET_BUNDLE_EXTRACT_BASE_DIR%"

pushd "%ROOT%"
if exist "%ROOT%TestBuilder.exe" (
  start "" "%ROOT%TestBuilder.exe"
) else (
  start "" "%ROOT%app\TestBuilder.UI.exe"
)
popd

endlocal
