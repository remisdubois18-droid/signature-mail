@echo off
chcp 65001 >nul
cd /d "%~dp0"
rem Ouvre la fenetre Mes coordonnees : la personne complete ou corrige les informations de sa signature.
rem Une fois l'agent installe, le menu Demarrer propose aussi Mes coordonnees (signature).
start "" SignatureManagerAgent.exe --mes-coordonnees
