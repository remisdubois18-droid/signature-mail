# ADR-002 — Pile technique du serveur central et des composants

- **Statut** : Proposé — **révisé le 2026-11-17** (ADR-010)
- **Date** : 2026-11-03
- **Liens** : cahier §43 ; ADR-005 ; ADR-007 ; `docs/research/VERIFICATIONS.md` (§ .NET)

## Contexte

Composants à écrire : serveur central (API, synchro AD, moteurs, publication, PowerShell Exchange pour OWA), console web, agent Exchange, service de synchro Exchange, connecteur Outlook.

Contrainte non négociable : **l'agent de transport Exchange est une assembly .NET Framework** chargée par le service Transport d'Exchange. Il ne peut être écrit ni en Node.js ni en Python.

Critères : proximité Windows/AD/Exchange/PowerShell, partage de code avec l'agent, sécurité (auth Windows intégrée, DPAPI, magasin de certificats, journal d'événements), packaging hors ligne, maintenabilité, cycle de vie du runtime.

## Options pour le serveur central

| Critère | .NET 10 / ASP.NET Core | TypeScript / Node.js | Python / FastAPI |
|---|---|---|---|
| Auth Windows intégrée (Kerberos/Negotiate) | Natif (`Microsoft.AspNetCore.Authentication.Negotiate`, HTTP.sys/IIS) | Modules tiers, peu maintenus, souvent natifs (compilation) | Modules tiers (pyspnego…), intégration moins directe |
| DPAPI, magasin de certificats, Event Log, service Windows | Natif | Modules natifs tiers | Modules tiers (pywin32) |
| LDAP/LDAPS | `System.DirectoryServices.Protocols` (BCL) | ldapjs (archivé) / alternatives | ldap3 / python-ldap |
| PowerShell Exchange (OWA) | Hébergement PowerShell possible / processus PowerShell contrôlé | Processus externe uniquement | Processus externe uniquement |
| **Partage de code avec l'agent .NET Framework** | **Oui** (`netstandard2.0`) : vérification de paquet, empreinte, prédicats **identiques** | Non : réimplémentation → risque de divergence | Non : idem |
| Packaging hors ligne Windows | Publication autonome (self-contained) en un dossier | Runtime Node + `node_modules` | Interpréteur + wheels, plus fragile |
| Typage fort | Oui | Oui (TS, à la compilation) | Partiel |
| Compétences des DSI clientes (diagnostic) | Familier (écosystème Microsoft) | Moins | Moins |

## Décision (proposée)

- **Serveur central : .NET 10 LTS, ASP.NET Core**, hébergé comme service Windows. .NET 8 est écarté : sa fin de support (novembre 2026, cf. VERIFICATIONS) est atteinte avant toute release V1.
- **Console web : SPA TypeScript** (bibliothèque UI à choisir parmi les licences catégorie A vérifiées ; React pressenti pour l'écosystème d'éditeurs par blocs), compilée au build et servie en fichiers statiques par le serveur — **aucun Node.js en production**.
- **Agent Exchange** : C# ciblant la version de .NET Framework supportée par chaque génération Exchange (cf. VERIFICATIONS), une assembly d'adaptation par génération, cœur commun.
- **Bibliothèque partagée** `SigMgr.Signature.Core` : `netstandard2.0`, **sans dépendance tierce** (dépendances de la BCL uniquement) pour ne rien introduire de superflu dans le processus Exchange.
- **Connecteur Outlook et service de synchro Exchange** : .NET Framework 4.8 (présent sur les OS cibles, pas de runtime à déployer), à réévaluer si un runtime .NET moderne autonome est préférable pour la maintenabilité.

Python et Node.js ne sont pas retenus pour le serveur : ils n'apportent rien de décisif ici et obligeraient à réimplémenter la logique partagée avec l'agent.

## Conséquences

- Deux runtimes .NET (Framework 4.8 pour ce qui vit dans Exchange et sur les postes, .NET 10 pour le serveur) : la frontière est la bibliothèque `netstandard2.0`.
- Les montées de version .NET LTS (tous les 2 ans) sont planifiées dans la roadmap de maintenance.
- La CI doit compiler sous Windows pour les composants .NET Framework et les adaptateurs Exchange.

## Conditions de révision

Si un hébergement Linux du serveur devient une exigence (Q-I06), ASP.NET Core le permet ; seuls l'adaptateur OWA (PowerShell Exchange) et l'auth Kerberos demandent alors une solution dédiée.

## Révision 2026-11-17 (ADR-010)

Le produit n'est plus centré sur Windows/Exchange. Conséquences :
- **.NET 10 reste pertinent** : multiplateforme (Linux et Windows), SDK officiels pour Microsoft Graph et les API Google, bibliothèques MIME matures (MimeKit, MIT), et toujours le seul choix possible pour les composants Windows (agent Outlook classique, connecteur Exchange on-premise).
- Les arguments « Kerberos/DPAPI/Event Log natifs » deviennent secondaires : le serveur central doit fonctionner **d'abord en conteneur Linux**, Windows restant supporté.
- **Authentification de la console** : OIDC (Entra ID, Google, AD FS, Keycloak…) en plus de Negotiate/Kerberos pour les environnements AD.
- **Passerelle** : la technologie est décidée séparément (ADR-011) ; on ne réimplémente pas un MTA.
- La bibliothèque partagée `SigMgr.Signature.Core` (netstandard2.0) reste le point de vérité de l'insertion/vérification, utilisée par la passerelle et les connecteurs.
