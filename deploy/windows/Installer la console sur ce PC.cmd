@echo off
chcp 65001 >nul
cd /d "%~dp0"
echo Installation de la console Signature Manager sur ce PC, pour votre session Windows (aucun droit administrateur necessaire).
echo Elle tourne en arriere-plan, sans fenetre, et demarre toute seule a chaque ouverture de session.
echo Menu Demarrer : "Signature Manager (console)". Vos donnees (signatures, regles, personnes) sont conservees.
echo.
SignatureManager.exe --installer-poste %*
if errorlevel 1 (
  echo.
  echo Un probleme est survenu : lisez le message ci-dessus.
  pause
  exit /b 1
)
echo.
echo C'est fait. Cette fenetre se ferme toute seule : la fermer n'arrete rien, la console continue en arriere-plan.
echo Etape suivante : double-cliquez sur "Installer l'agent" (meme dossier).
timeout /t 15 >nul
