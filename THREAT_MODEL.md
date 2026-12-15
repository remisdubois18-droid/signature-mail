# Modèle de menaces (STRIDE) — version initiale

- **Statut** : v0.1, établi sur l'architecture **proposée** (avant POC). À réviser à chaque porte (G1, G3) et avant release.
- **Méthode** : STRIDE par composant et par flux, avec mesures et risque résiduel.

## 1. Actifs

| Actif | Pourquoi il compte |
|---|---|
| A1 Flux de messagerie | Disponibilité critique : notre produit ne doit jamais le bloquer |
| A2 Clé privée de publication | Qui la détient peut faire insérer n'importe quel contenu dans tous les mails sortants |
| A3 Modèles et règles publiés | Contenu diffusé à tous les destinataires externes (image, mentions légales) |
| A4 Données personnelles synchronisées (AD) | RGPD |
| A5 Comptes et rôles d'administration | Point d'entrée vers A2/A3 |
| A6 Binaires agent / connecteur / installateurs | Exécutés dans Exchange et sur tous les postes |
| A7 Journal d'audit | Preuve et traçabilité |

## 2. Frontières de confiance

```
[Postes utilisateurs] --HTTPS+Kerberos--> [Serveur central] --LDAPS--> [AD]
        |                                     |  \--SQL--> [Base]
        | (Outlook/OWA)                       |
        v                                     v  HTTPS (pull de paquets signés)
[Exchange : service Transport + agent] <-- [Service de synchro local]
        |
        v
  [Internet / destinataires]
```

TB1 poste ↔ serveur central · TB2 serveur central ↔ AD · TB3 serveur central ↔ base · TB4 serveur central ↔ serveurs Exchange · TB5 Exchange ↔ Internet · TB6 navigateur admin ↔ serveur central.

## 3. Menaces

