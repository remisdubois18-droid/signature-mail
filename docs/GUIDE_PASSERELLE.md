# Guide d'installation et d'exploitation — passerelle de signature

La passerelle impose la signature attribuée à chaque expéditeur (utilisateur, groupe ou tous), **quel que soit le logiciel utilisé pour écrire** : la plateforme de messagerie (Microsoft 365, Google Workspace, Exchange, autre serveur SMTP) lui fait passer le courrier sortant, elle ajoute ou rétablit la signature, signe le message en DKIM et le remet. Elle est installée **chez le client** (ADR-011).

> **Statut** : le paquet est testé automatiquement (Postfix réel dans l'image, voir « Ce qui est vérifié »). Le raccordement à une vraie plateforme (Microsoft 365, Google…) **n'a pas encore été validé** : il le sera pendant la phase pilote. Les étapes « plateforme » ci-dessous sont marquées *à valider*.

---

## 1. Principe

```
Logiciel de l'utilisateur ──► Plateforme (M365, Google, Exchange…) ──► Passerelle ──► Destinataire
                               règle : « courrier sortant → passerelle,        ajoute la signature,
                               avec l'en-tête X-SigMgr-Token »                 signe en DKIM
```

- **Fail-open** : si le module de signature est arrêté, bloqué ou en erreur, Postfix transmet le message **sans le modifier**. Aucun courrier n'est perdu ni bloqué à cause de la passerelle.
- **Jamais de relais ouvert** : la passerelle n'accepte que les serveurs autorisés (adresses IP), les domaines expéditeurs du client, et — par défaut — les messages portant le **jeton de soumission** secret (section 6).
- **Ancienne signature choisie dans Outlook classique** (menu « Signature ») : reconnue grâce au repère que l'éditeur d'Outlook pose au début de la signature insérée (`_MailAutoSig`) et remplacée par la signature officielle, logo compris ; seulement si ce repère est unique dans le message et suivi de 25 lignes au plus. Désactivable avec le réglage suivant.
- **Signature tapée à la main** : remplacée par la signature officielle seulement si c'est clairement une signature (formule de politesse seule sur sa ligne, puis 1 à 8 lignes courtes avec le nom de la personne ou des coordonnées, sans question ni phrase) ; la formule est gardée. Au moindre doute, rien n'est retiré. Désactivable : `SIGMGR_HANDWRITTEN=keep`.
- **Messages jamais modifiés** : messages signés ou chiffrés (S/MIME, PGP), rapports de remise, invitations de calendrier, réponses automatiques, messages trop volumineux. Les pièces jointes ne sont jamais touchées (contrôle octet par octet).

## 2. Ce qu'il faut avant de commencer

| Élément | Détail |
|---|---|
| Un serveur Linux | Machine virtuelle ou physique, x86-64 (arm64 possible), avec Docker (ou Podman). 1 vCPU / 1 Go suffisent pour quelques milliers d'utilisateurs. |
| Un nom DNS public | ex. `passerelle.exemple.fr`, pointant vers le serveur. |
| Un certificat TLS | Pour ce nom (Let's Encrypt ou autorité du client). Microsoft 365 l'utilise pour identifier la passerelle. |
| Ouvertures réseau | **Entrée port 25** depuis la plateforme uniquement ; **sortie port 25** vers la plateforme (mode relais) ou vers Internet (mode remise directe). |
| Depuis la console | Le fichier `publication-key.public.json`, l'**identifiant d'installation** et le répertoire de la publication à appliquer (`publications/<version>/package`). |
| Accès DNS | Pour publier l'enregistrement DKIM (et le SPF en remise directe). |

## 3. Installation (conteneur)

1. **Vérifier le paquet**, puis l'extraire :
   ```bash
   tar -xzf sigmgr-gateway-linux-x64.tar.gz && cd sigmgr-gateway-linux-x64
   ```
   ```bash
   sha256sum -c SHA256SUMS.txt
   ```
2. **Construire l'image** sur le serveur (elle installe Postfix depuis les dépôts Ubuntu officiels) :
   ```bash
   docker build -t sigmgr-gateway:local .
   ```
3. **Préparer les fichiers** à côté de `compose.yaml` : `publication-key.public.json`, le dossier `tls/` (`fullchain.pem`, `privkey.pem`) et le dossier `paquets/` contenant la publication.
4. **Renseigner `compose.yaml`** (variables : section 4). La passerelle **refuse de démarrer** si un paramètre obligatoire manque ou est dangereux (relais ouvert, valeur invalide) : le message d'erreur dit lequel.
5. **Démarrer** :
   ```bash
   docker compose up -d --build
   ```
6. **Appliquer la publication** de la console :
   ```bash
   docker exec sigmgr-gateway sigmgr import /import/1
   ```
   La passerelle la prend en compte en moins de 10 s, sans redémarrage. Même commande à chaque nouvelle publication (une version plus ancienne ou un paquet mal signé est refusé).
7. **Récupérer le jeton de soumission** et le configurer sur la plateforme (section 5) :
   ```bash
   docker exec sigmgr-gateway sigmgr token
   ```
8. **Publier l'enregistrement DKIM** affiché (section 7) :
   ```bash
   docker exec sigmgr-gateway sigmgr dkim-records
   ```
9. **Vérifier**, puis seulement **router le courrier** vers la passerelle (section 5) :
   ```bash
   docker exec sigmgr-gateway sigmgr status
   ```

## 4. Paramètres (variables d'environnement)

| Variable | Obligatoire | Rôle |
|---|---|---|
| `SIGMGR_HOSTNAME` | oui | Nom public de la passerelle (`passerelle.exemple.fr`). |
| `SIGMGR_INSTALLATION_ID` | oui | Identifiant d'installation affiché par la console : un paquet d'une autre installation est refusé. |
| `SIGMGR_ALLOWED_NETWORKS` | oui | Adresses des serveurs autorisés à envoyer à la passerelle (séparées par des espaces ou des virgules). `…/0` est refusé. |
| `SIGMGR_SENDER_DOMAINS` | oui | Domaines expéditeurs du client ; tout autre expéditeur d'enveloppe est refusé (sous-domaines inclus, expéditeur vide accepté pour les avis de non-remise). |
| `SIGMGR_DELIVERY` | oui | `relay` : retour vers la plateforme (`SIGMGR_RELAYHOST`) ; `direct` : remise par la passerelle (DKIM et SPF obligatoires). |
| `SIGMGR_RELAYHOST` | si `relay` | Ex. `[exemple-fr.mail.protection.outlook.com]:25`. |
| `SIGMGR_TLS_CERT`, `SIGMGR_TLS_KEY` | recommandé | Certificat et clé (chemins dans le conteneur). Servent aussi de certificat client vers la plateforme. |
| `SIGMGR_TLS_REQUIRED` | non (`no`) | `yes` : refuse toute réception sans TLS. |
| `SIGMGR_OUTBOUND_TLS` | non | TLS en sortie : `encrypt` par défaut en relais, `may` en remise directe (`verify`, `secure` possibles). |
| `SIGMGR_DKIM_DOMAINS` | recommandé | Domaines à signer en DKIM : une clé est créée au premier démarrage si elle n'existe pas. |
| `SIGMGR_DKIM_SELECTOR` | non | Sélecteur DKIM (par défaut `sigmgr-AAAAMM-xxxx`, unique). **Différent pour chaque instance.** |
| `SIGMGR_REQUIRE_TOKEN` | non (`yes`) | `no` désactive le jeton de soumission : à réserver aux émetteurs dont les adresses ne sont **pas** partagées avec d'autres clients (section 6). |
| `SIGMGR_INTERNAL_DOMAINS` | non | Si **tous** les destinataires sont dans ces domaines, la signature n'est pas imposée. Sauf si la console a prévu une **signature des messages internes** pour l'expéditeur : c'est alors elle qui est mise. |
| `SIGMGR_SPLIT_ENABLED` | non (`no`) | `yes` : **envoi séparé** d'un message qui mélange collègues et destinataires extérieurs, chacun reçoit sa signature (voir section 4 bis). `no` (défaut) : signature vers l'extérieur pour tous dès qu'un destinataire est extérieur. Déconseillé pour un premier pilote : si la passerelle s'arrête entre les deux remises, les destinataires extérieurs peuvent recevoir le message deux fois. |
| `SIGMGR_SPLIT_REINJECT_PORT` | non (`10026`) | Écoute locale de Postfix, sans module, qui reçoit la copie destinée à l'extérieur. |
| `SIGMGR_HANDWRITTEN` | non (`replace`) | Signature **tapée à la main** sous la formule de politesse (« Cordialement, » puis nom, titre, téléphone…) : `replace` la remplace par la signature officielle quand c'est clairement une signature (lignes courtes, nom de la personne ou coordonnées ; au moindre doute rien n'est retiré) ; `keep` ne retire jamais rien (la signature officielle est ajoutée en dessous). |
| `SIGMGR_ASSET_BASE_URL` | non | Adresse **https** où sont hébergées les images (logos) choisies sur le PC dans la console, par exemple `https://www.exemple.fr/signatures/` : copiez-y le contenu du dossier `paquet/assets` du kit à chaque publication qui change une image. **Vide** : la passerelle retire ces images des signatures qu'elle ajoute (le reste de la signature est inchangé). Les images déjà en ligne (adresse https dans le modèle) ne sont pas concernées. |
| `SIGMGR_MESSAGE_SIZE_LIMIT` | non | Taille maximale acceptée en octets (50 Mo par défaut). Au-delà de 25 Mo, les messages passent sans signature. |
| `SIGMGR_INET_PROTOCOLS` | non (`ipv4`) | `ipv4`, `ipv6` ou `all`. |

Volumes à conserver : `/var/lib/sigmgr` (politique active, clés DKIM, jeton, secret anti-boucle) et `/var/spool/postfix` (file d'attente : messages en cours de remise).

### 4 bis. Collègues et destinataires extérieurs dans le même message

Quand la console prévoit une signature différente pour les messages internes (« Pour quels messages ? » dans
Destinataires et périodes) et qu'un message est adressé **à la fois** à des collègues et à des personnes extérieures,
la passerelle peut le **livrer en deux exemplaires** si l'envoi séparé est activé (`SIGMGR_SPLIT_ENABLED=yes` ;
**désactivé par défaut**, déconseillé pour un premier pilote : si la passerelle s'arrête juste entre les deux remises,
les destinataires extérieurs peuvent recevoir le message deux fois) :

1. elle prépare l'exemplaire des destinataires extérieurs (signature vers l'extérieur, DKIM) et le remet à une écoute
   locale de Postfix sans module (`127.0.0.1:10026`) ;
