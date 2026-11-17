# Signature Manager (nom de travail)

Plateforme **auto-hébergée** de gestion centralisée des signatures de mail, **indépendante de la messagerie** : Microsoft 365, Google Workspace, Exchange on-premise et autres serveurs SMTP.

- Le service communication définit les modèles et les cible sur **un utilisateur, un groupe ou tous**.
- Des **connecteurs** remplissent automatiquement la signature dans les logiciels (Outlook, OWA, Gmail…) et la réécrivent si l'utilisateur la modifie.
- Une **passerelle de signature**, installée chez le client, **impose** la bonne signature à l'envoi : l'utilisateur ne peut pas envoyer sans elle, quel que soit son logiciel ou son appareil.
- Une erreur du produit ne bloque jamais un message (fail-open) ; la passerelle est déployée en haute disponibilité.

## État

État au 2026-11-17 : console web locale « mode poste » exécutable sous Windows, et **passerelle de signature** validée avec un vrai Postfix (fail-open compris). 183 tests automatisés + tests de bout en bout Windows et Postfix en CI. Voir `STATUS.md`.

## Essayer la console (Windows)

Téléchargez l'artefact **SignatureManager-win-x64** de la dernière exécution CI réussie, extrayez-le, double-cliquez sur `SignatureManager.exe`. Guide : `docs/GUIDE_DEMO_WINDOWS.md`.

## Passerelle (aperçu technique)

Module milter pour Postfix qui impose la signature à l'envoi (ADR-011). Test complet avec un vrai Postfix (machine de test uniquement, réécrit la configuration Postfix) :

```bash
sudo tools/gateway-e2e.sh /tmp/e2e
```

Résultats : `docs/research/POC_G1_RESULTATS.md`.

## Construire et tester

Prérequis : SDK .NET 10.

```bash
dotnet restore SignatureManager.slnx --locked-mode
dotnet build SignatureManager.slnx -c Release --no-restore
dotnet test --solution SignatureManager.slnx -c Release --no-build
```

Lancer la console localement (toute plateforme) :

```bash
dotnet run --project src/server/SigMgr.Server -- --port 5080
```

Construire le paquet Windows :

```bash
tools/package-windows.sh out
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
