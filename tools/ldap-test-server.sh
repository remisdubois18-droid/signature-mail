#!/usr/bin/env bash
# Annuaire OpenLDAP de test en conteneur (données fictives exemple.fr) pour les tests de synchronisation.
# Usage : tools/ldap-test-server.sh start|stop
#   start : construit l'image (lab/openldap) et lance slapd sur 127.0.0.1:3389 (LDAP/StartTLS) et 127.0.0.1:6636 (LDAPS) ;
#           copie le certificat auto-signé du serveur dans artifacts/ldap-test/serveur.crt.
# Puis : SIGMGR_LDAP_TEST=127.0.0.1:3389 LDAPTLS_CACERT="$PWD/artifacts/ldap-test/serveur.crt" dotnet test --project tests/SigMgr.Server.Tests
# Prérequis : Docker (réseau de l'hôte).
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
NAME=sigmgr-ldap-test
case "${1:-start}" in
  start)
    docker rm -f "$NAME" >/dev/null 2>&1 || true
    docker build --network host -q -t "$NAME" "$ROOT/lab/openldap" >/dev/null
    docker run -d --name "$NAME" --network host "$NAME" >/dev/null
    for _ in $(seq 1 60); do
      if docker exec "$NAME" ldapsearch -x -H ldap://127.0.0.1:3389 -D cn=lecture-signatures,ou=Comptes,dc=exemple,dc=fr -w 'Lecture-Test-2026!' -b dc=exemple,dc=fr -s base >/dev/null 2>&1; then
        mkdir -p "$ROOT/artifacts/ldap-test"
        docker cp "$NAME:/ldap/tls/serveur.crt" "$ROOT/artifacts/ldap-test/serveur.crt"
        echo "OpenLDAP prêt : ldap://127.0.0.1:3389, ldaps://127.0.0.1:6636 (certificat : artifacts/ldap-test/serveur.crt)"
        exit 0
      fi
      sleep 0.5
    done
    docker logs "$NAME" | tail -20
    exit 1
    ;;
  stop)
    docker rm -f "$NAME" >/dev/null 2>&1 || true
    ;;
  *) echo "Usage : $0 start|stop"; exit 2 ;;
esac
