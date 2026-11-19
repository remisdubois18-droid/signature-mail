# ROADMAP

Statuts : `TODO` · `IN_PROGRESS` · `BLOCKED` · `DONE` · `REJECTED`
Dernière mise à jour : 2026-11-17 — **réorientation multi-plateforme (ADR-010)**

Règle : aucun développement massif (phases 2+) avant la porte **G1** (passerelle sûre, cf. `docs/POC_PLAN.md`).

> **Décision du commanditaire (2026-11-19) — livraison en deux lots.**
> **Lot 1 — offre « PC uniquement »** (Outlook classique sous Windows, sans passerelle) : agent + gestion des postes + espace signatures. Annuaire : saisie dans la console / Excel **et Active Directory**.
>
> | Étape | Contenu | Statut |
> |---|---|---|
> | L1.0 | Contrôle à l'envoi confirmé sur Outlook 2019 (poste du commanditaire) | IN_PROGRESS (essai du commanditaire) |
> | L1.1 | Agent installé : démarrage automatique sans fenêtre, relance, désinstallation complète | DONE (à confirmer sur Windows) |
> | L1.2 | Console partagée : installée sur un PC/serveur Windows du client, HTTPS, comptes administrateur, enrôlement des agents, sauvegarde | DONE (chantier A ; à confirmer sur Windows) |
> | L1.3 | Gestion des postes : liste, dernier contact, alertes, mode strict par groupe | DONE (chantier B) |
> | L1.4 | Espace signatures finalisé (colonnes, conditions, modèles, exceptions, historique et retour arrière) + annuaire (saisie, Excel, **Active Directory**) + refonte de l'administration | DONE (chantiers C, D, E, F ; AD à confirmer sur un vrai Active Directory) |
> | L1.5 | Guide d'installation client + test complet | DONE (`docs/GUIDE_INSTALLATION_CLIENT.md`, 485 tests + 7 parcours) ; pilote à organiser |
>
> **Lot 2 — passerelle** (téléphones, webmail, garantie à l'envoi pour tous les appareils) : déjà très avancée, en attente.

> **Priorisation en vigueur (ADR-015, accepté)** : pas de laboratoire chez le commanditaire. Ordre : (1) socle commun P1.1 → P1.3 puis phase 2, entièrement testé ici ; (2) passerelle en local (P1.4, P1.5) ; (3) connecteurs et compléments contre simulateurs ; (4) **phase pilote** chez un premier client ou via un testeur mandaté, qui remplace les POC sur tenants (PO.x, P1.7 → P1.13). Le tableau ci-dessous (ADR-014) est conservé pour l'historique.

> ~~Priorisation proposée (ADR-014)~~ : V1 = **mode poste** (signature forcée dans Outlook, sans passerelle), testable avec un simple tenant d'essai Microsoft 365 (`lab/GUIDE_LABO_M365.md`). La passerelle (P1.4 → P1.9, phase 3) passe en V2. Ordre de travail : P1.1 → P1.3 (sans labo), puis POC O1/O2/O3 sur le tenant d'essai, puis phases 2, 4 (connecteurs Outlook) et 5.

| ID | Chantier (mode poste) | Statut | Dépendances | Résultat attendu | Bloqueurs |
|---|---|---|---|---|---|
| PO.1 | Tenant d'essai Microsoft 365 + PC Windows | TODO | — | Labo selon `lab/GUIDE_LABO_M365.md` | Commanditaire |
| PO.2 | POC O1 — complément web Outlook (insertion + contrôle à l'envoi) | TODO | P1.2, PO.1 | Rapport + complément prototype | PO.1 |
| PO.3 | POC O2 — complément COM Outlook classique (`ItemSend`) | TODO | P1.2, PO.1 | Rapport + prototype | PO.1 |
| PO.4 | POC O3 — agent poste (fichiers, signatures par défaut, réécriture) | TODO | P1.2, PO.1 | Rapport + prototype | PO.1 |

## Phase 0 — Cadrage

| ID | Chantier | Statut | Résultat | Bloqueurs |
|---|---|---|---|---|
| P0.1 | Audit de la note de cadrage V3 | BLOCKED | — | Note non fournie (Q-B01) |
| P0.2 | Audit du cahier des charges, vérifications, ADR, plan de POC (version Exchange) | DONE | Phase 0 du 2026-11-03 | — |
| P0.3 | Réorientation multi-plateforme : arbitrages commanditaire | DONE | ADR-010 accepté | — |
| P0.4 | Révision architecture, ADR, POC, compatibilité, questions | DONE | Docs du 2026-11-17 | — |
| P0.5 | Réponses aux questions bloquantes (environnements de test) | TODO | Porte G0 | Commanditaire |

## Phase 1 — POC

| ID | Chantier | Statut | Dépendances | Résultat attendu | Bloqueurs |
|---|---|---|---|---|---|
| P1.1 | Socle dépôt : solution .NET, CI Linux/Windows, lint, scan secrets, SCA, SBOM | **IN_PROGRESS** (solution, lockfiles, CI build/test/SCA faits ; SBOM et scan de secrets à ajouter) | — | CI verte | — |
| P1.2 | POC 1 — Génération | **DONE** (`SigMgr.Rendering`, 41 tests) | P1.1 | Bibliothèque rendu + tests golden | — |
| P1.3 | POC 6 — Paquet signé | **DONE** (`SigMgr.Signature.Core`, 56 tests) | P1.1 | `SigMgr.Signature.Core` + tests | — |
| P1.4 | **POC G1 — Passerelle locale** (MTA + module, fail-open, corpus MIME) | **DONE** (critères absolus OK avec Postfix réel ; endurance/HA/messages réels ouverts — `docs/research/POC_G1_RESULTATS.md`) | P1.2, P1.3, ADR-011 | Passerelle de démonstration + rapport | Corpus de messages réels (Q-I13) |
| P1.5 | POC G5 — MTA générique (Postfix en relayhost) | **IN_PROGRESS** (couvert par le banc e2e Postfix ; Zimbra/BlueMind non testés) | P1.4 | Rapport | — |
| P1.6 | **Porte G1** | **DONE** (GO, ADR-011 accepté) | P1.4 | ADR-011 accepté | — |
| P1.7 | POC G2 — Microsoft 365 | BLOCKED | P1.6 | Rapport + guide de configuration | Tenant de test, domaine public, passerelle exposée (Q-B02, Q-B04) |
| P1.8 | POC G3 — Google Workspace | BLOCKED | P1.6 | Rapport + guide | Domaine Workspace de test (Q-B02) |
| P1.9 | POC G4 — Exchange on-premise | BLOCKED | P1.6 | Rapport + guide | Labo Exchange (Q-B02) |
| P1.10 | POC C1 — Remplissage Gmail | BLOCKED | P1.2 | Connecteur prototype | Q-B02 |
| P1.11 | POC C2 — Remplissage Microsoft 365 (complément Outlook) | BLOCKED | P1.2 | Connecteur prototype | Q-B02 |
| P1.12 | POC C3 — Agent Outlook classique | BLOCKED | P1.2 | Agent prototype | Poste Windows de test |
| P1.13 | POC C4 — OWA Exchange on-premise | BLOCKED | P1.2 | Prototype | Labo Exchange |
| P1.14 | Portes G2 / G3 | TODO | P1.7–P1.13 | Matrice de compatibilité qualifiée | — |

## Phase 2 — Serveur central (après G1)

| ID | Chantier | Statut | Dépendances | Résultat attendu |
|---|---|---|---|---|
| P2.1 | Modèle de données + migrations (PostgreSQL) | TODO | ADR-003 | Schéma v1 |
| P2.2 | Authentification (OIDC + Kerberos) + RBAC serveur | TODO | — | Rôles DSI / Communication / Périmètre / Lecture |
| P2.3 | Connecteurs d'annuaire : LDAP/AD, Entra ID, Google Directory, CSV | TODO | ADR-013 | Annuaire normalisé |
| P2.4 | Moteur de templates (industrialisation POC 1) | TODO | P1.2 | Bibliothèque v1 |
| P2.5 | Moteur de règles utilisateur / groupe / tous + exceptions + niveau de verrouillage | **DONE** (cœur ; `SigMgr.Rules`, 22 tests) | P2.4, ADR-013 | Décisions déterministes, tests massifs |
| P2.6 | Versionnement, publication signée, rollback | **IN_PROGRESS** (compilation + publication signée versionnée faites ; rollback à faire) | P1.3 | Publications monotones |
| P2.7 | Audit chaîné, gestion des secrets | TODO | P2.1 | — |

## Phase 3 — Passerelle de production (après G1)

| ID | Chantier | Statut | Résultat attendu |
|---|---|---|---|
| P3.1 | Industrialisation du module de signature | **IN_PROGRESS** (paquet Linux + image construite chez le client, configuration fermée par défaut, jeton de soumission T-33, compte de service, relance automatique, sonde de santé — 28 vérifications sur l'image en CI ; reste : corpus étendu, endurance 72 h) | Version 1 testée sur corpus étendu |
| P3.2 | HA (≥ 2 instances), supervision, alertes, contournement d'urgence | **IN_PROGRESS** (secrets partagés entre instances et clé DKIM par instance, testés ; reste : bascule réelle, supervision, procédure d'urgence testée) | Procédures testées |
| P3.3 | Guides de routage par plateforme (M365, Google, Exchange, Postfix/Zimbra/BlueMind) | **IN_PROGRESS** (`docs/GUIDE_PASSERELLE.md` : étapes plateforme rédigées, **à valider en pilote** ; Q-I19 pour Google) | Guides testés |
| P3.4 | DKIM / SPF / DMARC : guide et option de signature DKIM par la passerelle | **DONE** côté produit (signature RFC 6376 vérifiée par 2 implémentations, rotation, rechargement à chaud) ; tests DMARC réels en POC G2/G3 | — |

## Phase 4 — Connecteurs de remplissage

| ID | Chantier | Statut | Résultat attendu |
|---|---|---|---|
| P4.1 | Google Workspace (API Gmail, réécriture périodique) | TODO | Connecteur v1 |
| P4.2 | Microsoft 365 (complément Outlook + paramètres de boîte) | TODO | Connecteur v1 |
| P4.3 | Outlook classique (agent poste, MSI/GPO) — spécification clean-room d'abord | TODO | Agent v1 signé |
| P4.4 | Exchange on-premise (OWA) | TODO | Connecteur v1 |
| P4.5 | Autres plateformes : étude au cas par cas (Zimbra, BlueMind…) | TODO | Matrice « remplissage possible / imposition seule » |

## Phase 5 — Console d'administration et éditeur

| ID | Chantier | Statut | Résultat attendu |
|---|---|---|---|
| P5.1 | UX : parcours métier, maquettes | TODO | Maquettes validées |
| P5.2 | Éditeur par blocs (glisser-déposer) | TODO | Éditeur |
| P5.3 | Règles (utilisateur / groupe / tous), verrouillage, publication, aperçu | **IN_PROGRESS** (console v0 « mode poste », ADR-016 ; « Tester la passerelle » et kit passerelle le 18/11) | Écrans |
| P5.4 | Écrans d'exploitation : passerelles, connecteurs, annuaires | TODO | Écrans |

## Phase 6 — Packaging, installation, mise à jour, sauvegarde

| ID | Chantier | Statut | Résultat attendu |
|---|---|---|---|
| P6.1 | Images conteneurs signées + fichiers de déploiement ; paquet Windows du serveur central | TODO | Installation à blanc |
| P6.2 | Pré-vérifications et diagnostic post-installation | TODO | Rapport de diagnostic |
| P6.3 | Mise à jour (migrations, sauvegarde préalable, rollback) | TODO | `UPGRADE.md` testé |
| P6.4 | Sauvegarde / restauration testées réellement | TODO | `BACKUP_RESTORE.md` |
| P6.5 | Bundle hors ligne (checksums, SBOM, licences) | TODO | Bundle |

## Phase 7 — Durcissement

| ID | Chantier | Statut |
|---|---|---|
| P7.1 | Charge (5 000 boîtes, pics, publication massive) | TODO |
| P7.2 | Sécurité : SAST, DAST, fuzzing MIME, test d'intrusion de la passerelle exposée | TODO |
| P7.3 | PRA/PCA : perte passerelle, base, clé, central | TODO |

## Phase 8 — Release V1

| ID | Chantier | Statut |
|---|---|---|
| P8.1 | Documentation complète (installation, administration, exploitation, dépannage) | TODO |
| P8.2 | Contrôle final + test PI (`RELEASE_CHECKLIST.md`) | TODO |
| P8.3 | Release candidate signée | TODO |

## Après V1

| ID | Chantier | Statut |
|---|---|---|
| P9.1 | Bannières / campagnes | TODO |
| P9.2 | Workflow de validation | TODO |
| P9.3 | SCIM, SQL Server | TODO |
| P9.4 | Agent Exchange (transport) optionnel, si un besoin le justifie | TODO |
| P9.5 | Version SaaS (si décidée) | TODO |
