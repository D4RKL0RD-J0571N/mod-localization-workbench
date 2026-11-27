@echo off
setlocal
set "DOTNET_ROOT=C:\Program Files\dotnet"
start "" "%~dp0src\ModTranslator.Host.Desktop\bin\Release\net9.0-windows\ModTranslator.Host.Desktop.exe" %*
