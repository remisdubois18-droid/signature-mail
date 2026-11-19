# Annuaire OpenLDAP de test (données fictives, domaine exemple.fr) pour la synchronisation de l'annuaire.
# Construit et lancé par tools/ldap-test-server.sh (réseau de l'hôte, ports 3389 et 6636 sur 127.0.0.1).
FROM ubuntu:24.04
RUN apt-get update \
 && DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends slapd ldap-utils openssl \
 && rm -rf /var/lib/apt/lists/*
COPY slapd.conf donnees.ldif demarrer.sh /ldap/
RUN chmod +x /ldap/demarrer.sh
CMD ["/ldap/demarrer.sh"]
