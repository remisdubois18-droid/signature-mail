@echo off
chcp 65001 >nul
cd /d "%~dp0"
echo Installation de l'agent Signature Manager pour votre session Windows (aucun droit administrateur necessaire).
echo Il tourne en arriere-plan, sans fenetre (icone a cote de l'horloge), et demarre tout seul a chaque ouverture de session.
echo.
SignatureManagerAgent.exe --installer %*
if errorlevel 1 (
  echo.
  echo Un probleme est survenu : lisez le message ci-dessus.
  pause
  exit /b 1
)
echo.
echo C'est fait. Cette fenetre se ferme toute seule : la fermer n'arrete rien, l'agent continue en arriere-plan.
timeout /t 15 >nul
