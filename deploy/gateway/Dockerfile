# Passerelle de signature SignatureManager (ADR-011) : Postfix (paquet Ubuntu, non modifié) + module de signature.
#
# L'image se construit chez le client à partir de ce répertoire (paquet sigmgr-gateway-linux-x64) :
#     docker build -t sigmgr-gateway .
# Aucune image contenant des composants tiers n'est redistribuée par l'éditeur (voir LICENCES-TIERS.txt).
# Image de base épinglée par empreinte : la mise à jour est un changement explicite et testé.
FROM ubuntu:24.04@sha256:73b999393d07f2bf65a40373778a44dc9a6d54ad7718d29247d8ff9413c4d6a8

RUN echo "postfix postfix/main_mailer_type select No configuration" | debconf-set-selections \
 && apt-get update \
 && DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends postfix ca-certificates libicu74 tini \
 && rm -rf /var/lib/apt/lists/* \
 && groupadd --system sigmgr \
 && useradd --system --gid sigmgr --home-dir /var/lib/sigmgr --no-create-home --shell /usr/sbin/nologin sigmgr \
 && install -d -o sigmgr -g sigmgr -m 700 /var/lib/sigmgr \
 && install -d -m 755 /etc/sigmgr /opt/sigmgr

COPY bin/ /opt/sigmgr/bin/
COPY scripts/entrypoint.sh scripts/configure-postfix.sh scripts/healthcheck.sh /opt/sigmgr/
COPY scripts/sigmgr /usr/local/bin/sigmgr
COPY LICENCES-TIERS.txt LISEZMOI.md /opt/sigmgr/
RUN chmod 755 /opt/sigmgr/bin/sigmgr-gateway /opt/sigmgr/*.sh /usr/local/bin/sigmgr \
 && /opt/sigmgr/bin/sigmgr-gateway 2>&1 | grep -q "^Usage"

EXPOSE 25
# File d'attente Postfix et stockage de la passerelle (politique active, clés DKIM, jeton, secret) : à conserver.
VOLUME ["/var/spool/postfix", "/var/lib/sigmgr"]
HEALTHCHECK --interval=30s --timeout=5s --start-period=30s --retries=2 CMD ["/opt/sigmgr/healthcheck.sh"]
# tini relaie les signaux au groupe de processus (Postfix et passerelle s'arrêtent proprement) et récupère les orphelins.
ENTRYPOINT ["/usr/bin/tini", "-g", "--", "/opt/sigmgr/entrypoint.sh"]
