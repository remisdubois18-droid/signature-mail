# ROADMAP

Statuts : `TODO` · `IN_PROGRESS` · `BLOCKED` · `DONE` · `REJECTED`
Dernière mise à jour : 2026-11-03

Règle : aucun développement massif (phases 2+) avant la porte **G1** (cf. `docs/POC_PLAN.md`).

## Phase 0 — Cadrage, audit, vérifications

| ID | Chantier | Statut | Dépendances | Résultat attendu | Tests | Bloqueurs |
|---|---|---|---|---|---|---|
| P0.1 | Lecture et audit de la note de cadrage V3 | **BLOCKED** | — | Audit ligne à ligne de la note | — | Note non fournie (Q-B01) |
| P0.2 | Audit du cahier des charges (prompt maître) | DONE | — | `docs/AUDIT_CADRAGE.md` | — | — |
| P0.3 | Vérification des hypothèses techniques (sources primaires) | DONE (1ʳᵉ passe) | — | `docs/research/VERIFICATIONS.md` | — | — |
| P0.4 | Vérification licences & outillage | DONE (1ʳᵉ passe) | — | `THIRD_PARTY_COMPONENTS.md`, registre | — | — |
| P0.5 | ADR initiaux (statut Proposé) | DONE | P0.3 | `docs/adr/` | — | — |
| P0.6 | Plan POC + GO/NO-GO | DONE | — | `docs/POC_PLAN.md` | — | — |
| P0.7 | Questions regroupées | DONE | — | `docs/QUESTIONS.md` | — | — |
| P0.8 | Réponses aux questions bloquantes | TODO | P0.7 | Porte G0 franchie | — | Commanditaire |

## Phase 1 — Laboratoire et POC

| ID | Chantier | Statut | Dépendances | Résultat attendu | Tests | Bloqueurs |
|---|---|---|---|---|---|---|
| P1.1 | POC 0 — Labo Exchange 2013 (AD, DNS, AC, Exchange 2013 CU23, Outlook) | BLOCKED | Q-B02, Q-B03 | Scripts + doc `lab/` reproductibles | Rejeu du labo à blanc | Infra, médias, licences |
| P1.2 | Socle dépôt : solution .NET, CI Linux, lint, scan secrets, SBOM | TODO | ADR-002 accepté | CI verte | Pipeline | — |
| P1.3 | POC 1 — Génération (moteur de rendu) | TODO | P1.2 | Bibliothèque rendu + tests golden | Unitaires, golden, injection | — |
| P1.4 | POC 6 — Paquet signé (format, signature, activation atomique) | TODO | P1.2 | Bibliothèque `netstandard2.0` + tests | Unitaires, corruption, rejeu | — |
| P1.5 | POC 4A — Transport Agent Exchange 2013 | BLOCKED | P1.1, P1.3, P1.4 | Agent + rapport de mesures | Matrice POC 4A | Labo, DLL Exchange (Q-B03) |
| P1.6 | POC 4C — Règle de transport native (ligne de base) | BLOCKED | P1.1 | Rapport comparatif | Matrice réduite | Labo |
| P1.7 | POC 4B — Relais SMTP (si 4A NO-GO ou pour comparaison) | TODO | P1.5 | Rapport comparatif | Matrice POC 4B | — |
| P1.8 | POC 2 — Outlook classique + marqueur | BLOCKED | P1.1, P1.3 | Rapport survie marqueur | Matrice POC 2 | Labo, versions Outlook |
| P1.9 | POC 3 — OWA 2013 | BLOCKED | P1.1 | Rapport OWA 2013 | Matrice POC 3 | Labo |
| P1.10 | **Porte G1** — décision enforcement | TODO | P1.5–P1.7 | ADR-001 Accepté | — | — |
| P1.11 | POC 5 — Labos 2016 / 2019 / SE + répétition | TODO | P1.10 | Matrice de compatibilité qualifiée | Matrice POC 4 | Labo (2ᵉ forêt pour SE, cf. coexistence) |
| P1.12 | POC 7 — Authentification Windows | TODO | P1.1 | Rapport + config SPN | Tests auth | — |

## Phase 2 — Socle serveur central (après G1)

| ID | Chantier | Statut | Dépendances | Résultat attendu | Tests | Bloqueurs |
|---|---|---|---|---|---|---|
| P2.1 | Modèle de données + migrations versionnées | TODO | ADR-003 | Schéma v1, migrations | Intégration DB | Q-I05 (moteur DB) |
| P2.2 | Authentification + RBAC serveur | TODO | P1.12 | Rôles DSI/Communication/Périmètre/Lecture | Tests d'autorisation API | — |
| P2.3 | Synchronisation AD (LDAPS, filtres OU/groupes, cas limites §14) | TODO | P2.1 | Service de synchro | Intégration AD labo | — |
| P2.4 | Moteur de templates (industrialisation POC 1) | TODO | P1.3 | Bibliothèque v1 | Unitaires massifs | — |
| P2.5 | Moteur de règles + compilation des affectations | TODO | P2.4 | Décisions déterministes | Unitaires massifs + propriétés | — |
| P2.6 | Versionnement, publication, rollback | TODO | P2.5, P1.4 | Publications signées monotones | Intégration | — |
| P2.7 | Journal d'audit (chaîné, avant/après) | TODO | P2.1 | Audit inviolable « raisonnablement » | Unitaires + falsification | — |
| P2.8 | Gestion des secrets (DPAPI / magasin de certificats) | TODO | — | Aucun secret en clair | Scan + revue | — |

