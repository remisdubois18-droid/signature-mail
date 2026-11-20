#!/usr/bin/env bash
# Parcours de la console dans Chromium : chaque fichier tests/e2e/*.cjs tourne contre une console neuve
# (espace de travail vide, données de démonstration). Usage : tools/console-e2e.sh [dossier-captures] [fichier.cjs…]
# Prérequis : SDK .NET, Node et Playwright (require('playwright') ; NODE_PATH accepté).
# Ports : à partir de E2E_PORT+1 (5191 par défaut) ; un port déjà occupé est sauté (deux lancements simultanés ne se
# mélangent pas).
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
SHOTS="${1:-$ROOT/artifacts/captures}"
shift || true
mkdir -p "$SHOTS"
WORK="$(mktemp -d)"
trap 'pkill -f "$WORK/server/SignatureManager.dll" >/dev/null 2>&1 || true; rm -rf "$WORK"' EXIT
dotnet build "$ROOT/src/server/SigMgr.Server" -c Release -nologo -v q -o "$WORK/server" > "$WORK/build.log" || { cat "$WORK/build.log"; exit 1; }
# Parcours qui lancent leur propre console (mode serveur) : chemin de la console construite.
export SIGMGR_SERVER_DLL="$WORK/server/SignatureManager.dll"

FILES=("$@")
if [ ${#FILES[@]} -eq 0 ]; then FILES=("$ROOT"/tests/e2e/*.cjs); fi
PORT="${E2E_PORT:-5190}"
port_taken() { (exec 3<>"/dev/tcp/127.0.0.1/$1") 2>/dev/null; }
FAILED=0
for file in "${FILES[@]}"; do
  PORT=$((PORT + 1))
  while port_taken "$PORT"; do PORT=$((PORT + 1)); done
  name="$(basename "$file" .cjs)"
  ws="$WORK/ws-$name"
  nohup dotnet "$WORK/server/SignatureManager.dll" --port "$PORT" --workspace "$ws" --no-browser > "$WORK/server-$name.log" 2>&1 &
  pid=$!
  for _ in $(seq 1 60); do curl -fsS "http://127.0.0.1:$PORT/api/status" > /dev/null 2>&1 && break; sleep 0.5; done
  echo "== $name"
  if node "$file" "http://127.0.0.1:$PORT/" "$SHOTS"; then echo "   OK"; else echo "   ÉCHEC (journal : $WORK/server-$name.log)"; tail -20 "$WORK/server-$name.log"; FAILED=1; fi
  kill "$pid" >/dev/null 2>&1 || true
  wait "$pid" 2>/dev/null || true
done
exit $FAILED
