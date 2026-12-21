@echo off
rem Checks the source, then builds the app in place (Release). The root DanbooruTagGen.exe opens this build, so nothing else is needed afterwards.
rem The check opens the main screens off-screen with made-up large data in a temporary folder. If something is slow or broken, the current build is left as it is.
rem The output folder stays where it is: the MCP server keeps data in sync under src\DanbooruTagGen.App\bin.
setlocal
cd /d "%~dp0"
powershell.exe -NoLogo -NoProfile -Command "$out = Join-Path $PWD 'src\DanbooruTagGen.App\bin\Release\'; if (Get-Process DanbooruTagGen.App -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($out, [StringComparison]::OrdinalIgnoreCase) }) { exit 1 }"
if errorlevel 1 (
  echo BUILD FAILED: DanbooruTagGen is open. Close it and run Build.cmd again. 1>&2
  exit /b 1
)
echo Checking the screens with made-up data (about a minute)...
dotnet build tests\DanbooruTagGen.ScreenCheck -c Check -p:Optimize=true -nologo -v quiet
if errorlevel 1 (
  echo BUILD FAILED. See the errors above. The app still opens the previous build. 1>&2
  exit /b 1
)
tests\DanbooruTagGen.ScreenCheck\bin\Check\DanbooruTagGen.ScreenCheck.exe .
if errorlevel 1 (
  echo BUILD FAILED: the screen check found a problem. See the list above. The app still opens the previous build. 1>&2
  exit /b 1
)
dotnet build DanbooruTagGen.slnx -c Release -nologo -v minimal
if errorlevel 1 (
  echo BUILD FAILED. See the errors above. 1>&2
  exit /b 1
)
echo Ready: DanbooruTagGen.exe now opens this build.
exit /b 0
