# Signature Manager (nom de travail)

Plateforme **auto-hébergée** de gestion centralisée des signatures de mail, **indépendante de la messagerie** : Microsoft 365, Google Workspace, Exchange on-premise et autres serveurs SMTP.

- Le service communication définit les modèles et les cible sur **un utilisateur, un groupe ou tous**.
- Des **connecteurs** remplissent automatiquement la signature dans les logiciels (Outlook, OWA, Gmail…) et la réécrivent si l'utilisateur la modifie.
- Une **passerelle de signature**, installée chez le client, **impose** la bonne signature à l'envoi : l'utilisateur ne peut pas envoyer sans elle, quel que soit son logiciel ou son appareil.
- Une erreur du produit ne bloque jamais un message (fail-open) ; la passerelle est déployée en haute disponibilité.

## État

Premier incrément de code (2026-11-17) : bibliothèques de rendu, de règles et de paquets signés, 119 tests automatisés. Pas encore d'application exécutable. Voir `STATUS.md`.

## Construire et tester

Prérequis : SDK .NET 10.

```bash
dotnet restore SignatureManager.slnx --locked-mode
dotnet build SignatureManager.slnx -c Release --no-restore
dotnet test --solution SignatureManager.slnx -c Release --no-build
```

Après une modification volontaire du rendu, régénérer les fichiers de référence puis relire le diff :

```bash
SIGMGR_UPDATE_GOLDEN=1 dotnet test --project tests/SigMgr.Rendering.Tests
```

## Carte de la documentation

| Document | Contenu |
|---|---|
| `STATUS.md` | État courant, prochaine étape — **à lire en premier** |
| `ROADMAP.md` · `TODO.md` | Phases et chantiers · actions de court terme |
| `docs/QUESTIONS.md` | Questions au commanditaire |
| `docs/adr/` | Décisions d'architecture — commencer par **ADR-010** (réorientation), 011 (passerelle), 012 (plateformes), 013 (ciblage) |
| `ARCHITECTURE.md` | Architecture cible |
| `docs/POC_PLAN.md` | POC, seuils GO/NO-GO, portes de décision |
| `COMPATIBILITY.md` | Matrice par plateforme (rien n'est déclaré compatible sans test) |
| `docs/research/VERIFICATIONS.md` | Faits vérifiés et niveau de confiance (+ notes brutes) |
| `docs/AUDIT_CADRAGE.md` · `docs/ASSUMPTIONS.md` | Audit et risques · hypothèses |
| `THREAT_MODEL.md` · `SECURITY.md` | Menaces · politique de sécurité |
| `THIRD_PARTY_COMPONENTS.md` · `docs/legal/third-party-registry.yaml` · `CLEANROOM_REGISTER.md` | Licences et clean-room |
| `TEST_STRATEGY.md` · `RELEASE_CHECKLIST.md` · `CHANGELOG.md` | Tests · contrôle de release · historique |

Documents prévus avec les chantiers concernés : `INSTALLATION.md`, `ADMIN_GUIDE.md`, `OPERATIONS.md`, `TROUBLESHOOTING.md`, `BACKUP_RESTORE.md`, `UPGRADE.md`.

## Licence

Non décidée (ADR-009, Q-I01). Aucun droit d'usage n'est concédé à ce stade.
