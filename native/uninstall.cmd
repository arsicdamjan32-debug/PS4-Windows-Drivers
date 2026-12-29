@echo off
setlocal DisableDelayedExpansion
rem Double-click: removes ps4gpu (asks for administrator rights).
set "LiverpoolUninstallScript=%~dp0uninstall.ps1"
powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "$ErrorActionPreference='Stop'; try { if ([Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { & $env:LiverpoolUninstallScript; exit $LASTEXITCODE }; $child=Start-Process -FilePath (Join-Path $PSHOME 'powershell.exe') -Verb RunAs -ArgumentList ('-NoProfile -ExecutionPolicy Bypass -File \"{0}\"' -f $env:LiverpoolUninstallScript) -Wait -PassThru; exit $child.ExitCode } catch { Write-Host ('FAILED: ' + $_); exit 1 }"
set "LiverpoolUninstallResult=%ERRORLEVEL%"
if /I not "%~1"=="--no-pause" pause
exit /b %LiverpoolUninstallResult%