| ID | Menace (STRIDE) | Composant | Mesures prévues | Risque résiduel |
|---|---|---|---|---|
| T-01 | **E/S** Compromission d'un compte administrateur | Console | SSO Kerberos (pas de mot de passe applicatif), rôles minimaux, actions sensibles (publication, rôles, clés) auditées avec avant/après, alertes sur changement de rôle, option de double validation (V1.x) | Moyen : un admin compromis peut publier un contenu malveillant (limité aux balises autorisées) |
| T-02 | **T** Modèle malveillant (phishing, lien piégé) publié par un utilisateur légitime | Éditeur | Sanitization stricte en liste blanche, schémas d'URL autorisés (`https`, `mailto`, `tel`), pas de JS/formulaires/iframes/CSS externes, journal avant/après, aperçu obligatoire avant publication | Moyen (risque métier, pas technique) |
| T-03 | **T/E** XSS dans la console via contenu de modèle ou attribut AD | Console | Rendu des aperçus dans une iframe `sandbox` sans scripts, CSP stricte, encodage systématique, attributs AD traités comme non fiables | Faible |
| T-04 | **T** Injection HTML via attribut AD (`title` = `<script>` ou lien) | Moteur de rendu | Toutes les valeurs AD échappées ; les liens construits uniquement depuis des champs typés et validés (téléphone, e-mail) | Faible |
| T-05 | **I/E** Vol de la clé privée de publication | Serveur central | Clé CNG non exportable dans le magasin de certificats (option TPM/HSM), ACL au compte de service, jamais en base ni en fichier ; séquestre hors ligne chiffré ; procédure de rotation/révocation | Moyen (dépend du durcissement du serveur client) |
| T-06 | **T** Falsification / rejeu d'un paquet de configuration | Agent, connecteur | Signature ECDSA, `installationId`, versions monotones, hachage par fichier, re-vérification au chargement (ADR-006) | Faible |
| T-07 | **D** Paquet valide mais pathologique (énorme, 1 M d'entrées) provoquant lenteur dans Exchange | Agent | Limites de taille vérifiées avant activation, chargement hors chemin chaud, budget temps par message, fail-open | Faible |
| T-08 | **T** Contournement : l'utilisateur supprime la signature et conserve le marqueur | Agent | Validité = empreinte attendue, pas présence du marqueur (ADR-004) | Faible |
| T-09 | **S** Spoofing du marqueur (copie d'un marqueur/jeton d'un autre message ou d'un autre utilisateur) | Agent | Empreintes liées à l'adresse d'expédition ; « mauvais expéditeur » → remplacement | Faible |
| T-10 | **D** Exception / boucle / fuite mémoire dans l'agent bloquant le transport | Agent | Agent minimal, try/catch global, budget temps, fail-open, compteur d'échecs → auto-désactivation logique, endurance 72 h, procédure de désactivation immédiate (`Disable-TransportAgent`) | Moyen tant que POC 4 non fait |
| T-11 | **E** Serveur Exchange compromis | Agent | Hors de notre contrôle ; l'agent ne détient aucun secret (clé publique uniquement) → la compromission d'Exchange ne permet pas de signer de paquets | Faible pour nous |
| T-12 | **T/I** Connecteur Outlook compromis / poste compromis | Connecteur | Le connecteur ne reçoit que la tranche de l'utilisateur ; aucun secret partagé ; l'enforcement Exchange ne fait pas confiance au client | Faible |
| T-13 | **T/I** AD malveillant ou compromis (attributs piégés, faux groupes de rôles) | Synchro AD | LDAPS avec validation de certificat, compte de lecture à droits minimaux, échappement, alerte sur variation massive (ex. > 10 % des profils modifiés), groupes de rôles explicitement configurés | Moyen (AD compromis = domaine compromis) |
| T-14 | **T** Supply-chain : dépendance compromise | Build | Lockfiles, hachages, sources de paquets fixées, SCA, SBOM, revue des mises à jour, builds reproductibles autant que possible | Moyen |
| T-15 | **T** Paquet de mise à jour / installateur falsifié | Installateurs | Signature Authenticode, checksums SHA-256 publiés, vérification avant installation | Faible si certificat de signature protégé (Q-I07) |
| T-16 | **E** Privilèges excessifs des comptes de service | Tous | Compte de service AD en lecture seule ; rôle Exchange minimal pour OWA (rôle personnalisé) ; agent sans compte dédié (s'exécute dans le service Transport) ; gMSA lorsque possible | Moyen (rôle OWA à qualifier) |
| T-17 | **I** Fuite de données personnelles (logs, exports, sauvegardes) | Tous | Pas de corps de mail ni PJ ni destinataires dans les logs ; identifiants techniques ; sauvegardes chiffrées ; rétention configurable | Faible |
| T-18 | **I** Tracking des destinataires via images hébergées | Serveur images | Pas de journalisation IP/UA par défaut sur la route images, pas d'URL individualisée par destinataire, mode images embarquées disponible | Faible |
| T-19 | **R** Répudiation d'une publication | Audit | Journal chaîné (hachage du précédent), export périodique hors serveur (syslog / Event Log), horodatage | Faible |
| T-20 | **T** CSRF / clickjacking sur la console | Console | Jeton anti-CSRF, cookies `SameSite=Strict`, `frame-ancestors 'none'` | Faible |
| T-21 | **T** Upload d'image malveillante (polyglotte, SVG avec script, zip bomb) | Assets | Liste blanche PNG/JPEG/GIF, **pas de SVG** en V1, ré-encodage côté serveur, limites de taille/dimensions, nom de fichier = hachage | Faible |
| T-22 | **S** SSRF via URL d'image ou de lien | Serveur | Le serveur ne télécharge jamais une URL fournie par l'utilisateur en V1 | Faible |
| T-23 | **D** Indisponibilité du serveur central | Serveur | Hors chemin critique : agents et connecteurs fonctionnent sur la dernière config valide (§6, §67) | Faible |
| T-24 | **T** Modification de messages signés/chiffrés cassant la protection | Agent | Détection S/MIME (`multipart/signed`, `application/pkcs7-mime`), IRM, et abstention + journal | Faible |

## 4. Points ouverts

- Rôle Exchange minimal pour publier les signatures OWA (à déterminer en POC 3).
- Protection de la clé privée sur des serveurs clients mal durcis : proposer TPM par défaut ?
- Faut-il une double validation obligatoire de la publication (rôle Valideur) dès la V1 pour réduire T-01/T-02 ? (cf. Q-N05)

## 5. Révision 2026-11-17 — passerelle de signature et connecteurs multi-plateformes (ADR-010)

Nouveaux actifs : **A8** passerelle (voit en clair tout le courrier sortant), **A9** identifiants des connecteurs (compte de service Google avec délégation au niveau du domaine, application Entra ID, compte LDAP).

| ID | Menace (STRIDE) | Composant | Mesures prévues | Risque résiduel |
|---|---|---|---|---|
| T-25 | **I** Compromission de la passerelle = lecture de tout le courrier sortant | Passerelle | Surface minimale (MTA + module, aucun service d'administration exposé), images signées, durcissement, aucune persistance du contenu (traitement en mémoire, file du MTA chiffrée au repos si possible), mises à jour de sécurité du MTA suivies | **Élevé par nature** : à expliciter au client (même niveau de confiance qu'un relais anti-spam) |
| T-26 | **E/T** Relais ouvert : la passerelle exposée sur Internet relaie du courrier pour des tiers | Passerelle | **Fait** : configuration fermée par défaut (démarrage refusé sans réseaux autorisés, sans domaines expéditeurs, avec un réseau `/0` ou une valeur invalide) ; Postfix n'accepte que les réseaux autorisés **et** les domaines expéditeurs du client ; jeton de soumission (T-33). Testé en CI (image conteneur) | Faible |
| T-27 | **S** Contournement de la passerelle en forgeant l'en-tête anti-boucle | Routage plateforme | En-tête anti-boucle **authentifié** (valeur signée par la passerelle, non devinable) ou condition sur le connecteur d'entrée plutôt que sur un en-tête seul ; retrait des en-têtes de contrôle reçus de l'extérieur | Moyen → à qualifier par plateforme (POC G2–G5) |
| T-28 | **D** Passerelle indisponible ⇒ courrier sortant en file | Passerelle | ≥ 2 instances, supervision, contournement d'urgence documenté et testé (< 5 min) | Moyen (retard possible, pas de perte) |
| T-29 | **T** Rupture DKIM / DMARC par modification du message | Passerelle | **Fait** : signature DKIM du message final par la passerelle (RFC 6376), vérifiée par deux implémentations indépendantes ; si la signature est impossible pour un domaine qui l'attend, le message passe **intact** (la signature amont reste valide). Reste : tests DMARC réels (POC G2/G3) | Faible si respecté |
| T-30 | **E/I** Vol des identifiants des connecteurs (délégation Google à tout le domaine, application Graph) | Serveur central | Portées minimales (paramètres de messagerie uniquement, lecture d'annuaire), secrets chiffrés, rotation, certificats plutôt que secrets pour Entra ID, alerte sur usage anormal | Moyen (une délégation Google est puissante par nature) |
| T-31 | **T** Injection via le complément Outlook (hébergé par le serveur central) | Complément | Fichiers statiques signés/intègres, CSP stricte, pas de contenu dynamique non échappé, HTTPS obligatoire | Faible |
| T-32 | **D** Message pathologique (MIME malformé, profondeur excessive, très gros corps) bloquant le module | Passerelle | Limites de taille/profondeur, budget temps, fail-open ; **fuzzing MIME en CI** (2 000 messages mutés à graine fixe, 5 000 niveaux d'imbrication, 5 000 parties, 20 000 en-têtes : ni blocage ni plantage, 18/11) | Faible |

### Révision 2026-11-17 (soir) — DKIM et paquet de la passerelle

| ID | Menace (STRIDE) | Composant | Mesures | Risque résiduel |
|---|---|---|---|---|
| T-33 | **S/E** Relais par un **autre client de la même plateforme** : les plages IP de Microsoft 365 et de Google sont partagées ; un tiers y relaie du courrier au nom du domaine du client, que la passerelle **signe en DKIM** et que le SPF couvre (usurpation amplifiée) | Passerelle | **Fait** : jeton de soumission secret ajouté en en-tête par la règle de la plateforme, vérifié en temps constant avant tout traitement (y compris message trop volumineux) ; sinon 550 5.7.1, rien n'est signé ; filtres Postfix sur réseaux et domaines expéditeurs ; mode relais (retour vers la plateforme) sans IP de passerelle dans le SPF | **Moyen** : pendant un arrêt du module (fail-open), le jeton n'est pas contrôlé — rien n'est signé, filtres Postfix actifs (R-23). Piste : service de politique Postfix à défaut « refus temporaire » pour l'autorisation seule |
| T-34 | **I/S** Vol d'une clé privée DKIM ⇒ usurpation du domaine | Passerelle | Clé par instance (jamais copiée), fichier 600 du compte de service, jamais journalisée ni exportée par le produit, rotation sans interruption (`--rotate` / `dkim-activate`), retrait DNS en cas de compromission | Moyen (dépend du durcissement du serveur, T-25) |
| T-35 | **I** Fuite du jeton de soumission (destinataires, journaux) | Passerelle | Retiré par le module et, s'il est arrêté, par Postfix en sortie (`smtp_header_checks`) ; jamais journalisé ; vérifié absent des 340 messages du test de bout en bout ; régénération documentée | Faible |

### Révision 2026-11-18 — agent Outlook classique (CR-001)

| ID | Menace (STRIDE) | Composant | Mesures | Risque résiduel |
|---|---|---|---|---|
| T-36 | **S/T** Fausse console poussant une signature malveillante (lien piégé, faux texte) vers les postes | Agent | Publications **signées** (ECDSA P-256), installation et version vérifiées ; clé épinglée au premier contact, toute autre clé refusée (testé : console étrangère → publication refusée, l'ancienne reste appliquée) | Moyen en mode démonstration (confiance au premier contact) ; faible en déploiement réel où la clé est fournie à l'installation (MSI/GPO) |
| T-37 | **T/D** Points d'entrée « agent » de la console utilisés par un autre programme du poste | Console | Écoute locale uniquement (127.0.0.1, contrôle de l'en-tête Host), en-tête anti-CSRF, identifiant et champs validés et tronqués, 5 000 postes et 50 comptes au plus | Faible (mode poste) ; authentification des agents à prévoir pour le serveur central |
| T-38 | **T** L'agent modifie les réglages Outlook de l'utilisateur | Agent | Seuls ses propres fichiers (« Signature Manager* ») et les deux valeurs de signature par défaut sont écrits ; valeurs d'origine sauvegardées et rétablies à la désinstallation (testé) ; aucune autre signature effacée | Faible |

### Révision 2026-11-18 (soir) — images choisies sur le PC

| ID | Menace (STRIDE) | Composant | Mesures | Risque résiduel |
|---|---|---|---|---|
| T-39 | **T/E** Fichier piégé envoyé comme « image » (SVG avec script, HTML déguisé, fichier énorme) puis affiché par la console ou diffusé aux postes | Console | Seuls PNG, JPEG et GIF sont acceptés, **d'après le contenu** (l'extension et le type annoncés sont ignorés) ; 1 Mo au plus, lecture bornée ; nom = empreinte SHA-256 du contenu (aucun nom choisi par l'utilisateur, pas de traversée de répertoire) ; servies avec le bon type et `nosniff` ; envoi soumis à l'en-tête anti-CSRF (testé) | Faible |
| T-43 | **D/T** Contrôle à l'envoi de l'agent : blocage ou altération des envois, signature ajoutée deux fois | Agent | Hors du processus d'Outlook ; jamais d'annulation d'envoi ; toute erreur ⇒ message envoyé tel quel (journalisé) ; présence reconnue avec tolérance (70 % des lignes, hors historique) pour ne jamais doubler ; mêmes règles prudentes que la passerelle pour remplacer une signature personnelle ; lecture seule de l'état local, sans réseau pendant l'envoi | Faible ; comportement réel d'Outlook 2019 **à confirmer** sur poste |
| T-42 | **T/D** Mode strict de l'agent : perte des signatures personnelles de l'utilisateur, ou réglage activé par un tiers | Agent, console | Déplacement uniquement (jamais d'effacement), dossier de mise de côté hors du dossier de l'agent, noté avant le déplacement, restauration sans écrasement (testé : désactivation, désinstallation, nom repris) ; rien n'est masqué tant qu'aucune signature officielle n'est installée ; réglage local de la console (anti-CSRF, 127.0.0.1) — à signer avec la publication pour le serveur central | Faible |
| T-41 | **T** Remplacement d'une signature personnelle (tapée à la main ou choisie dans Outlook) qui retire à tort du contenu du message (ex. « Cordialement, Alice — rappelez-moi au 06… ») | Passerelle | Signature choisie dans Outlook : repère `_MailAutoSig` unique dans tout le message (pas celui d'un message cité), 25 lignes et 2 500 caractères au plus. Signature tapée : conditions cumulatives et prudentes (formule seule sur sa ligne parmi les dernières lignes avant l'historique, 1 à 8 lignes courtes, 400 caractères au plus, ni question, ni « PS », ni phrase, nom ou coordonnées) ; historique jamais touché ; formule conservée ; balises rééquilibrées ; désactivable (`SIGMGR_HANDWRITTEN=keep`) ; 18 cas testés dont 8 cas de doute où rien n'est retiré | Faible à moyen (heuristique) : à mesurer sur un corpus réel en phase pilote |
| T-40 | **I** Image hébergée chez un tiers pour la passerelle (`SIGMGR_ASSET_BASE_URL`) : suivi de lecture des messages par le serveur d'hébergement | Passerelle | Adresse **https** obligatoire, choisie par le client (son propre site) ; sans adresse, les images du PC sont **retirées** des signatures ajoutées par la passerelle (jamais de lien cassé) ; côté Outlook, l'image est intégrée au message (aucun chargement externe) | Faible (choix du client, documenté) |

### Révision 2026-11-19 — lot 1, offre « PC uniquement » (six chantiers fusionnés)

Menaces apportées par les chantiers du lot 1, numérotées à la fusion (numéros d'origine des rapports `docs/chantiers/*.md` : B « T-B1…6 » → T-54…59, E « T-44…48 » → T-68…72, C « T-C1…6 » → T-73…78, F « T-F1…4 » → T-79…82 ; A et D gardent les leurs). En mode poste (démonstration sur un PC), la console n'écoute que 127.0.0.1 ; en console partagée, toute l'API exige une session administrateur (sauf connexion et points d'entrée des agents, qui exigent le secret du poste).

#### Console partagée et sécurité (chantier A)

| ID | Menace (STRIDE) | Mesures | Risque résiduel |
|---|---|---|---|
| T-44 | **Usurpation** : création du premier compte par un tiers du réseau avant l'administrateur | Code d'installation à usage unique (60 bits), visible seulement à l'installation et dans un dossier réservé aux administrateurs ; limitation des essais par IP ; 409 dès qu'un compte existe | Faible |
| T-45 | **Usurpation** : devinette de mot de passe administrateur | PBKDF2-SHA256 600 000 itérations ; 12 caractères min. ; blocage 15 min après 5 échecs ; 20 échecs/IP/15 min ; journal | Faible ; blocage volontaire d'un compte par un tiers possible (**déni de service ciblé**, déblocage par un autre administrateur) |
| T-46 | **Déni de service** : saturation du processeur par des essais de mot de passe | 4 calculs simultanés max., limitation par IP, réponse 503 si saturé | Moyen depuis de nombreuses IP (réseau interne) |
| T-47 | **Vol de session / CSRF** : cookie volé ou requête forgée depuis un autre site | Cookie `__Host-`, `HttpOnly`, `Secure`, `SameSite=Strict` ; jeton anti-CSRF par session ; contrôle d'origine ; CSP stricte ; expiration 60 min / 12 h ; sessions fermées au changement de mot de passe | Faible |
| T-48 | **Usurpation d'un poste** / enrôlement non autorisé (clé d'enrôlement divulguée, par ex. dans un script GPO lisible) | La clé ne donne que le droit d'enrôler un poste (lire les publications, rendre compte) ; clé régénérable ; secret par poste, seule son empreinte est stockée ; un poste ne peut parler au nom d'un autre ; révocation ; journal des enrôlements | Moyen : qui détient la clé peut lire les signatures publiées (données de l'annuaire déjà visibles dans les e-mails) et créer de faux postes dans la liste |
| T-49 | **Interception** (homme du milieu) entre l'agent et la console | HTTPS ; empreinte épinglée ou certificat reconnu par Windows ; installation refusée si l'empreinte ne correspond pas ; paquets signés (clé épinglée) : un intercepteur ne peut pas injecter de signature | Faible ; avec un certificat d'entreprise, une autorité compromise permettrait de lire le trafic (pas d'injecter) |
| T-50 | **Divulgation / falsification** : vol du certificat ou des secrets sur le serveur | DPAPI machine ; dossier restreint (Système, Administrateurs, service) ; compte virtuel sans droits | Un administrateur local du serveur peut tout lire (par nature) |
| T-51 | **Divulgation** : vol d'une sauvegarde | Fichiers ZIP dans le dossier restreint ; mots de passe hachés, secrets des postes hachés, clés en DPAPI ; téléchargement réservé aux administrateurs et journalisé | Une sauvegarde copiée ailleurs contient l'annuaire en clair (données personnelles, RGPD) : à stocker de façon protégée (consigne dans l'écran) |
| T-52 | **Falsification** : restauration d'une archive piégée (chemins `../`, archive géante) | Vérification de chaque chemin, taille totale ≤ 4 Go, ≤ 200 000 fichiers, extraction dans un dossier à part, anciennes données conservées ; commande réservée aux administrateurs | Faible |
| T-53 | **DNS rebinding / hôte forgé** contre la console sur le réseau | Liste des noms et adresses acceptés (machine, déclarés, certificat) ; 400 sinon | Faible |

#### Gestion des postes (chantier B)

- **T-54 — Faux comptes rendus d'agent** : n'importe quel programme pouvant joindre la console peut se présenter comme un poste (ou usurper un identifiant connu) et faire croire que tout va bien (« contrôle à l'envoi actif »), masquer une alerte ou en créer. *Atténuation* : mode poste limité à 127.0.0.1 ; en mode serveur, secret propre à chaque poste exigé sur `/api/agent/*` (**chantier A**) ; l'état affiché n'est qu'indicatif, la signature elle-même reste protégée par les paquets signés. *Risque résiduel* : un poste légitime compromis peut mentir sur son propre état.
- **T-55 — Saturation du parc** : présentations en masse avec des identifiants aléatoires jusqu'à la limite de 5 000 postes ⇒ nouveaux postes légitimes refusés ; écritures disque répétées. *Atténuation* : limite de postes, 50 comptes, champs coupés (320 / 40 caractères), historique borné (10), « dernier contact » écrit au plus une fois par minute ; secret par poste (A). *Résiduel* : à compléter par une limitation de débit en mode serveur.
- **T-56 — Injection de formule dans l'export Excel** : un nom de poste ou d'utilisateur fourni par l'agent commençant par `=`, `+`, `-`, `@` serait exécuté par le tableur. *Atténuation* : apostrophe ajoutée devant ces cellules, guillemets échappés (testé avec un poste « =CMD-PC »).
- **T-57 — Contenu fourni par l'agent affiché dans la console** (nom de poste, comptes, messages, raison du contrôle) : *atténuation* : affichage par `textContent` uniquement (aucun `innerHTML`), états normalisés (statut inconnu → « Erreur », état de contrôle hors liste ignoré), longueurs bornées.
- **T-58 — Mode strict désactivé par un changement d'annuaire** : une personne déplacée dans un groupe « non imposé » (saisie ou synchronisation AD) perd le mode strict sans action visible. *Atténuation* : « imposé » l'emporte en cas de conflit ; la raison est affichée pour chaque poste (« groupe « … » ») ; *résiduel* : pas d'audit des réglages avant le chantier A.
- **T-59 — Inventaire du parc exposé** : `/api/agents` révèle noms de PC, identifiants Windows et adresses. *Atténuation* : mode poste local ; en mode serveur, réservé aux administrateurs connectés (chantier A, protection des points d'entrée) ; retrait d'un poste protégé par l'en-tête anti-CSRF (testé).

#### Éditeur et modèles (chantier C)

- **T-73 — Images distantes (bannière, icônes en https)** : chaque ouverture du message par le destinataire peut
  charger l'image depuis le serveur distant (suivi, adresse IP), et le contenu distant peut changer après publication.
  *Mesures* : https seulement, image du PC (embarquée dans la publication) proposée en premier ; *reste* : choix de
  l'administrateur, à expliquer dans le guide.
- **T-74 — Lien de bannière / réseau trompeur** (administrateur malveillant ou compte administrateur volé) :
  redirection de tous les destinataires vers un site d'hameçonnage. *Mesures* : liens http(s) seulement, adresse
  visible dans la version texte et dans l'éditeur, modification réservée aux administrateurs (chantier A),
  historique des publications (chantier E). *Reste* : `http://` encore accepté pour les liens (comme le bloc Liens).
- **T-75 — Miniatures de la liste** : le HTML de chaque modèle est affiché dans des iframes `sandbox` sans
  `allow-scripts` ; il provient du moteur (valeurs échappées) ou du mode expert (assaini par `ExpertHtml`). Aucune
  insertion par `innerHTML` dans la console.
- **T-76 — Données personnelles dans `/api/templates/overview`** : les miniatures contiennent les informations d'une
  personne réelle de l'annuaire (comme l'aperçu existant). Le point d'entrée doit être protégé comme le reste de
  `/api` en mode serveur (chantier A) ; en mode poste il n'écoute que `127.0.0.1`.
- **T-77 — Saturation par un modèle énorme** : `PUT /api/templates/{id}` refuse désormais un modèle hors limites dures
  (blocs, longueur du HTML expert) au lieu de l'écrire ; l'évaluation de `/overview` est linéaire (personnes ×
  modèles, une seule miniature par modèle).
- **T-78 — Anti-CSRF** : les nouveaux points d'entrée en écriture (`PUT …/name`) passent par le contrôle
  d'en-tête existant (testé : refus sans en-tête).

#### Annuaire et Active Directory (chantier D)

| N° | Menace | Composant | Contre-mesures | Risque résiduel |
|---|---|---|---|---|
| T-60 | **I** Vol du mot de passe du compte de lecture AD (fichier, sauvegarde, réponse de l'API, journal) | Console | DPAPI (Windows) ou fichier 600 ; jamais dans `ad-settings.json`, jamais renvoyé (`adPasswordSet` seulement), jamais journalisé ; champ `type=password` vidé après enregistrement (testé) ; compte de lecture sans droit d'écriture recommandé | Faible ; hors Windows le fichier n'est protégé que par les droits (démonstration) |
| T-61 | **I/S** Détournement du mot de passe vers un serveur LDAP piégé (changement de serveur dans les réglages ou dans le test de connexion) | Console | Mot de passe effacé si serveur / port / protection / compte changent sans ressaisie ; test : mot de passe enregistré envoyé seulement au même serveur et compte (testé) ; anti-CSRF | Faible |
| T-62 | **I** Interception de l'identification LDAP sur le réseau | Console ↔ AD | LDAPS par défaut ; StartTLS avec identification anonyme d'abord hors Windows ; « sans TLS » : Negotiate signé et chiffré sous Windows, refusé ailleurs (sauf machine locale) ; validation du certificat par le système, empreinte facultative | Faible (🟡 chemins Windows non exécutés ici) |
| T-63 | **T/D** Synchronisation qui désactive massivement les personnes (filtre erroné, AD vide, compte sans droits) ⇒ plus de signatures | Console | Aperçu avant validation ; confirmation explicite si AD vide ou > max(3, 10 %) désactivations ; la synchronisation automatique n'applique pas et l'écrit dans l'historique ; désactivation jamais suppression (testé contre OpenLDAP) | Faible |
| T-64 | **T** Données d'annuaire hostiles (valeurs géantes, caractères de contrôle, HTML) injectées dans les signatures ou la console | Console | Valeurs nettoyées (une ligne, sans caractère de contrôle, 256 caractères au plus) ; affichage par `textContent` uniquement ; rendu des signatures déjà échappé (chantier C) ; plafonds de volume | Faible |
| T-65 | **T** Injection de formules dans l'export CSV ouvert dans Excel | Console | Préfixe `'` pour `=`, `@`, `+`/`-` hors numéros de téléphone ; retiré à l'import (testé) | Faible |
| T-66 | **I/D** Utilisation du bouton « Tester la connexion » pour sonder le réseau interne (serveur et port quelconques) | Console | Réservé à l'administrateur (anti-CSRF, authentification du chantier A en mode serveur) ; messages d'erreur génériques en français (aucun texte du serveur distant renvoyé) ; délai 5 à 300 s | Faible |
| T-67 | **T** Écrasement de modifications concurrentes (aperçu validé après un changement de l'annuaire) | Console | Empreinte de l'annuaire au moment de l'aperçu vérifiée à la validation ; jeton à usage unique, 30 min (testé) | Faible |

#### Règles et publications (chantier E)

- **T-68 — Injection de formules dans l'export tableur** : un nom de règle, de personne ou de modèle commençant par `=`, `+`, `-`, `@` ou tabulation serait exécuté par Excel. Parade : cellule préfixée d'une apostrophe, entourée de guillemets, retours à la ligne neutralisés (test `Export_qui_recoit_quoi_pour_excel_protege_contre_les_formules`).
- **T-69 — Retour arrière détourné** (republier volontairement ou par erreur un contenu périmé, ou des sources modifiées sur le disque) : action réservée à la console (locale ; authentifiée en mode serveur via le chantier A), en-tête anti-CSRF, confirmation explicite, nouvelle version tracée « Retour à la version X », historique conservé et retour inverse possible, brouillon remplacé sauvegardé. Les sources sur disque relèvent de la même frontière de confiance que `rules.json` / `templates.json`. L'anti-retour en arrière des postes (version strictement croissante) est préservé.
- **T-70 — Données personnelles dupliquées** : chaque publication conserve une copie de l'annuaire (`source/directory.json`) et, en cas de retour arrière, du brouillon remplacé. Mêmes droits que l'espace de travail ; pas de purge automatique (limite §4).
- **T-71 — Déni de service par entrées volumineuses** (`PUT /api/rules`, `POST /api/rules/coverage`) : limites strictes (500 règles, 200 exceptions, longueurs), corps limité à 5 Mo, calcul linéaire en règles × personnes ; identifiants de règle restreints à des caractères sûrs (pas d'injection dans l'interface ni dans les fichiers).
- **T-72 — Divulgation par les explications** : « Pourquoi » et « Pour qui » révèlent les groupes des personnes ; ces informations sont déjà visibles dans l'annuaire de la console, réservée aux administrateurs.

#### Refonte de l'administration (chantier F)

- **T-79 — Injection par les informations par défaut** dans les signatures : valeurs passées par le même moteur de rendu (échappement) que les champs de l'annuaire ; validation serveur (longueur ≤ 200, aucun caractère de contrôle ; site web sans espace, guillemet ni chevron). Testé.
- **T-80 — Modification des paramètres par un site tiers** (CSRF) : `PUT /api/settings` passe par la même protection (en-tête `X-SigMgr-Csrf`, origine locale) ; testé (403 sans en-tête).
- **T-81 — Décalage volontaire du fuseau** pour avancer ou retarder une signature temporaire : réservé à l'administrateur, liste fermée de fuseaux, visible dans « Modifications non publiées ».
- **T-82 — Stockage du navigateur** : seul un drapeau « premiers pas masqués » est conservé (`localStorage`, aucune donnée personnelle ; tout accès est protégé et facultatif).
- Aucune nouvelle dépendance ; CSP inchangée (le test navigateur importe `core.js` dynamiquement, autorisé par `script-src 'self'`).

Mesures ajoutées à la fusion : retrait d'un poste = retrait de son autorisation en console partagée (T-48, T-54) ; mot de passe du compte de lecture AD protégé par DPAPI **portée machine** en console partagée, comme les autres secrets du service (T-50, T-60).

### Révision 2026-11-20 — console réinstallée, contrôle à l'envoi

- **T-83 — Fausse console reconnue après une réinstallation** (l'agent épingle la clé de publication au premier contact ; une console réinstallée sans sa sauvegarde a une nouvelle clé et recommence au n° 1). En **mode poste** seulement (console sur 127.0.0.1, agent sans enrôlement ni certificat épinglé), l'agent reconnaît la nouvelle clé **si et seulement si** elle est identique à l'identité (installation + clé publique) que la console de cet utilisateur note au démarrage dans son profil (`%LOCALAPPDATA%\SignatureManager\console-identite.json`) : un autre utilisateur du même PC, ou un autre PC, ne peut pas écrire ce fichier. Les anciennes publications sont alors oubliées (le compteur anti-retour repart de zéro pour cette nouvelle console). En **console partagée**, jamais : les publications d'une console dont l'installation ou la clé a changé sont refusées, la signature précédente reste en place, et le poste le signale (alerte « publications refusées » dans l'écran Postes, à corriger en réinstallant l'agent avec la commande de la console). Testé (console du PC reconnue, console étrangère à la même adresse refusée, console partagée refusée et signalée, console plus ancienne sans identifiant).
- **T-84 — Arrêt de l'agent par une erreur d'Outlook** (déni de service du contrôle) : la recherche de l'événement d'envoi n'utilise plus `GetIDsOfNames` (non transmis entre processus : erreur E_NOTIMPL qui arrêtait l'agent) mais parcourt les membres de la bibliothèque de types ; toute erreur du contrôle à l'envoi le rend « indisponible » (signalé à la console) sans arrêter l'agent, et la boucle de l'agent ne s'arrête plus sur une erreur inattendue (journalisée, nouvel essai au cycle suivant). Testé (erreur simulée du contrôle).
- **T-85 — Complément sous la signature personnelle** : l'agent lit la signature que l'utilisateur a écrite dans Outlook (son propre profil, même compte Windows) et la recopie sans l'interpréter dans la signature composée ; elle n'est jamais envoyée à la console ni modifiée. Les images à retirer viennent du paquet signé et vérifié ; leur comparaison est bornée (fichiers de 5 Mo au plus, 200 fichiers, images de 4 millions de pixels au plus, décodeur PNG sans dépendance, erreurs = « pas la même image »). Seuls les fichiers « perso-… » et les images de la console sont écrits dans le dossier de la signature composée (noms contrôlés, pas de chemin). Le contrôle à l'envoi et la passerelle n'enlèvent jamais la signature personnelle d'un complément (ajout seulement). Testé.
- **T-86 — Brouillons et envoi explicite (refonte « agir d'abord »)** : un brouillon (`draft`) n'est ni évalué par le moteur, ni compté dans l'empreinte vérifiée par le bilan, ni conservé dans les sources d'une version, ni envoyé, quel que soit l'utilisateur qui déclenche l'envoi ; seul un envoi qui le nomme (`ready`) le marque prêt, sous le même verrou, et seulement si le jeton du bilan a été calculé avec lui (sinon 409). Les écritures concurrentes de la liste des règles sont refusées sur révision périmée ; les écrans enregistrent une règle à la fois. Un retour arrière garde les brouillons. L'auteur de chaque modification (compte administrateur de la session, côté serveur) est noté sans effet sur les signatures. Testé (deux comptes en console partagée).
- **T-87 — Bannières empilées** : une règle d'ajout n'utilise qu'un modèle « sous la signature de chacun » (refus à l'envoi sinon) ; « aucune signature » ne reçoit jamais d'ajout ; le paquet garde son format (les postes et la passerelle déjà déployés l'appliquent sans changement : complément ou signature complète). Testé jusqu'au poste.

### Révision 2026-11-23 — retirer toutes les images, plusieurs images à la fois

- **T-88 — « Toutes les images » retirées de la signature personnelle** : nouvelle consigne du paquet signé (`removeAllImages`, absente sinon : format inchangé), réservée à un ajout « sous la signature de chacun » (refusée par la validation sinon). Le poste retire de la signature personnelle composée chaque image (`<img>`, image Outlook VML, lien qui n'entoure qu'une image, images en ligne comprises) ; le texte, les liens écrits et la mise en forme sont conservés ; le fichier de la personne n'est jamais modifié et rien n'en est envoyé à la console. Aucune image n'est téléchargée ni interprétée pour ce retrait. Un poste d'une version antérieure ignore la consigne (les images restent en place, le complément s'ajoute dessous) : mettre à jour l'agent avant d'utiliser cette option. Plusieurs images ajoutées à la fois : blocs image ordinaires (colonnes pour « côte à côte »), mêmes contrôles qu'une bannière. Testé jusqu'au poste.

### Révision 2026-11-23 — « Mes coordonnées »

- **T-89 — Coordonnées modifiées depuis le PC de la personne** : la fenêtre est une page de la console (`/moi/`, fichiers statiques) que le programme du PC relaie depuis `127.0.0.1` (port aléatoire) ; le navigateur n'a jamais le secret du PC. Le relais exige un jeton aléatoire à usage unique (URL de lancement, 32 octets, comparaison à temps constant), puis un cookie de session propre à la fenêtre (`HttpOnly; SameSite=Strict`, nom lié au port) ; il vérifie `Host` (anti-rebinding DNS), `Origin` et l'en-tête anti-CSRF, n'écoute que sur la boucle locale (port exclusif), borne les en-têtes (16 Ko) et le corps (64 Ko), ne relaie que `/moi/*` et `/api/agent/coordonnees[/apercu]`, et s'arrête sans signe de vie. Côté console, les routes sont sous `/api/agent` (secret du PC exigé en console partagée ; en mode poste, en-tête `X-SigMgr-Agent`) et n'acceptent que les **comptes Outlook déclarés par ce PC** à son dernier passage : une personne ne voit ni ne modifie la fiche d'une autre. Limite connue : les comptes sont déclarés par le PC (un poste modifié pourrait en déclarer d'autres) ; parade : chaque modification est notée (auteur « … depuis son PC », date, valeur de l'annuaire) et **ne part qu'avec « Envoyer aux PC »**, dont le bilan la montre avec son auteur. Valeurs validées (caractères de contrôle refusés, 100 caractères, numéros et code postal filtrés, adresse e-mail affichée vérifiée) ; l'identité (adresse du compte, groupes, activation) n'est jamais modifiable par la personne. Les corrections locales sont gardées aux synchronisations (AD, fichier) sans affaiblir la synchronisation de l'identité.

### Révision 2026-11-24 — priorité « la plus précise l'emporte », jours de la semaine, boîtes partagées

- **T-90 — Nouvelle priorité et « À décider »** : le choix d'une signature ne dépend plus d'un ordre saisi mais de règles fixes et déterministes (« sans signature » explicite d'abord, puis dates ou jours, puis personne nommée > groupe > tout le personnel, puis choix noté dans « À décider », puis priorité). Un compte « sans signature » (comptes techniques) le reste, même pendant une campagne pour tout le personnel. Les égalités entre groupes sont listées et décidées par un administrateur (action « prioriser », notée avec son auteur, partie seulement avec « Envoyer aux PC », dont le bilan montre l'effet). Changement de comportement pour les espaces existants : une personne nommée ou un groupe passe désormais avant « tout le personnel » quel que soit l'ancien ordre ; le bilan d'envoi liste les personnes qui changent de signature avant tout envoi. Testé.
- **T-91 — Signature selon le jour et « Aujourd'hui je travaille pour… »** : les jours (`days`, jours ISO) et les signatures au choix (`alternatives`, noms `name`) sont de nouveaux champs **facultatifs du paquet signé** ; sans règle de jours, le paquet est identique octet pour octet. Le choix de la personne est purement local (état de l'agent, valable le jour même, oublié le lendemain) et limité aux variantes listées pour son adresse dans le paquet vérifié : elle ne peut ni créer ni modifier une signature, ni en prendre une qui n'est pas prévue pour elle. Les signatures au choix installées dans Outlook portent le préfixe de l'agent et sont retirées à la désinstallation. Un agent d'une version antérieure ignore `days` et applique la période tous les jours : **mettre à jour l'agent** avant d'utiliser les jours de la semaine. La passerelle lit le jour dans le fuseau de la période. Testé (moteur, paquet, passerelle, agent, de la console à l'agent).
- **T-92 — Boîtes partagées** : (1) ajoutée comme compte Outlook, chaque compte reçoit sa propre signature par défaut (valeurs du profil du compte), le réglage commun posé par l'agent est retiré ; la désinstallation rend à chaque compte sa signature d'avant. (2) Choisie dans « De » : à l'envoi, l'agent lit l'adresse d'expédition (`SentOnBehalfOfName`, adresse Exchange, propriété MAPI publique `0x5D02001F`) et remplace **sa propre** signature par celle prévue pour cette adresse dans le paquet vérifié (ou la retire pour « aucune signature ») ; l'historique cité n'est jamais modifié, rien n'est envoyé à la console. La signature de la boîte est un contenu public déjà publié ; le droit d'envoyer « de la part de » reste contrôlé par Exchange. Le crochet d'envoi est désormais actif dès qu'une signature de l'agent est installée (hors mode strict, il ne lit que le compte et « De », pas le corps, sauf pour ce remplacement) ; toute erreur laisse partir le message tel quel. À vérifier sur poste réel (Outlook 2019). Testé hors Outlook (fonction de remplacement, comptes simulés).

### Révision 2026-11-25 — signature des messages internes, envoi séparé par la passerelle

- **T-93 — Messages internes / vers l'extérieur** : un message est interne seulement si **tous** ses destinataires le sont (domaines de l'organisation publiés dans le paquet signé : ceux de l'annuaire + liste des Réglages, validée ; ou utilisateur de l'annuaire Exchange de l'organisation) ; au moindre doute (adresse illisible, plus de 200 destinataires, aucun destinataire), c'est la signature vers l'extérieur : un destinataire extérieur ne reçoit jamais la version interne. Champs du paquet facultatifs (`internalDomains`, `internal`) ; sans règle « messages internes », paquet identique octet pour octet. L'agent lit les destinataires à l'envoi (À, Cc, Cci) seulement pour les comptes concernés, n'en envoie rien à la console et ne fait qu'échanger sa propre signature ; toute erreur laisse partir le message tel quel. Un agent d'une version antérieure ignore `internal` (signature habituelle pour tous). Testé (moteur, paquet, passerelle, agent, de la console à l'agent).
- **T-94 — Envoi séparé par la passerelle** : la copie pour les destinataires extérieurs n'est remise qu'à une écoute **locale** (boucle locale seulement, sans module, `mynetworks` limité à 127.0.0.0/8) avec l'expéditeur d'enveloppe d'origine ; les destinataires extérieurs ne sont retirés de l'original qu'**après** l'acceptation de la copie (sinon, pas de séparation, signature vers l'extérieur pour tous : aucune perte). En-tête anti-boucle propre à l'installation ; messages signés ou chiffrés, rapports et invitations jamais séparés ; DKIM appliqué à chaque exemplaire. Le journal ne contient aucune adresse. Risque résiduel : double remise aux destinataires extérieurs si la session du module est coupée entre l'acceptation de la copie et le retrait des destinataires (fenêtre de quelques millisecondes). Testé avec un vrai Postfix (deux scénarios).

### Révision 2026-12-15 — audit externe du 14 décembre

- **T-48 (complément) — Prise de place d'un poste enrôlé** : la clé d'enrôlement permettait de réenrôler un identifiant
  existant et d'en remplacer le secret. Désormais un identifiant déjà enrôlé n'est accepté qu'avec son secret actuel
  (comparaison en temps constant), qu'il garde ; sinon `409` et entrée `enrolement-refuse` au journal (8 premiers caractères
  de l'identifiant visé). L'agent qui reçoit `409` (secret perdu) prend une nouvelle identité : la clé permet toujours de
  créer un poste, jamais de reprendre celui d'un autre. Le secret actuel n'est présenté qu'à la même console (adresse et
  empreinte). **Clé par vague** : durée de 1 à 90 jours (14 par défaut), refus après expiration. **Reste** : clé commune
  pendant la vague, comptes déclarés par le poste (T-89 ; validation des comptes à venir).
- **Paquet par poste** (audit L1-03) : en console partagée, `/api/agent/packages/{v}` ne sert plus la publication complète
  mais un paquet signé pour le poste authentifié, limité à ses comptes (fiches, alias, correspondances) et aux boîtes
  partagées, pour toutes les versions. Remplacement à version égale seulement (`PackageStore.ReplaceActive`, jamais une
  version plus ancienne), toujours vérifié (signature, installation, empreintes). **Reste** : les comptes sont ceux que le
  poste déclare tant que leur validation n'est pas en place ; un agent pas encore mis à jour garde le paquet complet
  (il l'efface au premier paquet limité) ; une délégation vers la boîte d'un autre utilisateur, non ouverte comme
  compte, n'est plus servie (à déclarer par l'administrateur avec la validation des comptes). Coût : paquet assemblé à
  la demande depuis un index par publication (3 en mémoire), constructions simultanées bornées.
- **Comptes vérifiés par Windows** (même révision, réponse à L1-02 et au reste de L1-03) : un poste ne reçoit les
  signatures et n'ouvre « Mes coordonnées » que pour les personnes dont il a prouvé une session Windows (Negotiate sur
  `/api/agent/identity`, poste identifié par son secret dans `X-SigMgr-Agent-Auth`), leurs délégations Exchange et les
  boîtes partagées. Rattachement : par SID quand Kerberos le fournit (console sous Windows), sans repli sur le nom ;
  sans SID, nom principal complet ou « login@ROYAUME » du domaine de la fiche, jamais « DOMAINE\login » ni un login
  seul ; refusé si plusieurs fiches conviennent ; jamais une boîte partagée ni une fiche désactivée. Negotiate n'est
  branché que sur `/api/agent/identity` (déjà réservé aux postes enrôlés) : un client anonyme ne peut pas s'en servir
  pour essayer des mots de passe du domaine. NTLM refusé (relais
  d'authentification) : Kerberos impose le nom DNS de la console et, pour un alias, un SPN. Aucun schéma
  d'authentification par défaut (les administrateurs et les autres points d'entrée des postes ne voient pas Negotiate).
  **Reste** : un PC garde 30 jours les signatures d'un utilisateur qui s'y est connecté une fois (PC partagé, technicien) ;
  un utilisateur malveillant sur son propre PC reste limité à ses propres données et délégations ; « Déclarés » (sans
  Active Directory) garde l'ancien risque, à réserver aux petites structures. Kerberos réel non exécuté ici (simulé dans
  les tests) : à vérifier au pilote.
- **T-94 (complément)** : l'envoi séparé est désactivé par défaut tant que la reprise après une coupure entre les deux
  remises n'est pas éprouvée (doublon possible).
- **DKIM** : un message que la passerelle modifierait sans pouvoir le signer (clé absente ou inutilisable pour le domaine
  expéditeur) part intact.
