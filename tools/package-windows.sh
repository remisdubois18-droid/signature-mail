#!/usr/bin/env bash
# Construit le paquet Windows du mode poste : exécutable autonome + guide + licences + sommes de contrôle.
# Usage : tools/package-windows.sh <répertoire de sortie>
set -euo pipefail

OUT="${1:?répertoire de sortie attendu}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
STAGE="$OUT/SignatureManager-win-x64"

rm -rf "$STAGE"
mkdir -p "$STAGE"

# La publication autonome ajoute des paquets propres au SDK (ILLink) aux fichiers de verrouillage :
# on les restaure ensuite pour ne jamais committer une empreinte dépendante du SDK local.
BACKUP="$OUT/locks.bak"
rm -rf "$BACKUP"
mkdir -p "$BACKUP"
(cd "$ROOT" && git ls-files '*packages.lock.json' | while read -r lock; do mkdir -p "$BACKUP/$(dirname "$lock")"; cp "$lock" "$BACKUP/$lock"; done)
trap '(cd "$BACKUP" && find . -name packages.lock.json | while read -r lock; do cp "$lock" "$ROOT/$lock"; done)' EXIT

dotnet publish "$ROOT/src/server/SigMgr.Server" -c Release -p:SigMgrRuntime=win-x64 \
  -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:EnableCompressionInSingleFile=true -p:DebugType=none \
  -o "$OUT/publish-win-x64" -nologo

# Agent de poste (Outlook classique) : exécutable séparé, sans bibliothèques extraites sur disque.
dotnet publish "$ROOT/src/agent/SigMgr.Agent" -c Release -p:SigMgrRuntime=win-x64 \
  -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:EnableCompressionInSingleFile=true -p:DebugType=none \
  -o "$OUT/publish-agent-win-x64" -nologo

cp "$OUT/publish-win-x64/SignatureManager.exe" "$STAGE/"
cp "$OUT/publish-agent-win-x64/SignatureManagerAgent.exe" "$STAGE/"
cp "$ROOT/deploy/windows/"*.cmd "$ROOT/deploy/windows/"*.txt "$STAGE/"
cp "$ROOT/docs/GUIDE_DEMO_WINDOWS.md" "$STAGE/LISEZMOI.md"
cp "$ROOT/docs/GUIDE_INSTALLATION_CLIENT.md" "$STAGE/INSTALLATION-CLIENT.md"
{
  echo "Composants tiers inclus dans SignatureManager.exe et SignatureManagerAgent.exe"
  echo "================================================="
  echo
  echo "- Runtime .NET 10 et ASP.NET Core (Microsoft, licence MIT) : https://github.com/dotnet/runtime, https://github.com/dotnet/aspnetcore"
  echo "- System.Security.Cryptography.ProtectedData 10.0.15 (Microsoft, licence MIT)"
  echo "- System.ServiceProcess.ServiceController 10.0.15 (Microsoft, licence MIT) : console partagée installée comme service Windows"
  echo "- System.DirectoryServices.Protocols 10.0.16 (Microsoft, licence MIT) : lecture de l'Active Directory par la console"
  echo "- Microsoft.AspNetCore.Authentication.Negotiate 10.0.16 (Microsoft, licence MIT) : authentification Windows (Kerberos) des PC par la console partagée"
  echo "- Windows Forms / Windows Desktop 10.0.15 (Microsoft, licence MIT) : icône de l'agent à côté de l'horloge (SignatureManagerAgent.exe) : https://github.com/dotnet/winforms"
  echo "- MimeKit.Core 5.0.0 (.NET Foundation et contributeurs, licence MIT) : moteur de la passerelle (« Tester la passerelle » ; contrôle à l'envoi de l'agent)"
  echo "- HtmlSanitizer 10.0.1120 (Michael Ganss, licence MIT), AngleSharp 1.9.0 et AngleSharp.Css 1.3.1 (AngleSharp, licence MIT) : mode expert (HTML)"
  echo
  echo "Registre complet : docs/legal/third-party-registry.yaml dans le dépôt source."
} > "$STAGE/LICENCES-TIERS.txt"

(cd "$STAGE" && sha256sum SignatureManager.exe SignatureManagerAgent.exe ./*.cmd "COMMENCER ICI.txt" LISEZMOI.md INSTALLATION-CLIENT.md LICENCES-TIERS.txt > SHA256SUMS.txt)
echo "Paquet prêt : $STAGE"