2. seulement si cette remise a réussi, elle retire ces destinataires du message d'origine, qui part aux collègues avec
   la **signature interne**.

Les en-têtes ne changent pas (« À », « Cc », identifiant du message) : chacun voit tous les destinataires, et
« Répondre à tous » fonctionne. L'expéditeur garde **un seul exemplaire** dans ses éléments envoyés, tel qu'il l'a écrit.
Si la remise de la copie échoue (écoute absente, erreur, délai dépassé), le message n'est pas séparé : **tout le monde
reçoit la signature vers l'extérieur**, rien n'est perdu ; le journal l'indique (« envoi non séparé », sans aucune
adresse). Un message signé ou chiffré (S/MIME, PGP), un rapport ou une invitation n'est jamais séparé ; un exemplaire
déjà séparé (en-tête `X-SigMgr-Split` de l'installation) ne l'est jamais deux fois. Avec `SIGMGR_SPLIT_ENABLED=yes`, le conteneur crée l'écoute tout seul.

Postfix existant : ajouter dans `master.cf` (puis `postfix reload`) et lancer la passerelle avec `--split-reinject-port 10026`
(ou `SIGMGR_SPLIT_ENABLED=yes scripts/configure-postfix.sh --milter-only`, qui ajoute ces lignes) :

```
127.0.0.1:10026 inet n - n - - smtpd -o smtpd_milters= -o non_smtpd_milters= -o content_filter=
  -o receive_override_options=no_address_mappings -o mynetworks=127.0.0.0/8
  -o smtpd_client_restrictions=permit_mynetworks,reject -o smtpd_tls_security_level=none
```

Limite connue : si la connexion entre Postfix et la passerelle se coupe exactement entre la remise de la copie et le
retrait des destinataires extérieurs (quelques millisecondes ; délais par défaut 4 s pour la copie, 15 s pour le module),
ces destinataires peuvent recevoir le message deux fois. Vérifié avec un vrai Postfix 3.8.6 : un collègue et un
destinataire extérieur reçoivent chacun un seul exemplaire avec sa signature, « À »/« Cc »/identifiant identiques, DKIM
valide sur les deux ; écoute fermée : un seul message, signature vers l'extérieur pour tous.

## 5. Raccorder la plateforme — *à valider en phase pilote*

Principe commun : une **règle** sur la plateforme envoie le courrier sortant des utilisateurs vers la passerelle **en ajoutant l'en-tête `X-SigMgr-Token: <jeton>`**, **sauf** si le message porte déjà l'en-tête `X-SigMgr-Processed` (message déjà traité, évite les boucles). Détails et sources : `docs/adr/ADR-012-connecteurs-par-plateforme.md`.

**Ordre conseillé** : passerelle installée → DNS DKIM publié et visible → règle activée sur un **groupe pilote** → généralisation. Contournement d'urgence : **désactiver la règle** (le courrier repart directement, sans signature imposée).

- **Microsoft 365** (`SIGMGR_DELIVERY=relay`, `SIGMGR_RELAYHOST=[<tenant>.mail.protection.outlook.com]:25`) : connecteur sortant vers la passerelle (TLS, vérification du nom) ; règle de flux « rediriger vers ce connecteur » + « définir l'en-tête `X-SigMgr-Token` », sauf si `X-SigMgr-Processed` est présent ; connecteur entrant identifié par le certificat de la passerelle pour le retour. `SIGMGR_ALLOWED_NETWORKS` = plages d'émission d'Exchange Online publiées par Microsoft (partagées par tous ses clients : le jeton est indispensable).
- **Google Workspace** (`SIGMGR_DELIVERY=direct`) : règle de routage « changer d'itinéraire » vers la passerelle, avec ajout d'un en-tête personnalisé (possibilité à confirmer, Q-I19) ; la passerelle remet elle-même les messages : DKIM et SPF obligatoires (section 7). Google déconseille de renvoyer ce courrier vers son relais SMTP.
- **Exchange Server** : connecteur d'envoi vers la passerelle (hôte actif) + règle de transport « définir l'en-tête ». Retour (`relay`) vers Exchange ou remise directe.
- **Autre serveur SMTP** : relais vers la passerelle et ajout de l'en-tête par le serveur émetteur ; si ses adresses ne sont partagées avec personne, `SIGMGR_REQUIRE_TOKEN=no` est acceptable.

## 6. Sécurité : pourquoi un jeton de soumission

Les adresses d'émission de Microsoft 365 et de Google sont **communes à tous leurs clients**. Filtrer par adresse IP ne suffit donc pas : sans autre contrôle, un autre client de la même plateforme pourrait faire relayer par votre passerelle du courrier au nom de votre domaine, et la passerelle le **signerait en DKIM** avec votre clé (THREAT_MODEL T-33).

- La règle de votre plateforme ajoute un en-tête secret ; la passerelle le vérifie (comparaison en temps constant) **avant tout traitement**. Sans jeton valide : refus `550 5.7.1`, rien n'est signé ni délivré.
- Le jeton est **retiré** du message par la passerelle et, si elle est arrêtée, par Postfix en sortie : il ne parvient jamais aux destinataires.
- Le jeton se régénère en supprimant `/var/lib/sigmgr/submission.token` puis en redémarrant le conteneur ; il faut alors mettre à jour la règle de la plateforme (interruption à planifier).
- **Risque résiduel** (R-23) : pendant un arrêt du module, Postfix relaie sans contrôle du jeton (fail-open) — les filtres d'adresses et de domaines expéditeurs restent actifs, et rien n'est signé en DKIM. La sonde de santé passe alors à `unhealthy` : à superviser.

Autres protections : compte de service sans privilèges pour le module, clés DKIM lisibles par lui seul (mode 600), valeurs de configuration validées (aucune injection de paramètre Postfix), image de base épinglée par empreinte.

## 7. DKIM, SPF, DMARC

Dès qu'elle modifie un message, la passerelle **invalide** la signature DKIM éventuelle de la plateforme ; elle signe donc le message final avec la clé du domaine (rsa-sha256, relaxed/relaxed, en-tête inséré avant toute autre signature).

**Chaque domaine expéditeur doit avoir sa clé** (`SIGMGR_DKIM_DOMAINS`, ou celle d'un domaine parent) : si DKIM est activé et qu'aucune clé ne convient, ou si la clé est inutilisable, la passerelle **n'ajoute pas** la signature et laisse le message intact (journal : « signature DKIM impossible »), plutôt que de le remettre modifié sans DKIM valide.

- **Publier la clé** : `sigmgr dkim-records` affiche le nom (`<sélecteur>._domainkey.exemple.fr`) et la valeur TXT. Vérifier la publication :
  ```bash
  dig +short TXT sigmgr-202611-ab12._domainkey.exemple.fr
  ```
- **Rotation** (tous les 6 à 12 mois) sans interruption :
  ```bash
  docker exec sigmgr-gateway sigmgr dkim-keygen exemple.fr --rotate
  ```
  publier le nouvel enregistrement, attendre qu'il soit visible, puis :
  ```bash
  docker exec sigmgr-gateway sigmgr dkim-activate exemple.fr
  ```
  L'ancienne clé est rangée (`retired/`) : laisser son enregistrement DNS publié quelques jours.
- **Reprise d'une clé existante** (autre outil) : copier le fichier PEM dans `/var/lib/sigmgr/dkim/<domaine>/<sélecteur>.pem` (propriétaire `sigmgr`, mode 600) ; il est pris en compte en 10 s. Clés de 2048 bits minimum.
- **Sous-domaines** : un expéditeur `@paris.exemple.fr` est signé avec la clé de `exemple.fr` (alignement DMARC relâché).
- **Sécurité de délivrance** : si la clé d'un domaine est illisible ou trop faible, les messages de ce domaine passent **sans modification** (la signature DKIM de la plateforme reste valide) et l'événement est journalisé en `critical`.
- **SPF** : en remise directe, ajouter les adresses de la passerelle au SPF du domaine. En mode relais, inutile (la plateforme remet le message).
- **DMARC** : la signature DKIM est alignée sur le domaine de l'expéditeur.

## 8. Exploitation

- **Journaux** : `docker logs sigmgr-gateway` — une ligne JSON par événement (`event`, `outcome`, `ms`, `pub` = version de publication, `queue` = identifiant Postfix). **Aucune adresse ni aucun contenu de message** n'est journalisé par le module.
- **Résultats à surveiller** : `FailOpen` (budget dépassé, erreur interne), `RejectedUnauthorized` (jeton absent : règle mal configurée ou tentative de relais), `SkippedDkimFailure`, événements `critical`.
- **Sonde de santé** : `healthy` si Postfix tourne **et** si le module écoute. Le module arrêté est relancé automatiquement en 2 s.
- **Mise à jour** : extraire le nouveau paquet, reconstruire l'image, `docker compose up -d` — les volumes sont conservés.
- **Sauvegarde** : le volume `/var/lib/sigmgr` (clés DKIM, jeton, secret anti-boucle). Le perdre impose de republier le DNS DKIM et de reconfigurer le jeton.
- **Haute disponibilité** (2 instances derrière la plateforme) : le **secret anti-boucle** et le **jeton** doivent être identiques sur les deux instances — fournissez-les en secrets Docker (`/run/secrets/sigmgr-gateway-secret`, 32 octets aléatoires ; `/run/secrets/sigmgr-submission-token`), ils priment alors sur ceux du volume. Chaque instance garde **sa propre clé DKIM** (sélecteur différent, deux enregistrements DNS).

## 9. Postfix existant (sans conteneur) — *non testé sous systemd à ce stade*

Pour brancher le module sur un Postfix déjà en place :

1. Créer le compte : `useradd --system --home-dir /var/lib/sigmgr --shell /usr/sbin/nologin sigmgr`.
2. Copier `bin/sigmgr-gateway` dans `/opt/sigmgr/bin/`, la clé publique de la console dans `/etc/sigmgr/trusted-key.json`, `systemd/sigmgr-gateway.env.exemple` en `/etc/sigmgr/sigmgr-gateway.env` (mode 600) et `systemd/sigmgr-gateway.service` dans `/etc/systemd/system/`.
3. `systemctl enable --now sigmgr-gateway`, puis brancher le module (il passe en tête des milters existants) :
   ```bash
   sudo scripts/configure-postfix.sh --milter-only
   ```
   ```bash
   sudo postfix reload
   ```
4. Si un signataire DKIM existe déjà (OpenDKIM…), il doit rester **après** le module. Vérifier aussi que Postfix ne réécrit pas les en-têtes après signature (`local_header_rewrite_clients`) et que `smtp_line_length_limit` vaut 998 (sinon, lancer le module avec `--smtp-line-length-limit <valeur>` : la signature DKIM tient compte de la coupure des lignes longues par Postfix).
5. Les commandes d'exploitation s'exécutent avec `sudo -u sigmgr /opt/sigmgr/bin/sigmgr-gateway <commande> --store /var/lib/sigmgr …`.

## 10. Dépannage

| Symptôme | Cause probable |
|---|---|
| Le conteneur s'arrête au démarrage | Paramètre manquant ou refusé : lire la dernière ligne de `docker logs`. |
| `550 5.7.1 Relay denied: missing or invalid submission token` | La règle de la plateforme n'ajoute pas l'en-tête, ou le jeton a changé. |
| `Sender address rejected` / `Client host rejected` | Domaine expéditeur absent de `SIGMGR_SENDER_DOMAINS` / adresse absente de `SIGMGR_ALLOWED_NETWORKS`. |
| Messages délivrés sans signature | Module arrêté (sonde `unhealthy`), expéditeur sans signature attribuée, destinataires tous internes, message protégé (S/MIME…) ou trop volumineux : voir `outcome` dans le journal. |
| DKIM en échec chez le destinataire | Enregistrement DNS absent ou différent de `sigmgr dkim-records` ; réécriture du message après la passerelle (autre filtre). |
| `aucune politique active` | Aucune publication importée : `sigmgr import`. |

## Ce qui est vérifié automatiquement (à chaque modification, en CI)

- **Postfix réel de la machine** (`tools/gateway-e2e.sh`, 21 vérifications) : signature, restauration, pièces jointes intactes, S/MIME intact, DKIM vérifié par une implémentation indépendante (dkimpy), refus sans jeton, jeton jamais délivré, passerelle arrêtée ou bloquée → messages délivrés, 300 messages en charge (p50 ≈ 2 ms par message).
- **Image conteneur construite depuis le paquet** (`tools/gateway-container.sh`) : configuration fermée par défaut (5 refus), compte de service, import, jeton, DKIM créé au démarrage et vérifié, refus d'un domaine expéditeur étranger, relance automatique du module (fail-open pendant la relance), persistance après redémarrage, sonde de santé, arrêt propre, seconde instance avec secrets partagés.

Pas encore vérifié : raccordement réel à Microsoft 365 / Google / Exchange, endurance 72 h, charge réelle, unité systemd.
