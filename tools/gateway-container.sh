#!/usr/bin/env bash
# Construit le paquet Linux de la passerelle, l'image conteneur à partir de ce paquet (comme le ferait le client),
# puis teste l'image avec le Postfix qu'elle contient.
# Prérequis : root, Docker, SDK .NET, port 25 libre, paquet Ubuntu python3-dkim.
# Usage : tools/gateway-container.sh [répertoire de travail]
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
WORK="${1:-$(mktemp -d)}"
mkdir -p "$WORK"
IMAGE="${SIGMGR_TEST_IMAGE:-sigmgr-gateway:test}"

"$ROOT/tools/package-gateway.sh" "$WORK/dist"
docker build --network host -t "$IMAGE" "$WORK/dist/sigmgr-gateway-linux-x64"
dotnet build "$ROOT/src/server/SigMgr.Server" -c Release -nologo -v q -o "$WORK/bin/server"

PYTHON=/usr/bin/python3
"$PYTHON" -I -c "import dkim" || { echo "Module DKIM absent : apt-get install python3-dkim" >&2; exit 2; }
"$PYTHON" -I -B "$ROOT/tools/gateway_container_smoke.py" \
  --work "$WORK" \
  --server-dll "$WORK/bin/server/SignatureManager.dll" \
  --image "$IMAGE"
