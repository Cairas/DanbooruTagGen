@echo off
rem Publishes the MCP server outside the repository so a running server never blocks app builds.
setlocal
set "DEST=%DTG_MCP_HOME%"
if not defined DEST set "DEST=%APPDATA%\DanbooruTagGen\mcp"
for /f %%i in ('powershell -NoProfile -Command "Get-Date -Format yyyyMMdd-HHmmss"') do set "VER=%%i"
if not defined VER exit /b 1
dotnet publish "%~dp0DanbooruTagGen.Mcp.csproj" -c Release -nologo -v q -o "%DEST%\bin\%VER%"
if errorlevel 1 (
  echo Publish failed. The previous version stays active. 1>&2
  exit /b 1
)
"%DEST%\bin\%VER%\DanbooruTagGen.Mcp.exe" --finish-install "%~dp0.." %VER%
if errorlevel 1 (
  echo Install failed. The previous version stays active. 1>&2
  exit /b 1
)
echo Installed %VER%
