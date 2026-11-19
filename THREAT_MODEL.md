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

