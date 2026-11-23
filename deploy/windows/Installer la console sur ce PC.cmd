@echo off
chcp 65001 >nul
cd /d "%~dp0"
echo Installation de la console Signature Manager sur ce PC, pour votre session Windows (aucun droit administrateur necessaire).
echo Elle demarrera toute seule a chaque ouverture de session, sans fenetre noire,
echo et elle sera dans le menu Demarrer : "Signature Manager (console)".
echo Vos donnees (signatures, regles, personnes) sont conservees.
echo.
SignatureManager.exe --installer-poste %*
echo.
echo Etape suivante : double-cliquez sur "Installer l'agent" (meme dossier).
pause
