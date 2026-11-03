# Architecture

- **Statut** : cible **proposée** (phase 0). Les choix marqués « POC » ne seront figés qu'après la porte G1.
- Décisions détaillées : `docs/adr/`.

## 1. Principe directeur

> Le serveur central **prépare et publie** ; les composants proches du mail **appliquent** une configuration locale signée.
> Aucun composant du produit n'est sur le chemin critique de la messagerie autrement qu'en fail-open.

## 2. Vue d'ensemble

```
                         Active Directory
                               │ LDAPS (lecture, compte à droits minimaux)
                               ▼
┌──────────────────────────────────────────────────────────────────┐
│ SERVEUR CENTRAL (Windows Server, service Windows, .NET 10 LTS)   │
│                                                                  │
│  Console web (SPA) ─ API REST ─ Authentification Negotiate/RBAC  │
│  Synchro AD ─ Modèles ─ Moteur de rendu ─ Moteur de règles       │
│  Compilateur de publication ─ Signature des paquets (clé CNG)    │
│  Adaptateurs OWA (PowerShell Exchange) ─ Audit ─ Supervision     │
│  Base de données (PostgreSQL par défaut, cf. ADR-003)            │
└───────────────┬───────────────────────────┬──────────────────────┘
                │ HTTPS + Kerberos           │ HTTPS (pull)
                │ tranche par utilisateur    │ paquet complet signé
                ▼                            ▼
   ┌────────────────────────┐   ┌──────────────────────────────────────┐
   │ POSTE (Outlook classique)│ │ CHAQUE SERVEUR EXCHANGE (Mailbox)     │
   │ Connecteur (tâche à la   │ │ ┌──────────────────────────────────┐ │
   │ connexion + périodique)  │ │ │ Service de synchro SigMgr        │ │
   │ → fichiers Signatures    │ │ │  pull, vérif., activation atomique│ │
   │ → signature par défaut   │ │ │  état/heartbeat vers le central   │ │
   │ cache local signé        │ │ └──────────────┬───────────────────┘ │
   └───────────┬─────────────┘ │                │ fichiers locaux     │
               │ signature      │ ┌──────────────▼───────────────────┐ │
               │ visible        │ │ Agent de transport (minimal)     │ │
               │                │ │  aucune E/S réseau, fail-open     │ │
               │                │ └──────────────────────────────────┘ │
               │                └──────────────────────────────────────┘
               └──────────────► Exchange Transport ──────────► destinataire
```

Le mécanisme d'enforcement (agent de transport, relais SMTP ou règle native) est **à décider après POC** (ADR-001). Le schéma montre l'option A, qui est l'option prioritaire à évaluer.

## 3. Composants

| Composant | Rôle | Runtime | Sur le chemin du mail ? |
|---|---|---|---|
| Serveur central | Administration, synchro AD, compilation, publication, supervision | .NET 10 LTS (ASP.NET Core), service Windows | **Non** |
| Console web | Éditeur, règles, publication, supervision | SPA TypeScript servie par le serveur central | Non |
| Base de données | État du produit | PostgreSQL (défaut) | Non |
| Service de synchro Exchange | Récupère/vérifie/active les paquets, remonte l'état | .NET Framework 4.8 (ou .NET 10 si qualifié), service Windows | Non |
| Agent de transport | Vérifie/ajoute/remplace la signature | .NET Framework (imposé par Exchange), 1 build par génération | **Oui, en fail-open** |
| Connecteur Outlook | Dépose les signatures et définit les signatures par défaut | Exécutable signé (.NET Framework 4.8, présent sur tous les Windows supportés) | Non (pré-rédaction) |
| Adaptateur OWA | Publie la signature OWA de chaque boîte | Dans le serveur central, via PowerShell Exchange | Non |

## 4. Flux de publication

1. L'utilisateur Communication modifie un modèle (brouillon) → aperçu avec un utilisateur réel.
2. Publication : le serveur fige une **version** immuable (modèles + règles + config), compile les décisions par adresse d'expédition (ADR-005), rend toutes les variantes HTML/texte, calcule les empreintes (ADR-004).
3. Le serveur produit un paquet signé (ADR-006) : paquet complet pour Exchange, tranches par utilisateur pour les postes.
4. Les services de synchro Exchange et les connecteurs **tirent** la nouvelle version (aucune connexion entrante vers Exchange ou les postes).
5. Chaque composant remonte la version active → la console affiche les dérives (§28).
6. Rollback = nouvelle publication reprenant une version antérieure (versions strictement croissantes).

## 5. Traitement d'un message par l'agent (option A)

