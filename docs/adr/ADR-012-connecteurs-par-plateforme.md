# ADR-012 — Intégration par plateforme : routage vers la passerelle et connecteurs de remplissage

- **Statut** : Proposé — à confirmer par POC G2–G5 et C1–C4
- **Date** : 2026-11-17
- **Liens** : ADR-010, ADR-011, ADR-008, ADR-004 ; `docs/research/research-platforms.raw.md` ; `docs/research/VERIFICATIONS.md` §13

## Contexte

Pour chaque plateforme, deux intégrations : (1) **routage** du courrier sortant vers la passerelle (blocage), (2) **connecteur de remplissage** qui écrit la signature dans les logiciels et la réécrit périodiquement (visibilité + « verrou » logiciel). Aucune plateforme n'empêche nativement l'utilisateur de modifier sa signature : le verrou logiciel = réécriture périodique ; le verrou réel = passerelle.

## Microsoft 365 (Exchange Online)

**Routage** — modèle documenté par Microsoft (« Integrate Exchange Online with an email add-on service », exemple « Contoso Signature Service ») :
- connecteur **sortant** limité par règle, smart host(s) = passerelle (plusieurs valeurs possibles), TLS avec validation du nom ;
- **règle de flux** : expéditeur interne → rediriger vers ce connecteur, **sauf** si l'en-tête de traitement est présent ;
- domaine de certificat de la passerelle ajouté en domaine accepté ; connecteur **entrant** à certificat pour le retour vers `<tenant>.mail.protection.outlook.com` ;
- depuis le 01/11/2023, le relais par Exchange Online exige un domaine accepté dans le certificat ou dans l'expéditeur d'enveloppe ⇒ la passerelle **conserve l'expéditeur d'enveloppe**.
- Passerelle injoignable : Microsoft 365 réessaie **24 h**, puis NDR. ⇒ HA indispensable, contournement d'urgence = désactiver la règle.
- Anti-boucle : Microsoft ne documente que l'exception sur en-tête ; le risque de falsification n'est pas traité ⇒ en-tête authentifié par la passerelle + tests de contournement (T-27).
- DKIM après retour : non confirmé par Microsoft ⇒ **à mesurer en POC G2** ; repli : signature DKIM par la passerelle.

**Remplissage** — **complément Outlook à activation événementielle** (`OnNewMessageCompose` + `setSignatureAsync`), méthode **recommandée par Microsoft aux éditeurs** ; Microsoft indique ne prévoir **aucune API Graph** pour gérer les signatures.
- Couverture : Outlook classique Windows (version 2104+), New Outlook, Outlook sur le web, Mac (manifeste « add-in only »), iOS/Android (4.2352.0+, manifeste « add-in only », pas pour les rendez-vous).
- Déploiement obligatoire par l'administrateur (centre d'administration Microsoft 365 > Applications intégrées).
- Limites : pas de SVG, pas de CSS inline ⇒ variante HTML « complément » générée par le moteur de rendu ; New Outlook/OWA : messages uniquement.
- Le complément charge ses fichiers depuis un hébergement HTTPS joignable par les postes **et** les mobiles ⇒ servi par le serveur central ou un hébergement statique du client.
- `Set-MailboxMessageConfiguration -SignatureHtml` **ne fonctionne pas** si les signatures itinérantes sont actives (sauf report via `PostponeRoamingSignaturesUntilLater`) ⇒ non retenu comme mécanisme principal.

## Google Workspace

**Routage** — règle de **routage** Gmail (« Change route » vers un hôte défini) de préférence à « Outbound gateway » (unité organisationnelle racine uniquement). Google prévient : une passerelle qui modifie les messages **casse DKIM**, et l'**enregistrement SPF** doit inclure la passerelle.
- **Retour vers Google déconseillé** : Google indique que son service « SMTP relay should not be used as a relay for email that originates from Gmail » (support « best effort », risques de boucles et de quotas).
- ⇒ **Mode retenu pour Google : remise directe par la passerelle**, avec **signature DKIM par la passerelle** (clé du domaine du client), SPF incluant les IP des passerelles, DMARC aligné. À valider en POC G3.
- Passerelle injoignable : Gmail réessaie jusqu'à 7 jours (confiance moyenne, à mesurer).
- Repli natif minimal : pied de page de conformité Gmail (statique, non personnalisé, sans HTML).

