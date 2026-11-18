@echo off
chcp 65001 >nul
cd /d "%~dp0"
echo Diagnostic de l'agent Signature Manager...
SignatureManagerAgent.exe --diagnostic > diagnostic-agent.txt 2>&1
type diagnostic-agent.txt
echo.
echo Le fichier diagnostic-agent.txt a ete cree dans ce dossier : envoyez-le si besoin.
pause
