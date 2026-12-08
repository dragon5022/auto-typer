@echo off
rem Change directory BEFORE enabling delayed expansion: with it on, a '!' in the script's
rem own path would be eaten and the cd would silently land somewhere else.
setlocal EnableExtensions
cd /d "%~dp0"
if errorlevel 1 (
    echo ERROR: cannot change to the script folder: %~dp0
    exit /b 1
)
setlocal EnableDelayedExpansion

rem ---- locate the in-box C# compiler (.NET Framework 4.x) ----
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo ERROR: csc.exe from .NET Framework 4.x was not found.
    exit /b 1
)
echo Using compiler: %CSC%

set "REFS=/r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll"

rem ---- the app ----
echo.
echo [1/3] Building AutoTyper.exe
"%CSC%" /nologo /target:winexe /optimize+ /codepage:65001 /utf8output /win32manifest:app.manifest %REFS% /out:AutoTyper.exe src\*.cs
if errorlevel 1 goto :failed

rem ---- the test harness: every source file except Program.cs, plus tests\TestHarness.cs ----
set "TESTSRC="
for %%F in (src\*.cs) do (
    if /I not "%%~nxF"=="Program.cs" set "TESTSRC=!TESTSRC! "%%F""
)
if not exist "tests\bin" mkdir "tests\bin"
if errorlevel 1 goto :failed

echo.
echo [2/3] Building tests\bin\AutoTyperTests_x64.exe
"%CSC%" /nologo /target:exe /platform:x64 /optimize+ /codepage:65001 /utf8output %REFS% /out:tests\bin\AutoTyperTests_x64.exe !TESTSRC! tests\TestHarness.cs
if errorlevel 1 goto :failed

echo.
echo [3/3] Building tests\bin\AutoTyperTests_x86.exe
"%CSC%" /nologo /target:exe /platform:x86 /optimize+ /codepage:65001 /utf8output %REFS% /out:tests\bin\AutoTyperTests_x86.exe !TESTSRC! tests\TestHarness.cs
if errorlevel 1 goto :failed

echo.
echo BUILD SUCCEEDED: AutoTyper.exe, tests\bin\AutoTyperTests_x64.exe, tests\bin\AutoTyperTests_x86.exe
exit /b 0

:failed
echo.
echo BUILD FAILED - see the errors above.
exit /b 1