1. Événement de routage (au plus tôt après soumission).
2. Filtres rapides d'exclusion : message système/NDR/rapport, calendrier, S/MIME, IRM, taille du corps > limite, expéditeur non géré, aucun destinataire externe (selon H-006).
3. Recherche de la table de décision de l'adresse d'expédition (dictionnaire en mémoire, O(1)).
4. Détection de la zone de nouvelle rédaction, puis classification de la signature (ADR-004).
5. Ajout/remplacement si nécessaire, dans le format du corps (HTML, texte ; RTF/TNEF selon résultats POC).
6. Journal minimal (identifiant technique, variante, version, statut, durée, erreur) — jamais de contenu.
7. Toute exception ou dépassement de budget temps → message inchangé, compteur fail-open incrémenté, événement critique.

## 6. Structure du dépôt (proposée, en remplacement de l'exemple du cahier §42)

```
signature-mail/
├── src/
│   ├── shared/
│   │   └── SigMgr.Signature.Core/        netstandard2.0 : modèle de paquet, vérif. signature,
│   │                                     canonicalisation/empreinte, prédicats d'envoi
│   ├── server/
│   │   ├── SigMgr.Server/                hôte ASP.NET Core (service Windows), API
│   │   ├── SigMgr.Domain/                entités, versionnement, publication
│   │   ├── SigMgr.Rendering/             moteur de rendu (modèle de blocs → HTML/texte)
│   │   ├── SigMgr.Rules/                 moteur de règles + compilateur
│   │   ├── SigMgr.Directory/             synchro AD (LDAPS)
│   │   ├── SigMgr.Exchange.Owa/          adaptateurs OWA (capacités par version)
│   │   └── SigMgr.Infrastructure/        persistance, secrets, audit, supervision
│   ├── exchange/
│   │   ├── SigMgr.Exchange.Agent.Core/   logique de l'agent, sans référence aux DLL Exchange (testable)
│   │   ├── SigMgr.Exchange.Agent.Ex2013/ adaptateur fin (DLL Exchange 15.0)
│   │   ├── SigMgr.Exchange.Agent.Ex2016/ adaptateur fin (15.1)
│   │   ├── SigMgr.Exchange.Agent.Ex2019/ adaptateur fin (15.2) — SE à qualifier (même lignée 15.2 ?)
│   │   └── SigMgr.Exchange.SyncService/  service de synchro local
│   ├── clients/
│   │   └── SigMgr.OutlookConnector/
│   └── web/
│       └── admin-console/                SPA TypeScript
├── tests/                                miroir de src/ + tests/matrix/ + tests/load/
├── installer/                            serveur, agent, connecteur (MSI), ADMX
├── lab/                                  scripts et docs de laboratoire
├── tools/                                SBOM, signature, vérifications de licences
└── docs/                                 adr/, research/, legal/, cleanroom/, reference/
```

Pourquoi cette structure plutôt que celle du §42 :
- **Monolithe modulaire** pour le serveur central : 5 000 boîtes ne justifient pas plusieurs services (`directory-sync`, `config-publisher`) à installer, superviser et mettre à jour séparément chez chaque client. Les modules restent séparés en bibliothèques, donc extractibles plus tard.
- **Séparer le cœur de l'agent des adaptateurs par version** : le cœur est testable en CI sans Exchange ; les adaptateurs ne font que relier l'API Exchange au cœur. Un dossier par version ne contient que ce qui diffère réellement.
- **Les adaptateurs OWA ne sont pas du code d'agent** : ils s'exécutent côté serveur central (PowerShell Exchange), pas dans le pipeline de transport.
- **Une seule bibliothèque partagée** avec les composants .NET Framework (`netstandard2.0`) : c'est le seul endroit où le comportement doit être identique partout.
- Convention .NET `src/` + `tests/` plutôt que `apps/packages/` (convention monorepo JavaScript), le cœur du produit étant .NET.

## 7. Choix techniques (résumé, détails en ADR)

| Sujet | Proposition | ADR | Statut |
|---|---|---|---|
| Mécanisme d'enforcement | A (agent) prioritaire, B (relais) et C (règle native) évalués | ADR-001 | POC |
| Pile serveur | .NET 10 LTS / ASP.NET Core + SPA TypeScript | ADR-002 | Proposé |
| Base de données | PostgreSQL par défaut ; SQL Server selon retour Q-I05 | ADR-003 | Proposé |
| Marqueur | Signets + empreinte attendue, sans secret côté client | ADR-004 | POC |
| Configuration | Compilée côté serveur, prédicats résiduels seulement côté agent | ADR-005 | Proposé |
| Paquets | ECDSA P-256, versions monotones, activation atomique | ADR-006 | POC |
| Hébergement & packaging | Service Windows natif, pas de conteneur par défaut ; MSI pour postes | ADR-007 | Proposé |
| Connecteur Outlook | Dépôt de fichiers + paramètres par défaut, sans complément chargé dans Outlook | ADR-008 | Proposé |
| Licence du produit | Propriétaire recommandée | ADR-009 | Ouvert (Q-I01) |
