@echo off
chcp 65001 >nul
cd /d "%~dp0"
echo Ce programme retire la signature installee par l'agent et remet vos reglages Outlook d'origine.
echo Fermez d'abord la fenetre de l'agent si elle est ouverte.
pause
SignatureManagerAgent.exe --desinstaller
echo.
echo Termine. Fermez puis rouvrez Outlook.
pause
