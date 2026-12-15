#!/usr/bin/env bash
# Point d'entrée du conteneur de la passerelle : configure Postfix depuis l'environnement, prépare le stockage,
# puis lance la passerelle (compte de service, relancée si elle s'arrête) et Postfix au premier plan.
set -euo pipefail

log() { printf '{"ts":"%s","level":"%s","event":"container","detail":"%s"}\n' "$(date -u +%Y-%m-%dT%H:%M:%S.%3NZ)" "$1" "$2"; }
fail() { log critical "$1"; exit 64; }

STORE=/var/lib/sigmgr
TRUSTED_KEY="${SIGMGR_TRUSTED_KEY_FILE:-/etc/sigmgr/trusted-key.json}"
PORT="${SIGMGR_MILTER_PORT:-8892}"
[[ "${SIGMGR_INSTALLATION_ID:-}" =~ ^[A-Za-z0-9._-]{1,128}$ ]] || fail "SIGMGR_INSTALLATION_ID obligatoire (identifiant d'installation affiché par la console)"
[ -r "$TRUSTED_KEY" ] || fail "clé publique de publication absente : $TRUSTED_KEY (fichier publication-key.public.json de la console)"

/opt/sigmgr/configure-postfix.sh || fail "configuration Postfix refusée (voir le message ci-dessus)"

install -d -o sigmgr -g sigmgr -m 700 "$STORE"
chown -R sigmgr:sigmgr "$STORE"   # volume monté : il appartient au compte de service

# Haute disponibilité : le secret anti-boucle et le jeton doivent être IDENTIQUES sur toutes les instances ;
# fournis en secrets Docker, ils priment sur ceux du volume (les clés DKIM, elles, restent propres à chaque instance).
SECRET_FILE="$STORE/gateway.secret"
[ -r /run/secrets/sigmgr-gateway-secret ] && SECRET_FILE=/run/secrets/sigmgr-gateway-secret

TOKEN_ARGS=()
case "${SIGMGR_REQUIRE_TOKEN:-yes}" in
  yes)
    sigmgr token > /dev/null
    TOKEN_ARGS=(--submission-token-file "$(sigmgr token-file)")
    log info "jeton de soumission exigé : « sigmgr token » affiche l'en-tête à faire ajouter par la plateforme"
    ;;
  no) log warning "jeton de soumission désactivé : réservé aux émetteurs dont les adresses ne sont pas partagées (T-33)" ;;
  *) fail "SIGMGR_REQUIRE_TOKEN : yes ou no" ;;
esac

for domain in ${SIGMGR_DKIM_DOMAINS//,/ }; do
  sigmgr dkim-keygen "$domain" --if-missing || fail "clé DKIM impossible pour $domain"
done

ARGS=(run --listen "127.0.0.1:$PORT" --store "$STORE" --trusted-key "$TRUSTED_KEY" --installation "$SIGMGR_INSTALLATION_ID"
      --secret-file "$SECRET_FILE" "${TOKEN_ARGS[@]}")
if [ -n "${SIGMGR_INTERNAL_DOMAINS:-}" ]; then ARGS+=(--internal-domains "$SIGMGR_INTERNAL_DOMAINS"); fi
# Images envoyées depuis le PC : adresse https où le dossier « assets » du paquet est copié ; sinon retirées.
if [ -n "${SIGMGR_ASSET_BASE_URL:-}" ]; then ARGS+=(--asset-base-url "$SIGMGR_ASSET_BASE_URL"); fi
# Signature tapée à la main sous « Cordialement » : replace (défaut, prudent) ou keep (jamais retirée).
case "${SIGMGR_HANDWRITTEN:-replace}" in
  replace|keep) ARGS+=(--handwritten "${SIGMGR_HANDWRITTEN:-replace}") ;;
  *) fail "SIGMGR_HANDWRITTEN : replace ou keep" ;;
esac
# Envoi séparé (défaut : non) : un message adressé à des collègues et à des personnes extérieures est remis en deux
# copies, chacune avec sa signature ; la copie extérieure repasse par l'écoute locale sans milter (configure-postfix.sh).
# Désactivé par défaut tant que la reprise après une coupure entre les deux remises n'est pas éprouvée (doublon possible).
case "${SIGMGR_SPLIT_ENABLED:-no}" in
  yes) ARGS+=(--split-reinject-port "${SIGMGR_SPLIT_REINJECT_PORT:-10026}") ;;
  no) log info "envoi séparé désactivé : un message mélangeant collègues et extérieurs reçoit la signature vers l'extérieur" ;;
  *) fail "SIGMGR_SPLIT_ENABLED : yes ou no" ;;
esac

supervise() {
  while true; do
    HOME="$STORE" setpriv --reuid=sigmgr --regid=sigmgr --clear-groups --no-new-privs -- /opt/sigmgr/bin/sigmgr-gateway "${ARGS[@]}" || true
    log critical "passerelle arrêtée : relance dans 2 s (entre-temps, Postfix transmet les messages sans signature)"
    sleep 2
  done
}

supervise &
postfix start-fg &
# Le conteneur s'arrête si Postfix s'arrête ; l'orchestrateur le relance (file d'attente conservée dans le volume).
wait -n
