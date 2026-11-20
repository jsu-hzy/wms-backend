@echo off
REM Short entry point for the E2E restart flow. Do not inline the long command again.
REM Usage: tools\restart-and-e2e.cmd [-Filter "case-name"]
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0restart-and-e2e.ps1" %*
