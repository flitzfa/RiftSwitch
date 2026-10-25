@echo off
rem Compila Rift Switch con el compilador de .NET Framework que ya trae Windows.
cd /d "%~dp0"
tasklist /FI "IMAGENAME eq RiftSwitch.exe" 2>nul | find /I "RiftSwitch.exe" >nul && (
  echo Cerra Rift Switch antes de compilar ^(tambien desde la bandeja^).
  pause
  exit /b 1
)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0src\build.ps1"
if errorlevel 1 (
  echo.
  echo Fallo la compilacion. Revisa el mensaje de arriba.
) else (
  echo.
  echo Listo: RiftSwitch.exe actualizado.
)
pause
