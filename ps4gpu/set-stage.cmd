@echo off
setlocal DisableDelayedExpansion
rem set-stage N: sets the ps4gpu bring-up level (asks for administrator rights). See set-stage.ps1.
set "LiverpoolStageScript=%~dp0set-stage.ps1"
set "LiverpoolStage=%~1"
powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "$ErrorActionPreference='Stop'; if ($env:LiverpoolStage -notmatch '\A[0-8]\z') { Write-Host 'Usage: set-stage N with N from 0 to 8'; exit 1 }; try { if ([Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { & $env:LiverpoolStageScript -Stage ([int]$env:LiverpoolStage); exit $LASTEXITCODE }; $child=Start-Process -FilePath (Join-Path $PSHOME 'powershell.exe') -Verb RunAs -ArgumentList ('-NoProfile -ExecutionPolicy Bypass -File \"{0}\" -Stage {1}' -f $env:LiverpoolStageScript,[int]$env:LiverpoolStage) -Wait -PassThru; exit $child.ExitCode } catch { Write-Host ('FAILED: ' + $_); exit 1 }"
set "LiverpoolStageResult=%ERRORLEVEL%"
if /I not "%~2"=="--no-pause" pause
exit /b %LiverpoolStageResult%
