#!/bin/sh
# Démarre slapd avec un certificat auto-signé (CN=localhost) et les données fictives.
set -e
mkdir -p /ldap/tls /var/lib/ldap-test
if [ ! -f /ldap/tls/serveur.crt ]; then
  openssl req -x509 -newkey rsa:2048 -nodes -days 30 -subj "/CN=localhost" -addext "subjectAltName=DNS:localhost,IP:127.0.0.1" \
    -keyout /ldap/tls/serveur.key -out /ldap/tls/serveur.crt 2>/dev/null
  chmod 644 /ldap/tls/serveur.key
fi
if [ ! -f /var/lib/ldap-test/data.mdb ]; then
  slapadd -f /ldap/slapd.conf -l /ldap/donnees.ldif
fi
PORT_LDAP="${PORT_LDAP:-3389}"
PORT_LDAPS="${PORT_LDAPS:-6636}"
exec slapd -f /ldap/slapd.conf -h "ldap://127.0.0.1:${PORT_LDAP}/ ldaps://127.0.0.1:${PORT_LDAPS}/" -d 0