## Phase 3 — Exchange en production (après G1)

| ID | Chantier | Statut | Dépendances | Résultat attendu | Tests | Bloqueurs |
|---|---|---|---|---|---|---|
| P3.1 | Agent d'enforcement industrialisé par version | TODO | P1.10, P1.11 | 1 build par génération qualifiée | Matrice complète | — |
| P3.2 | Service de synchronisation local Exchange (récupération paquets, état, heartbeat) | TODO | P1.4 | Service Windows | Pannes réseau, rejeu | — |
| P3.3 | Console multi-serveurs + détection de dérive | TODO | P3.2 | Vue par serveur (§28) | Intégration | — |
| P3.4 | Adaptateurs OWA par version | TODO | P1.9, P1.11 | Publication OWA | Matrice POC 3 | — |
| P3.5 | Supervision + alertes (Event Log, email, syslog) | TODO | P3.2 | Alertes fail-open etc. | Injection de pannes | — |

## Phase 4 — Connecteur Outlook classique

| ID | Chantier | Statut | Dépendances | Résultat attendu | Tests | Bloqueurs |
|---|---|---|---|---|---|---|
| P4.1 | Spécification clean-room du connecteur | TODO | CR-001 | `docs/cleanroom/CLEANROOM_SPEC_outlook-connector.md` | Revue | Q-I01 (licence produit) |
| P4.2 | Connecteur (dépôt fichiers + registre + cache + hors ligne) | TODO | P4.1, P1.8 | Exécutable signé | Matrice POC 2 | Q-I07 (certificat) |
| P4.3 | MSI + ADMX/GPO | TODO | P4.2, ADR-007 | MSI signé, modèles ADMX | Déploiement GPO labo | Outillage MSI (licence) |

## Phase 5 — Interface d'administration et éditeur

| ID | Chantier | Statut | Dépendances | Résultat attendu | Tests | Bloqueurs |
|---|---|---|---|---|---|---|
| P5.1 | UX : parcours, maquettes, terminologie métier | TODO | P2.x | Maquettes validées | Tests utilisateurs | Panel service communication |
| P5.2 | Éditeur par blocs (glisser-déposer) | TODO | P5.1, P2.4 | Éditeur | E2E navigateur, a11y | — |
| P5.3 | Règles, publication, aperçu « utilisateur réel » | TODO | P2.5, P2.6 | Écrans | E2E | — |
| P5.4 | Écrans DSI : serveurs, agents, synchro, paramètres | TODO | P3.3 | Écrans | E2E | — |

## Phase 6 — Packaging, installation, mise à jour, sauvegarde

| ID | Chantier | Statut | Dépendances | Résultat attendu | Tests | Bloqueurs |
|---|---|---|---|---|---|---|
| P6.1 | Installateur serveur + pré-vérifications + diagnostic post-install | TODO | P2.x | Assistant + rapport §32 | Installation à blanc | — |
| P6.2 | Installateur agent Exchange (signé, réversible) | TODO | P3.1 | Installation/désinstallation scriptées | Matrice | — |
| P6.3 | Mise à jour (migrations, sauvegarde préalable, rollback) | TODO | P2.1 | `UPGRADE.md` testé | N-1 → N, retour N-1 | — |
| P6.4 | Sauvegarde/restauration testée réellement | TODO | P2.1 | `BACKUP_RESTORE.md` | Restauration à blanc | — |
| P6.5 | Bundle hors ligne (checksums, SBOM, licences) | TODO | P1.2 | Bundle | Installation sans Internet | — |

## Phase 7 — Durcissement et qualification

| ID | Chantier | Statut | Dépendances | Résultat attendu | Tests | Bloqueurs |
|---|---|---|---|---|---|---|
| P7.1 | Tests de charge (5 000 boîtes, pics, publication massive) | TODO | P3.x | p50/p95/p99 publiés | Charge | Q-I09 |
| P7.2 | Sécurité : SAST, DAST, fuzzing MIME, revue permissions | TODO | P2–P5 | Rapport | Sécurité | — |
| P7.3 | PRA/PCA : tests de perte (base, clé, agent, serveur) | TODO | P6.4 | Procédures testées | Exercices | — |

## Phase 8 — Release V1

| ID | Chantier | Statut | Dépendances | Résultat attendu | Tests | Bloqueurs |
|---|---|---|---|---|---|---|
| P8.1 | Documentation complète (§45) | TODO | tout | Docs | Installation à blanc par un tiers | — |
| P8.2 | Contrôle final §65 + test PI §69 | TODO | tout | `RELEASE_CHECKLIST.md` coché | — | — |
| P8.3 | Release candidate signée | TODO | P8.2 | Artefacts + SBOM + checksums | — | Q-I07 |

## Après V1 (hors périmètre V1, architecture prête)

| ID | Chantier | Statut |
|---|---|---|
| P9.1 | Bannières / campagnes | TODO |
| P9.2 | Workflow de validation (rôle Valideur) | TODO |
| P9.3 | Exchange Online / Microsoft 365 | TODO |
| P9.4 | Autres messageries | TODO |
