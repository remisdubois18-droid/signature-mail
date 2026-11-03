# Signature Manager (nom de travail)

Plateforme **on-premise** de gestion centralisée des signatures de mail pour **Active Directory + Microsoft Exchange Server (2013, 2016, 2019, Subscription Edition) + Outlook classique / OWA**.

- La DSI installe l'infrastructure ; le service communication gère ensuite seul les modèles, les règles et la publication.
- Le connecteur Outlook affiche la signature pendant la rédaction ; un mécanisme Exchange sert de **filet de sécurité** pour qu'un message externe ne parte pas sans la signature institutionnelle.
- **Aucune panne du produit ne doit bloquer la messagerie** (fail-open, configuration locale signée, aucun appel réseau pendant le traitement d'un mail).

## État

**Phase 0 — cadrage.** Aucun code produit à ce jour : la consigne est de lever d'abord les risques structurants par des POC (enforcement Exchange en premier). Voir `STATUS.md`.

## Carte de la documentation

| Document | Contenu |
|---|---|
| `STATUS.md` | État courant, prochaine étape — **à lire en premier pour reprendre le projet** |
| `ROADMAP.md` | Phases, chantiers, dépendances, statuts |
| `TODO.md` | Actions de court terme |
| `docs/QUESTIONS.md` | Questions au commanditaire (BLOQUANT / IMPORTANT / NON BLOQUANT) |
| `docs/AUDIT_CADRAGE.md` | Décisions inventoriées, incohérences, risques |
| `docs/research/VERIFICATIONS.md` | Faits vérifiés (sources primaires) et niveau de confiance |
| `docs/POC_PLAN.md` | POC, métriques, seuils GO/NO-GO, portes de décision |
| `docs/ASSUMPTIONS.md` | Hypothèses de travail (jamais des faits) |
| `docs/adr/` | Décisions d'architecture (ADR-001 à ADR-009) |
| `ARCHITECTURE.md` | Architecture cible proposée et structure du dépôt |
| `COMPATIBILITY.md` | Matrice de compatibilité (rien n'est déclaré compatible sans test) |
| `THREAT_MODEL.md` | Modèle de menaces STRIDE |
| `TEST_STRATEGY.md` | Stratégie de test |
| `THIRD_PARTY_COMPONENTS.md`, `docs/legal/third-party-registry.yaml` | Licences des composants tiers |
| `CLEANROOM_REGISTER.md` | Traçabilité clean-room |
| `SECURITY.md`, `RELEASE_CHECKLIST.md`, `CHANGELOG.md` | Politique de sécurité, contrôle de release, historique |

Documents prévus plus tard (rédigés avec les chantiers concernés, cf. ROADMAP) : `INSTALLATION.md`, `ADMIN_GUIDE.md`, `OPERATIONS.md`, `TROUBLESHOOTING.md`, `BACKUP_RESTORE.md`, `UPGRADE.md`.

## Licence

Non décidée (ADR-009, Q-I01). Aucun droit d'usage n'est concédé à ce stade.
