@echo off
chcp 65001 >nul
cd /d "%~dp0"
echo Ce programme arrete l'agent, retire son demarrage automatique et la signature qu'il a installee,
echo puis remet vos reglages Outlook d'origine : votre signature personnelle redevient celle par defaut de chaque compte
echo (vos autres signatures reviennent si le mode strict les avait masquees). Vos propres signatures ne sont jamais supprimees.
echo Il retire aussi la console installee sur ce PC (menu Demarrer, demarrage automatique) : vos donnees sont conservees.
pause
SignatureManagerAgent.exe --desinstaller
echo.
SignatureManager.exe --desinstaller-poste
echo.
echo Termine. Fermez puis rouvrez Outlook.
pause
