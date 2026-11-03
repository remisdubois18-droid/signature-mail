# Matrice de compatibilité

> **Règle** : aucune compatibilité n'est annoncée sans test réel sur le build exact indiqué.
> On distingue toujours **support Microsoft de la plateforme** et **compatibilité technique de notre produit**.
> Dernière mise à jour : 2026-11-03 — **aucun test réalisé à ce jour** (phase 0).

Légende produit : `NON TESTÉ` · `EN COURS` · `COMPATIBLE (build x)` · `LIMITÉ (voir note)` · `NON SUPPORTÉ`

## 1. Exchange Server

| Génération | Support Microsoft (au 2026-11-03) | Build cible des tests (proposé) | OS lab | .NET Framework (matrice Microsoft) | Assembly agent | Statut produit |
|---|---|---|---|---|---|---|
| Exchange 2013 | **Fin de support 11/04/2023** | CU23 + Mar23SU — 15.0.1497.48 | Windows Server 2012 R2 (lui-même hors support) | 4.8 ou 4.7.2 | 15.0 | NON TESTÉ |
| Exchange 2016 | **Fin de support 14/10/2025** ; ESU payant terminé en octobre 2026, plus aucune mise à jour | CU23 + dernier SU disponible (Oct26SU, réservé aux clients ESU) | Windows Server 2016 | 4.8 | 15.1 | NON TESTÉ |
| Exchange 2019 | **Fin de support 14/10/2025** ; ESU terminé en octobre 2026 | CU15 + dernier SU disponible ; CU14 en secondaire | Windows Server 2022 | 4.8.1 (recommandé) / 4.8 | 15.2 | NON TESTÉ |
| Exchange SE | Supporté (Modern Lifecycle, rester à jour) | RTM + Oct26SU — 15.2.2562.56 ; **CU1 non publié** à date | Windows Server 2022 / 2025 | 4.8.1 (recommandé) / 4.8 | 15.2 (même lignée que 2019 CU15, binaire commun **à tester**) | NON TESTÉ |

Notes :
- Coexistence : SE ne peut pas coexister avec Exchange 2013 → **deux forêts de labo** au minimum (A : 2013 [+2016] ; B : 2019 + SE). Des CU futurs de SE bloqueront aussi 2016/2019 (sources Microsoft contradictoires sur le CU concerné).
- Les builds exacts des SU 2016/2019 d'octobre 2026 ne sont confirmés que par des sources secondaires : à relever sur le serveur de labo (`Get-ExchangeServer | fl AdminDisplayVersion` + version des binaires).
- Edge Transport : non ciblé en V1 (H-010).

## 2. Fonctionnalités par génération Exchange (cible, à qualifier)

| Fonctionnalité | 2013 | 2016 | 2019 | SE | Source / remarque |
|---|---|---|---|---|---|
| Agent de transport (service Transport, Mailbox) | Prévu | Prévu | Prévu | Prévu | Concepts « Transport agents » ; 1 build par génération |
| Signature OWA via `Set-MailboxMessageConfiguration` (`SignatureHtml`, `SignatureText`, `AutoAddSignature`) | Prévu | Prévu | Prévu | Prévu | Cmdlet documentée 2010 → SE |
| Ajout auto. de la signature OWA aux réponses (`AutoAddSignatureOnReply`) | **Non disponible** | Prévu | Prévu | Prévu | Paramètre absent d'Exchange 2013 |
| Plusieurs signatures OWA par boîte | Non | Non | Non | Non | Paramètres réservés à Exchange Online |
| Compléments web Outlook (serveur) | Non listé | Mailbox 1.1–1.5 | 1.1–1.5 | 1.1–1.5 | Hors V1 (ADR-008, option C) |
| Règle de transport « disclaimer » (ligne de base POC 4C) | Oui | Oui | Oui | Oui | Fin de corps complet, 5 000 caractères |

## 3. Outlook pour Windows

| Version | Support Microsoft (au 2026-11-03) | Statut produit |
|---|---|---|
| Outlook 2016 (MSI / C2R) | Fin de support 14/10/2025 | NON TESTÉ |
| Outlook 2019 | Fin de support 14/10/2025 | NON TESTÉ |
| Outlook LTSC 2021 | Fin de support 13/10/2026 | NON TESTÉ |
| Outlook LTSC 2024 | Jusqu'au 09/10/2029 | NON TESTÉ |
| Microsoft 365 Apps (Outlook classique) | Modern Lifecycle ; Outlook classique supporté « jusqu'à au moins 2029 » | NON TESTÉ |
| **New Outlook pour Windows** | Ne supporte **pas** les comptes Exchange on-premise ni hybrides | **NON SUPPORTÉ** (limite Microsoft) — enforcement Exchange uniquement si l'utilisateur passe par un autre canal |

## 4. Canaux d'envoi (test d'acceptation §66)

| Canal | Signature à la rédaction | Enforcement Exchange (option A) | Statut |
|---|---|---|---|
| Outlook classique | Connecteur (fichiers de signature) | Oui | NON TESTÉ |
| OWA | Signature OWA poussée par le serveur | Oui | NON TESTÉ |
| Outlook mobile (iOS/Android) | Non (signature gérée dans l'app ; la signature OWA n'est pas synchronisée) | Oui | NON TESTÉ |
| Clients ActiveSync natifs | Non (signature locale de l'appareil) | Oui ; la signature locale « Envoyé de… » reste présente | NON TESTÉ |
| SMTP applicatif authentifié via Exchange | Non | Oui si l'expéditeur est géré | NON TESTÉ |
| SMTP ne passant pas par Exchange | Non | **Non couvert** (hors périmètre technique) | — |
| Messages S/MIME / IRM | Selon client | **Jamais modifiés** (H-008) | NON TESTÉ |
