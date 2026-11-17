#!/usr/bin/env bash
# Test de bout en bout de la passerelle avec un vrai Postfix (POC G1).
# Prérequis : exécution en root (configuration de Postfix), Postfix et SDK .NET installés.
# ATTENTION : réécrit la configuration Postfix de la machine — à n'utiliser que sur une machine de test / CI.
# Usage : tools/gateway-e2e.sh [répertoire de travail]
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
WORK="${1:-$(mktemp -d)}"
mkdir -p "$WORK"

dotnet build "$ROOT/src/server/SigMgr.Server" -c Release -nologo -v q -o "$WORK/bin/server"
dotnet build "$ROOT/src/gateway/SigMgr.Gateway" -c Release -nologo -v q -o "$WORK/bin/gateway"

python3 -I "$ROOT/tools/gateway_e2e.py" \
  --work "$WORK" \
  --server-dll "$WORK/bin/server/SignatureManager.dll" \
  --gateway-dll "$WORK/bin/gateway/SigMgr.Gateway.dll"