**Remplissage** — API Gmail `users.settings.sendAs.patch/update` (champ `signature`), compte de service avec **délégation au niveau du domaine**, portée `gmail.settings.basic` (adresses principales) / `gmail.settings.sharing` (alias). HTML assaini par Gmail. Quotas compatibles avec 5 000 utilisateurs (≈ 100 unités par mise à jour). Réécriture périodique = verrou logiciel. Limites : signature appliquée aux **nouveaux messages** de l'interface web Gmail (réponses et application mobile : **à mesurer**) ; pas de verrou natif.

## Exchange Server on-premise (2016, 2019, SE ; 2013 si relais possible)

**Routage** — connecteur d'envoi via smart host(s) (plusieurs valeurs possibles), règle de transport ou connecteur dédié pour le retour, ou remise directe par la passerelle. En cas d'indisponibilité : file d'attente et nouvelles tentatives, expiration après 2 jours par défaut (`MessageExpirationTimeout`).

**Remplissage** — OWA : `Set-MailboxMessageConfiguration` (une signature HTML par boîte ; `AutoAddSignatureOnReply` à partir de 2016) via PowerShell Exchange (déprécation future de Remote PowerShell dans SE à surveiller). Outlook classique : agent poste (ci-dessous). Compléments web : non retenus (serveur limité à Mailbox 1.5).

## Outlook classique pour Windows (toutes plateformes)

Agent poste signé (ADR-008) : dépôt des fichiers de signature et définition des signatures par défaut, réécriture à l'ouverture de session et périodique. Utile pour Exchange on-premise, IMAP et comme complément au complément web sur Microsoft 365. Développé en clean-room (CR-001). MSI/GPO.

## Autres serveurs SMTP

| Plateforme | Routage vers la passerelle | Remplissage | Remarques |
|---|---|---|---|
| Zimbra | Oui : relais MTA (une seule valeur `zimbraMtaRelayHost`) | Oui : `zmprov csig/msig` ou SOAP `ModifySignatureRequest` (1 texte + 1 HTML par signature), `zimbraFeatureSignaturesEnabled` | Connecteur V1 envisageable |
| BlueMind | Oui (relais), confiance moyenne | API `IUserMailIdentities` (identités + signature), à confirmer | BlueMind a sa propre fonction de signatures d'entreprise (concurrente) |
| Postfix / MTA génériques | Oui (`relayhost`) | Selon le webmail/client | Imposition seule par défaut |
| Messageries hébergées sans relais sortant configurable | Non | — | **Non supportées** (H-017) |

## Décision (proposée)

| Plateforme | Routage | Retour / remise | Remplissage V1 |
|---|---|---|---|
| Microsoft 365 | Connecteurs + règle (modèle Microsoft) | Retour vers Exchange Online (DKIM à mesurer, repli DKIM passerelle) | Complément Outlook événementiel + agent Outlook classique en option |
| Google Workspace | Règle de routage « Change route » | **Remise directe + DKIM par la passerelle** | API Gmail (compte de service, délégation) |
| Exchange on-premise | Connecteur d'envoi via smart host | Retour vers Exchange ou remise directe (+ DKIM si nécessaire) | OWA (cmdlet) + agent Outlook classique |
| Zimbra | Relais MTA | Retour ou remise directe | Connecteur Zimbra (zmprov/SOAP) |
| Autres | Relais si possible | Remise directe + DKIM | Aucun en V1 (imposition seule), documenté |

## Conséquences

- La passerelle doit savoir **signer DKIM** (MimeKit `DkimSigner`, MIT) ⇒ gestion de clés DKIM par domaine dans le serveur central (génération, publication DNS guidée, rotation).
- Le moteur de rendu produit plusieurs **profils de sortie** : HTML passerelle, HTML Outlook classique, HTML complément Outlook (sans CSS inline/SVG), HTML Gmail (assaini), texte brut. Les empreintes canoniques (ADR-004) doivent rester identiques entre profils, sinon la passerelle remplacerait inutilement les signatures remplies par les connecteurs.
- Les identifiants des connecteurs (délégation Google, application Entra ID, compte Exchange) sont des secrets à forte valeur (T-30).
