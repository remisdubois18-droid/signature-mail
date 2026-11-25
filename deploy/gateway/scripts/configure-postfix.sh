#!/usr/bin/env bash
# Configuration de Postfix pour la passerelle de signature SignatureManager (ADR-011).
#
#   configure-postfix.sh                relais de signature dédié (conteneur) : configuration complète, FERMÉE par défaut
#   configure-postfix.sh --milter-only  Postfix existant : branche seulement le module et ses réglages de sûreté
#
# Paramètres lus dans l'environnement : voir docs/GUIDE_PASSERELLE.md. Toute valeur est validée avant d'être
# écrite (aucune valeur ne peut injecter un autre paramètre Postfix).
set -euo pipefail

MODE=full
if [ "${1:-}" = "--milter-only" ]; then MODE=milter; fi

fail() { echo "configure-postfix : $*" >&2; exit 64; }
need() { [ -n "${!1:-}" ] || fail "variable $1 obligatoire (voir docs/GUIDE_PASSERELLE.md)"; }
valid() { local value="${!1:-}"; [[ "$value" =~ $2 ]] || fail "valeur invalide pour $1 : « $value »"; }
words() { echo "${1//,/ }"; }

PORT="${SIGMGR_MILTER_PORT:-8892}"
[[ "$PORT" =~ ^[0-9]{2,5}$ ]] || fail "SIGMGR_MILTER_PORT invalide"
MILTER="inet:127.0.0.1:$PORT"
# Envoi séparé (collègues et personnes extérieures dans le même message) : écoute locale de réinjection, sans milter.
SPLIT="${SIGMGR_SPLIT_ENABLED:-yes}"
[[ "$SPLIT" =~ ^(yes|no)$ ]] || fail "SIGMGR_SPLIT_ENABLED : yes ou no"
SPLIT_PORT="${SIGMGR_SPLIT_REINJECT_PORT:-10026}"
[[ "$SPLIT_PORT" =~ ^[0-9]{2,5}$ ]] || fail "SIGMGR_SPLIT_REINJECT_PORT invalide"
[ "$SPLIT_PORT" != "$PORT" ] || fail "SIGMGR_SPLIT_REINJECT_PORT doit différer de SIGMGR_MILTER_PORT"
SPLIT_SERVICE="127.0.0.1:$SPLIT_PORT"
# Réinjection : aucun milter (la copie est déjà signée), aucune autre réécriture, réservée à la machine elle-même.
SPLIT_OPTIONS=(
  "smtpd_milters="
  "non_smtpd_milters="
  "content_filter="
  "receive_override_options=no_address_mappings"
  "mynetworks=127.0.0.0/8"
  "smtpd_client_restrictions=permit_mynetworks,reject"
  "smtpd_tls_security_level=none"
)

split_listener() {
  postconf -M "$SPLIT_SERVICE/inet=$SPLIT_SERVICE inet n - n - - smtpd"
  for option in "${SPLIT_OPTIONS[@]}"; do postconf -P "$SPLIT_SERVICE/inet/$option"; done
}
CHECKS=/etc/postfix/sigmgr_smtp_header_checks
[ -f /etc/postfix/main.cf ] || : > /etc/postfix/main.cf  # installation « sans configuration »

# Le jeton de soumission (T-33) ne sort jamais, même si la passerelle est arrêtée.
echo '/^X-SigMgr-Token:/ IGNORE' > "$CHECKS"

S=(
  "milter_protocol=6"
  "milter_default_action=accept"        # fail-open (ADR-011) : la valeur par défaut de Postfix N'EST PAS « accept »
  "milter_connect_timeout=5s"
  "milter_command_timeout=10s"
  "milter_content_timeout=15s"          # supérieur au budget de traitement de la passerelle (2 s)
  "disable_mime_output_conversion=yes"  # DKIM : pas de conversion 8 bits -> quoted-printable après signature
)
# DKIM : la passerelle signe le message tel que Postfix le coupera (lignes > 998 octets) : valeur à ne pas changer.
LINE_LIMIT="$(postconf -h smtp_line_length_limit)"

