@echo off
cd /d "%~dp0.."
%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe @src\build.rsp
if errorlevel 1 (
  echo Build failed.
  exit /b 1
)
Vizor.exe --selftest
