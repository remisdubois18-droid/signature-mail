# Signature Manager (nom de travail)

Plateforme **auto-hébergée** de gestion centralisée des signatures de mail, **indépendante de la messagerie** : Microsoft 365, Google Workspace, Exchange on-premise et autres serveurs SMTP.

- Le service communication définit les modèles et les cible sur **un utilisateur, un groupe ou tous**.
- Des **connecteurs** remplissent automatiquement la signature dans les logiciels (Outlook, OWA, Gmail…) et la réécrivent si l'utilisateur la modifie.
- Une **passerelle de signature**, installée chez le client, **impose** la bonne signature à l'envoi : l'utilisateur ne peut pas envoyer sans elle, quel que soit son logiciel ou son appareil.
- Une erreur du produit ne bloque jamais un message (fail-open) ; la passerelle est déployée en haute disponibilité.

## État

État au 2026-11-18 : console web locale « mode poste » exécutable sous Windows (avec simulation de la passerelle et export du kit), et **passerelle de signature** (signature DKIM comprise) livrée en paquet Linux / image conteneur, validée avec un vrai Postfix (fail-open compris). 252 tests automatisés + parcours Chromium, tests Windows, Postfix et image conteneur en CI. Voir `STATUS.md`.

## Essayer la console (Windows)

Téléchargez l'artefact **SignatureManager-win-x64** de la dernière exécution CI réussie, extrayez-le, double-cliquez sur `SignatureManager.exe`. Guide pas à pas : `docs/GUIDE_DEMO_WINDOWS.md`. L'écran **Tester la passerelle** montre, sur le PC, ce que la passerelle fera de chaque message.

## Passerelle

Module milter pour Postfix qui impose la signature à l'envoi et signe en DKIM (ADR-011). Livrée en **paquet Linux** (artefact CI **sigmgr-gateway-linux-x64** : exécutable autonome + Dockerfile + unité systemd) ; installation et exploitation : `docs/GUIDE_PASSERELLE.md`.

Tests complets (machine de test uniquement : le premier réécrit la configuration Postfix de la machine, le second utilise Docker et le port 25) :

```bash
sudo tools/gateway-e2e.sh /tmp/e2e
```

```bash
sudo tools/gateway-container.sh /tmp/ct
```

Résultats du POC : `docs/research/POC_G1_RESULTATS.md`.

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