if [ "$MODE" = milter ]; then
  # Postfix existant : le module passe en tête des milters (avant un éventuel signataire DKIM existant).
  current="$(postconf -h smtpd_milters)"
  case " ${current//,/ } " in *" $MILTER "*) ;; *) S+=("smtpd_milters=$MILTER${current:+, $current}") ;; esac
  checks="$(postconf -h smtp_header_checks)"
  case "$checks" in *"$CHECKS"*) ;; *) S+=("smtp_header_checks=regexp:$CHECKS${checks:+, $checks}") ;; esac
  for setting in "${S[@]}"; do postconf -e "$setting"; done
  echo "Module branché sur le Postfix existant ($MILTER). Vérifiez : postconf -n | grep milter"
  # Postfix existant : l'écoute de réinjection n'est ajoutée que sur demande explicite (master.cf de l'administrateur).
  if [ "${SIGMGR_SPLIT_ENABLED:-}" = yes ]; then
    split_listener
    echo "Écoute de réinjection ajoutée ($SPLIT_SERVICE) : lancez la passerelle avec --split-reinject-port $SPLIT_PORT"
  else
    echo "Envoi séparé (collègues et extérieurs dans le même message) : ajoutez dans master.cf"
    echo "  $SPLIT_SERVICE inet n - n - - smtpd $(printf -- '-o %s ' "${SPLIT_OPTIONS[@]}")"
    echo "  puis lancez la passerelle avec --split-reinject-port $SPLIT_PORT (ou relancez ce script avec SIGMGR_SPLIT_ENABLED=yes)"
  fi
  if [ "$LINE_LIMIT" != 998 ]; then
    echo "ATTENTION : smtp_line_length_limit = $LINE_LIMIT : lancez la passerelle avec --smtp-line-length-limit $LINE_LIMIT" >&2
  fi
  exit 0
fi

# --- Relais dédié : identité et périmètre ---------------------------------------------------------------------
need SIGMGR_HOSTNAME
valid SIGMGR_HOSTNAME '^[A-Za-z0-9]([A-Za-z0-9-]*[A-Za-z0-9])?(\.[A-Za-z0-9]([A-Za-z0-9-]*[A-Za-z0-9])?)+$'

need SIGMGR_ALLOWED_NETWORKS
valid SIGMGR_ALLOWED_NETWORKS '^[0-9A-Fa-f.:/ ,]+$'
for net in $(words "$SIGMGR_ALLOWED_NETWORKS"); do
  [[ "$net" =~ ^[0-9.]+/[0-9]{1,2}$|^[0-9.]+$|^[0-9A-Fa-f:]+/[0-9]{1,3}$|^[0-9A-Fa-f:]+$ ]] || fail "réseau invalide : $net"
  case "$net" in */0) fail "SIGMGR_ALLOWED_NETWORKS : $net ferait de la passerelle un relais ouvert" ;; esac
