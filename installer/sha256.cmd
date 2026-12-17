@echo off
rem Writes dist\SHA256SUMS.txt for every installer in dist\ (run it after ISCC installer\ProInput.iss).
rem Publish this file next to the installer so users can check what they downloaded: certutil -hashfile ProInput-Setup-x.y.z.exe SHA256
setlocal
cd /d "%~dp0\.."
if not exist dist\ProInput-Setup-*.exe (echo Aucun installateur dans dist\ / no installer in dist\ & exit /b 1)
powershell -NoProfile -Command "Get-ChildItem dist\ProInput-Setup-*.exe | ForEach-Object { (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLower() + ' *' + $_.Name } | Set-Content -Encoding ascii dist\SHA256SUMS.txt"
type dist\SHA256SUMS.txt
