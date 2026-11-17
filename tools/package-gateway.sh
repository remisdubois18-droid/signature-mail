#!/usr/bin/env bash
# Construit le paquet Linux de la passerelle : exécutable autonome + Dockerfile + scripts + unité systemd +
# guide + licences + sommes de contrôle. L'image conteneur se construit ensuite à partir de ce répertoire.
# Usage : tools/package-gateway.sh <répertoire de sortie> [linux-x64|linux-arm64]
set -euo pipefail

OUT="${1:?répertoire de sortie attendu}"
RID="${2:-linux-x64}"
case "$RID" in linux-x64|linux-arm64) ;; *) echo "cible inconnue : $RID" >&2; exit 2 ;; esac
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
mkdir -p "$OUT"
OUT="$(cd "$OUT" && pwd)"
STAGE="$OUT/sigmgr-gateway-$RID"
rm -rf "$STAGE" "$OUT/publish-$RID"
mkdir -p "$STAGE/bin"

# La publication autonome ajoute aux fichiers de verrouillage des paquets propres au SDK local (ILLink) :
# on les restaure ensuite pour ne jamais committer une empreinte dépendante de la machine de construction.
BACKUP="$OUT/locks.bak"
rm -rf "$BACKUP"
mkdir -p "$BACKUP"
(cd "$ROOT" && git ls-files '*packages.lock.json' | while read -r lock; do mkdir -p "$BACKUP/$(dirname "$lock")"; cp "$lock" "$BACKUP/$lock"; done)
trap '(cd "$BACKUP" && find . -name packages.lock.json | while read -r lock; do cp "$lock" "$ROOT/$lock"; done)' EXIT

# Pas d'extraction des bibliothèques natives (elles restent à côté de l'exécutable) : le compte de service
# n'a pas de répertoire personnel où les extraire.
dotnet publish "$ROOT/src/gateway/SigMgr.Gateway" -c Release -p:SigMgrRuntime="$RID" \
  -p:EnableCompressionInSingleFile=true -p:DebugType=none \
  -o "$OUT/publish-$RID" -nologo

cp "$OUT/publish-$RID/SigMgr.Gateway" "$STAGE/bin/sigmgr-gateway"
find "$OUT/publish-$RID" -maxdepth 1 -name '*.so' -exec cp {} "$STAGE/bin/" \;
cp -R "$ROOT/deploy/gateway/." "$STAGE/"
cp "$ROOT/docs/GUIDE_PASSERELLE.md" "$STAGE/LISEZMOI.md"
chmod 755 "$STAGE/bin/sigmgr-gateway" "$STAGE"/scripts/*
{
  echo "Composants tiers"
  echo "================"
  echo
  echo "Inclus dans bin/sigmgr-gateway :"
  echo "- Runtime .NET 10 (Microsoft, licence MIT) : https://github.com/dotnet/runtime"
  echo "- MimeKit.Core 5.0.0 (.NET Foundation et contributeurs, licence MIT) : https://github.com/jstedfast/MimeKit"
  echo
  echo "Installés par le Dockerfile au moment de la construction de l'image chez le client (non redistribués) :"
  echo "- Ubuntu 24.04 (image de base) et ses paquets, dont Postfix (IBM Public License 1.0 / Eclipse Public License 2.0),"
  echo "  ca-certificates, libicu74 (licence Unicode) et tini (licence MIT). Licences : /usr/share/doc/*/copyright dans l'image."
  echo
  echo "Registre complet : docs/legal/third-party-registry.yaml dans le dépôt source."
} > "$STAGE/LICENCES-TIERS.txt"

(cd "$STAGE" && find . -type f ! -name SHA256SUMS.txt -printf '%P\n' | sort | xargs sha256sum > SHA256SUMS.txt)
tar -C "$OUT" -czf "$OUT/sigmgr-gateway-$RID.tar.gz" "sigmgr-gateway-$RID"
echo "Paquet prêt : $STAGE (archive : $OUT/sigmgr-gateway-$RID.tar.gz)"