done
networks="127.0.0.0/8"
for net in $(words "$SIGMGR_ALLOWED_NETWORKS"); do
  if [[ "$net" == *:* ]]; then networks+=" [${net%/*}]${net#"${net%/*}"}"; else networks+=" $net"; fi
done

# Seuls les domaines du client sont relayés (expéditeur d'enveloppe), plus l'expéditeur vide (réponses
# automatiques, avis de non-remise émis par la plateforme).
need SIGMGR_SENDER_DOMAINS
SIGMGR_SENDER_DOMAINS="${SIGMGR_SENDER_DOMAINS,,}"
valid SIGMGR_SENDER_DOMAINS '^[a-z0-9.-]+([ ,]+[a-z0-9.-]+)*$'
senders="<>=OK"
for domain in $(words "$SIGMGR_SENDER_DOMAINS"); do senders+=", $domain=OK, .$domain=OK"; done

PROTO="${SIGMGR_INET_PROTOCOLS:-ipv4}"
[[ "$PROTO" =~ ^(ipv4|ipv6|all)$ ]] || fail "SIGMGR_INET_PROTOCOLS : ipv4, ipv6 ou all"
SIZE="${SIGMGR_MESSAGE_SIZE_LIMIT:-52428800}"
[[ "$SIZE" =~ ^[0-9]{6,11}$ ]] || fail "SIGMGR_MESSAGE_SIZE_LIMIT : taille en octets"

S+=(
  "compatibility_level=3.6"
  "myhostname=$SIGMGR_HOSTNAME"
  "myorigin=\$myhostname"
  "smtpd_banner=\$myhostname ESMTP"
  "mydestination="                      # aucune remise locale : relais seulement
  "relay_domains="
  "local_recipient_maps="
  "local_transport=error:5.1.1 local delivery disabled"
  "alias_maps="
  "alias_database="
  "inet_interfaces=all"
  "inet_protocols=$PROTO"
  "mynetworks=$networks"
  "smtpd_client_restrictions=permit_mynetworks, reject"
  "smtpd_sender_restrictions=check_sender_access inline:{ $senders }, reject"
  "smtpd_relay_restrictions=permit_mynetworks, reject"
  "smtpd_recipient_restrictions=permit_mynetworks, reject"
  "message_size_limit=$SIZE"
  "smtpd_milters=$MILTER"
  "non_smtpd_milters="
  "local_header_rewrite_clients="       # DKIM : aucune réécriture d'en-têtes après signature
  "smtp_line_length_limit=998"          # DKIM : coupure des lignes longues connue de la passerelle (voir Dkim.cs)
  "smtpd_forbid_bare_newline=normalize" # protection contre la contrebande SMTP (« SMTP smuggling »)
  "append_dot_mydomain=no"
  "smtp_header_checks=regexp:$CHECKS"
  "maillog_file=/dev/stdout"
)

# --- TLS ------------------------------------------------------------------------------------------------------
if [ -n "${SIGMGR_TLS_CERT:-}" ] || [ -n "${SIGMGR_TLS_KEY:-}" ]; then
  need SIGMGR_TLS_CERT; need SIGMGR_TLS_KEY
  valid SIGMGR_TLS_CERT '^/[A-Za-z0-9._/-]+$'; valid SIGMGR_TLS_KEY '^/[A-Za-z0-9._/-]+$'
  [ -r "$SIGMGR_TLS_CERT" ] && [ -r "$SIGMGR_TLS_KEY" ] || fail "certificat ou clé TLS illisible"
  level=may; [ "${SIGMGR_TLS_REQUIRED:-no}" = yes ] && level=encrypt
  S+=(
    "smtpd_tls_chain_files=$SIGMGR_TLS_KEY, $SIGMGR_TLS_CERT"
    "smtpd_tls_security_level=$level"
    "smtpd_tls_protocols=>=TLSv1.2"
    "smtpd_tls_mandatory_protocols=>=TLSv1.2"
    "smtpd_tls_loglevel=1"
    "smtp_tls_chain_files=$SIGMGR_TLS_KEY, $SIGMGR_TLS_CERT"  # certificat client (connecteur entrant Microsoft 365)
  )
else
  [ "${SIGMGR_TLS_REQUIRED:-no}" = yes ] && fail "SIGMGR_TLS_REQUIRED=yes sans SIGMGR_TLS_CERT / SIGMGR_TLS_KEY"
  echo "configure-postfix : ATTENTION — aucun certificat : réception sans TLS (à réserver aux tests)" >&2
  S+=("smtpd_tls_security_level=none")
fi

# --- Sortie ---------------------------------------------------------------------------------------------------
case "${SIGMGR_DELIVERY:-}" in
  relay)
    need SIGMGR_RELAYHOST
    valid SIGMGR_RELAYHOST '^(\[[A-Za-z0-9.:-]+\]|[A-Za-z0-9.-]+)(:[0-9]{1,5})?$'
    S+=("relayhost=$SIGMGR_RELAYHOST")
    outbound="${SIGMGR_OUTBOUND_TLS:-encrypt}"
    ;;
  direct)
    S+=("relayhost=")
    outbound="${SIGMGR_OUTBOUND_TLS:-may}"
    [ -n "${SIGMGR_DKIM_DOMAINS:-}" ] || echo "configure-postfix : ATTENTION — remise directe sans SIGMGR_DKIM_DOMAINS : DMARC échouera" >&2
    ;;
  *) fail "SIGMGR_DELIVERY obligatoire : relay (retour vers la plateforme) ou direct (remise par la passerelle)" ;;
esac
[[ "$outbound" =~ ^(none|may|encrypt|verify|secure)$ ]] || fail "SIGMGR_OUTBOUND_TLS : none, may, encrypt, verify ou secure"
S+=(
  "smtp_tls_security_level=$outbound"
  "smtp_tls_mandatory_protocols=>=TLSv1.2"
  "smtp_tls_CAfile=/etc/ssl/certs/ca-certificates.crt"
  "smtp_tls_loglevel=1"
)

for setting in "${S[@]}"; do postconf -e "$setting"; done
if [ "$SPLIT" = yes ]; then
  split_listener
else
  postconf -X -M "$SPLIT_SERVICE/inet" 2>/dev/null || true
fi
# Pas de chroot : dans le conteneur, les services n'y trouveraient ni la résolution DNS ni les certificats.
postconf -F '*/*/chroot = n'
postfix check
