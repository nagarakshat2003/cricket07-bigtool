@echo off
rem Builds BigTool.exe and test-output\BigToolTests.exe with the .NET Framework 4.8 compiler (C# 5).
setlocal
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" (
  echo ERROR: compiler not found: %CSC% 1>&2
  exit /b 1
)
if not exist test-output mkdir test-output
"%CSC%" /nologo /optimize /out:BigTool.exe src\*.cs
if errorlevel 1 exit /b 1
"%CSC%" /nologo /out:test-output\BigToolTests.exe /main:BigTool.Tests.TestRunner src\*.cs tests\*.cs
if errorlevel 1 exit /b 1
echo build ok
exit /b 0
