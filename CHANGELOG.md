# Changelog

Format : [Keep a Changelog](https://keepachangelog.com/fr/1.1.0/) — versions : [SemVer](https://semver.org/lang/fr/).

## [Non publié]

### Ajouté (2026-11-17) — passerelle de signature (POC G1)
- `SigMgr.Gateway.Core` / `SigMgr.Gateway` : module milter C# pour Postfix ; application de la signature attendue (ajout, remplacement d'une signature modifiée ou d'un autre expéditeur, anti-doublon, placement sous la réponse) ; exclusions S/MIME, PGP, rapports, invitations, réponses automatiques ; contrôle d'intégrité des autres parties ; tampon anti-boucle authentifié (HMAC) ; fail-open (exception, budget de temps, module arrêté ou bloqué) ; rechargement à chaud de la politique signée.
- Test de bout en bout avec Postfix réel (`tools/gateway-e2e.sh`) exécuté en CI.

### Ajouté (2026-11-17) — console « mode poste »
- `SigMgr.Publishing` : compilateur de publication (règles + modèles + annuaire → variantes dédupliquées, empreintes, affectations par adresse, paquet signé).
- `SigMgr.Server` / `SignatureManager.exe` : serveur local et console web (qui reçoit quoi, éditeur de modèles avec aperçu en direct, règles, import d'annuaire CSV Excel, publications), données de démonstration fictives, clé de publication protégée par DPAPI, protections locales (127.0.0.1, Host, anti-CSRF, CSP).
- CI : paquet Windows autonome en artefact et test de fumée sur un runner Windows.

### Ajouté (2026-11-17) — premier code
- Solution .NET 10, dépendances verrouillées, CI GitHub Actions (build, tests, audit des vulnérabilités).
- `SigMgr.Signature.Core` : empreinte canonique des signatures, marqueurs de bloc, paquets de configuration signés ECDSA P-256 avec activation atomique.
- `SigMgr.Rendering` : moteur de rendu par blocs (HTML compatible clients mail + texte brut), champs dynamiques, conditions, validation.
- `SigMgr.Rules` : moteur de règles utilisateur / groupe / tous et compilation par adresse d'envoi.

### Modifié (2026-11-17)
- Réorientation multi-plateforme (ADR-010) : passerelle de signature auto-hébergée (ADR-011), routage et connecteurs par plateforme (ADR-012), annuaires et ciblage utilisateur/groupe/tous (ADR-013). ADR-001 remplacé ; ADR-002, 003, 006, 007, 008 révisés. Plan de POC, roadmap, compatibilité, questions, modèle de menaces et registre des licences mis à jour.

### Ajouté
- Phase 0 : audit du cahier des charges, vérifications techniques et licences, roadmap, plan de POC et critères GO/NO-GO, ADR initiaux (statut Proposé), modèle de menaces v0.1, stratégie de test, registre des composants tiers et registre clean-room.
