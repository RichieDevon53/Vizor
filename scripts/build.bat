@echo off
cd /d C:\jev-palette
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe @src\build.rsp
if errorlevel 1 (
  echo Build gagal.
  exit /b 1
)
JevPalette.exe --selftest
