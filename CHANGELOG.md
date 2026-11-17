# Changelog

Format : [Keep a Changelog](https://keepachangelog.com/fr/1.1.0/) — versions : [SemVer](https://semver.org/lang/fr/).

## [Non publié]

### Ajouté (2026-11-17) — premier code
- Solution .NET 10, dépendances verrouillées, CI GitHub Actions (build, tests, audit des vulnérabilités).
- `SigMgr.Signature.Core` : empreinte canonique des signatures, marqueurs de bloc, paquets de configuration signés ECDSA P-256 avec activation atomique.
- `SigMgr.Rendering` : moteur de rendu par blocs (HTML compatible clients mail + texte brut), champs dynamiques, conditions, validation.
- `SigMgr.Rules` : moteur de règles utilisateur / groupe / tous et compilation par adresse d'envoi.

### Modifié (2026-11-17)
- Réorientation multi-plateforme (ADR-010) : passerelle de signature auto-hébergée (ADR-011), routage et connecteurs par plateforme (ADR-012), annuaires et ciblage utilisateur/groupe/tous (ADR-013). ADR-001 remplacé ; ADR-002, 003, 006, 007, 008 révisés. Plan de POC, roadmap, compatibilité, questions, modèle de menaces et registre des licences mis à jour.

### Ajouté
- Phase 0 : audit du cahier des charges, vérifications techniques et licences, roadmap, plan de POC et critères GO/NO-GO, ADR initiaux (statut Proposé), modèle de menaces v0.1, stratégie de test, registre des composants tiers et registre clean-room.
