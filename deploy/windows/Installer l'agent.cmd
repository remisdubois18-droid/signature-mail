@echo off
chcp 65001 >nul
cd /d "%~dp0"
echo Installation de l'agent Signature Manager pour votre session Windows (aucun droit administrateur necessaire).
echo Il demarrera tout seul a chaque ouverture de session, sans fenetre.
echo.
SignatureManagerAgent.exe --installer %*
echo.
pause
