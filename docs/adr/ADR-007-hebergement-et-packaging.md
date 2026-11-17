# ADR-007 — Hébergement du serveur central et packaging

- **Statut** : Proposé — **révisé le 2026-11-17** (ADR-010)
- **Date** : 2026-11-03
- **Liens** : cahier §31–§34 ; ADR-002 ; ADR-003 ; `THIRD_PARTY_COMPONENTS.md` (WiX, Inno Setup)

## Contexte

Clients : DSI on-premise exploitant AD et Exchange, souvent sans Internet sortant, habituées à des services Windows, des MSI et des GPO. Le cahier interdit de choisir Docker « par principe ».

## Hébergement du serveur central

| Option | Avantages | Inconvénients | Avis |
|---|---|---|---|
| **Service Windows natif sur Windows Server** (Kestrel ou HTTP.sys) | Familier aux équipes Exchange/AD ; Kerberos/Negotiate, DPAPI, magasin de certificats, Event Log natifs ; PowerShell Exchange local pour OWA ; pas de couche supplémentaire | Licence Windows Server (déjà présente chez la cible) | **Proposé** |
| Derrière IIS (module ASP.NET Core) | Auth Windows et certificats gérés par IIS, connu des DSI | Couche supplémentaire, deux configurations à maintenir | Variante possible (à trancher au POC 7) |
| Conteneurs (Docker/Podman) sur Linux | Packaging reproductible | Rare chez la cible on-premise Exchange ; Kerberos (keytab) et PowerShell Exchange plus complexes ; registre d'images hors ligne à gérer | Non retenu en V1 |
| Linux natif (systemd) | Pas de licence Windows | Mêmes difficultés Kerberos/PowerShell Exchange ; compétences Linux pas garanties | Après V1 si demandé |

## Packaging

| Composant | Format proposé | Outil | Remarque |
|---|---|---|---|
| Serveur central | Assistant d'installation EXE + scripts PowerShell de pré-vérification et de diagnostic | Inno Setup (licence permissive ; achat de licence commerciale « demandé ») **ou** MSI WiX | Pas besoin de GPO pour le serveur |
| Connecteur Outlook | **MSI** (déploiement GPO / outils de télédistribution) + modèles **ADMX/ADML** pour la configuration | WiX | MSI quasi indispensable pour la GPO |
| Agent Exchange + service de synchro | MSI ou script d'installation PowerShell signé (Install-TransportAgent requiert l'Exchange Management Shell) | WiX ou PowerShell | Installation par serveur, réversible |
| Bundle hors ligne | Archive signée : binaires, installateurs, scripts, docs, checksums SHA-256, licences, SBOM | Outils de build | Aucun téléchargement à l'installation |

### WiX et licences
- WiX est sous **MS-RL** : l'obligation de fournir les sources ne concerne que les fichiers distribués contenant du code WiX (ex. actions personnalisées WiX embarquées). **Nos fichiers restent sous notre licence.** On n'utilise pas d'actions personnalisées WiX modifiées.
- Depuis v6, l'**Open Source Maintenance Fee** s'applique aux utilisateurs générant du revenu ; v7 refuse de compiler tant que l'EULA n'est pas acceptée (seuil : revenu annuel ≥ 10 000 USD). Ce n'est **pas** une licence ni une restriction d'usage, mais un coût récurrent à budgéter.
- Options : (a) WiX v7 + paiement de l'OSMF (recommandé : version maintenue) ; (b) WiX v5 sans OSMF mais sortie du support communautaire (dette) ; (c) compiler WiX depuis les sources (légal selon l'EULA, mais ne respecte pas l'esprit et ne supprime pas la charge de maintenance).
→ **Q-I11.**

## Décision (proposée)

- Serveur central : **service Windows natif** sur Windows Server 2019/2022/2025, sans conteneur.
- MSI pour le connecteur Outlook et l'agent Exchange via **WiX v7 avec OSMF payé**, sous réserve de Q-I11.
- Tous les binaires et installateurs signés Authenticode (certificat : Q-I07).

## Conséquences

- La CI de release doit tourner sur Windows (WiX, signature, compilation .NET Framework).
- La documentation d'installation cible un administrateur Windows, pas un administrateur Linux/conteneurs.

## Révision 2026-11-17 (ADR-010)

- **Hébergement chez le client** confirmé, mais sur des environnements variés (cloud du client, Linux, Windows) : le mode de livraison principal devient **images conteneurs** (serveur central, passerelle) avec fichiers de déploiement (Compose, et Kubernetes en option), signées et disponibles hors ligne. Un **paquet Windows** (service natif) reste prévu pour le serveur central.
- La **passerelle** est exposée sur Internet pour Microsoft 365 / Google Workspace : déploiement en DMZ ou dans le cloud du client, ≥ 2 instances, certificat TLS public.
- **MSI/GPO** ne concerne plus que l'agent Outlook classique (Windows) ; la question WiX/OSMF (Q-I11) reste ouverte pour ce seul composant.
