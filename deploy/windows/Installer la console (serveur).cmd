@echo off
chcp 65001 >nul
cd /d "%~dp0"
rem Installe la console partagee Signature Manager comme service Windows (serveur ou PC toujours allume).
net session >nul 2>&1
if errorlevel 1 (
  echo Cette installation demande les droits dadministrateur.
  echo Faites un clic droit sur ce fichier, puis "Executer en tant quadministrateur".
  echo.
  pause
  exit /b 5
)
echo Installation de la console partagee Signature Manager (service Windows, HTTPS, port 5443 par defaut).
echo.
SignatureManager.exe --installer-service %*
echo.
echo Notez ladresse, lempreinte et le code du premier compte affiches ci-dessus.
pause
