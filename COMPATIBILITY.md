# Matrice de compatibilité

> **Règle** : aucune compatibilité n'est annoncée sans test réel sur un environnement identifié.
> Dernière mise à jour : 2026-11-17 — réorientation multi-plateforme (ADR-010). **Aucun test réalisé à ce jour.**

Légende : `NON TESTÉ` · `EN COURS` · `COMPATIBLE (environnement, date)` · `LIMITÉ (note)` · `NON SUPPORTÉ`

## 1. Blocage à l'envoi (passerelle)

| Plateforme | Mécanisme de routage | Retour / remise | DKIM | Si passerelle injoignable | Statut |
|---|---|---|---|---|---|
| Microsoft 365 | Connecteur sortant + règle de flux + connecteur entrant (modèle Microsoft « add-on service ») | Retour vers Exchange Online | À mesurer (repli : DKIM passerelle) | Nouvelles tentatives 24 h, puis NDR | NON TESTÉ |
| Google Workspace | Règle de routage « Change route » | **Remise directe** (retour par SMTP relay déconseillé par Google) | Signé par la passerelle | Nouvelles tentatives (jusqu'à 7 j, à confirmer) | NON TESTÉ |
| Exchange Server 2016 / 2019 / SE | Connecteur d'envoi via smart host(s) | Retour vers Exchange ou remise directe | Selon mode | File d'attente, expiration 2 j par défaut | NON TESTÉ |
| Exchange Server 2013 | Idem (si l'organisation peut relayer vers un smart host TLS) | Idem | Selon mode | Idem | NON TESTÉ (priorité basse) |
| Zimbra | Relais MTA | Retour ou remise directe | Selon mode | File Postfix du serveur Zimbra | NON TESTÉ |
| BlueMind | Relais SMTP | Retour ou remise directe | Selon mode | File Postfix | NON TESTÉ |
| Postfix / MTA générique | `relayhost` | Retour ou remise directe | Selon mode | File du MTA | NON TESTÉ |
| Messagerie sans relais sortant configurable | — | — | — | — | NON SUPPORTÉ |

## 2. Remplissage dans les logiciels (signature visible à la rédaction)

| Plateforme / client | Mécanisme | Nouveau | Réponse / transfert | Statut |
|---|---|---|---|---|
| M365 — Outlook classique Windows (2104+) | Complément événementiel ou agent poste | Prévu | Prévu | NON TESTÉ |
| M365 — New Outlook Windows | Complément événementiel | Prévu | Prévu (messages uniquement) | NON TESTÉ |
| M365 — Outlook sur le web | Complément événementiel | Prévu | Prévu (messages uniquement) | NON TESTÉ |
| M365 — Outlook Mac | Complément (manifeste « add-in only ») | Prévu | Prévu | NON TESTÉ |
| M365 — Outlook iOS / Android (4.2352.0+) | Complément (manifeste « add-in only ») | Prévu | À mesurer | NON TESTÉ |
| Google — Gmail web | API Gmail (réécriture périodique) | Prévu | À mesurer (API : « new emails only ») | NON TESTÉ |
| Google — Gmail mobile | API Gmail | À mesurer | À mesurer | NON TESTÉ |
| Exchange on-premise — OWA | `Set-MailboxMessageConfiguration` | Prévu | 2016+ (`AutoAddSignatureOnReply`) ; pas en 2013 | NON TESTÉ |
| Exchange on-premise — Outlook classique | Agent poste | Prévu | Prévu | NON TESTÉ |
| Exchange on-premise — New Outlook | — | — | — | **NON SUPPORTÉ** (Microsoft ne supporte pas les comptes on-premise) |
| Zimbra — webmail | SOAP / zmprov | Prévu | À mesurer | NON TESTÉ |
| Clients natifs mobiles, Apple Mail, Thunderbird | — | — | — | Imposition seule (passerelle) |

## 3. Versions de logiciels clients (support éditeur)

| Logiciel | Support éditeur au 2026-11-17 |
|---|---|
| Outlook 2016 / 2019 | Fin de support 14/10/2025 |
| Outlook LTSC 2021 | Fin de support 13/10/2026 |
| Outlook LTSC 2024 | Jusqu'au 09/10/2029 |
| Microsoft 365 Apps | Modern Lifecycle ; Outlook classique supporté « jusqu'à au moins 2029 » |
| Exchange 2013 / 2016 / 2019 | Hors support (plus aucun correctif depuis octobre 2026 pour 2016/2019) |
| Exchange SE | Supporté |

## 4. Cas messagerie

| Cas | Comportement attendu | Statut |
|---|---|---|
| S/MIME, PGP/MIME, IRM / chiffré | Jamais modifié, comptabilisé | NON TESTÉ |
| Invitations calendrier, NDR, accusés, réponses automatiques | Non modifiés en V1 | NON TESTÉ |
| Envoyer en tant que / de la part de, alias, boîtes partagées | Signature de l'adresse `From` (H-007) | NON TESTÉ |
| Message déjà signé correctement (rempli par un connecteur) | Aucune modification, aucun doublon | NON TESTÉ |
| Erreur du module de signature | Message transmis inchangé + alerte | NON TESTÉ |
| Toutes les passerelles arrêtées | Retard (file de la plateforme), aucune perte | NON TESTÉ |
