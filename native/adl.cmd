@echo off
setlocal
cd /d "%~dp0..\build"
if "%~1"=="x64" (set "name=atiadlxx") else if "%~1"=="x86" (set "name=atiadlxy") else (exit /b 2)
call "%ProgramFiles(x86)%\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvarsall.bat" %1 || exit /b 1
if not exist adl-%1 mkdir adl-%1
cd adl-%1
set src=..\base\driver\umd\adl
set cc=cl /nologo /MT /std:c++17 /O2 /W4 /EHsc /DNDEBUG /FIwinternl.h
set dll=%src%\adl-main.cpp %src%\adl-discover.cpp /LD
set libs=gdi32.lib user32.lib setupapi.lib advapi32.lib
%cc% %dll% /Fe:%name%.dll /link /DEF:%src%\atiadl.def %libs% || exit /b 1
%cc% %dll% /DBC250_ADL_TEST_HOOKS /Fe:atiadl-test.dll /link /DEF:%src%\tests\atiadl-test.def %libs% || exit /b 1
%cc% %src%\tests\adl-unit-test.cpp || exit /b 1
%cc% %src%\tests\adl-legacy-client.cpp /LD /Fe:adl-legacy-client.dll /link /BASE:0x5A000000 /DYNAMICBASE:NO || exit /b 1
%cc% %src%\tests\adl-legacy-client.cpp /DADL_CLIENT_VARIANT_B /LD /Fe:adl-legacy-client-b.dll /link /BASE:0x5A000000 /DYNAMICBASE:NO || exit /b 1
adl-unit-test.exe "%cd%\atiadl-test.dll" unit || exit /b 1
adl-unit-test.exe "%cd%\atiadl-test.dll" discover || exit /b 1
if not exist ..\..\experimental\ADL mkdir ..\..\experimental\ADL
copy /y %name%.dll ..\..\experimental\ADL\ >nul
copy /y ..\..\native\adl.patch ..\..\experimental\ADL\ >nul
