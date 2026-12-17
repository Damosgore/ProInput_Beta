@echo off
setlocal
cd /d "%~dp0"
echo === ProInput : build ===
dotnet --version || (echo .NET 10 SDK introuvable / not found: https://dotnet.microsoft.com/download/dotnet/10.0 & pause & exit /b 1)
echo --- Tests ---
dotnet run --project tests\RLInputLab.Tests -c Release || (echo TESTS FAILED & pause & exit /b 1)
echo --- Publish ---
dotnet publish src\RLInputLab.App\RLInputLab.App.csproj -c Release -r win-x64 --self-contained true -o dist\ProInput > build.log 2>&1
type build.log | findstr /i /c:"error" /c:"Build succeeded" /c:"warning"
if errorlevel 1 (echo.) 
if not exist dist\ProInput\ProInput.exe (echo BUILD FAILED - envoyez build.log / send build.log & pause & exit /b 1)
echo.
echo OK : dist\ProInput\ProInput.exe
echo Pour creer un installateur et ses sommes SHA-256 / installer and SHA-256 sums: ISCC installer\ProInput.iss  puis / then  installer\sha256.cmd
pause
