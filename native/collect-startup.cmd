@echo off
setlocal
set "LiverpoolReport=%TEMP%\Liverpool-startup-%RANDOM%-%RANDOM%.txt"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0collect-startup.ps1" -OutputFile "%LiverpoolReport%"
set "LiverpoolResult=%ERRORLEVEL%"
if not "%LiverpoolResult%"=="0" goto failed
echo.
echo Report saved to "%LiverpoolReport%"
echo Copy that file when reporting the failed console startup.
goto finish
:failed
echo.
echo Collection failed. Keep the error above. No driver changes were requested.
:finish
if /I not "%~1"=="--no-pause" pause
exit /b %LiverpoolResult%
