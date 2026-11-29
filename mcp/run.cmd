@echo off
setlocal
set "HERE=%~dp0"
set "VER="
if exist "%HERE%current.txt" set /p VER=<"%HERE%current.txt"
if not defined VER goto :missing
if not exist "%HERE%bin\%VER%\DanbooruTagGen.Mcp.exe" goto :missing
"%HERE%bin\%VER%\DanbooruTagGen.Mcp.exe" %*
exit /b %ERRORLEVEL%
:missing
echo DanbooruTagGen MCP is not installed. Run mcp\install.cmd in the repository. 1>&2
exit /b 1
