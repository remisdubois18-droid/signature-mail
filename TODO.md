# TODO

Tâches de court terme. La vision d'ensemble est dans `ROADMAP.md`.

## En attente du commanditaire
- [ ] Recevoir la note de cadrage V3 (Q-B01) → l'auditer ligne à ligne contre `docs/AUDIT_CADRAGE.md`
- [ ] Réponses aux questions BLOQUANTES et IMPORTANTES (`docs/QUESTIONS.md`)

## Prochaines actions (dès G0)
- [ ] P1.2 Créer la solution .NET (`src/`, `tests/`), CI GitHub Actions Linux + Windows, lockfiles NuGet (`packages.lock.json`), scan de secrets, SCA, génération SBOM CycloneDX
- [ ] P1.3 POC 1 : modèle de blocs JSON → HTML email-safe + texte ; tests golden ; linter liste blanche
- [ ] P1.4 POC 6 : `SigMgr.Signature.Core` (netstandard2.0) — manifeste, signature ECDSA, vérification, activation atomique ; tests de corruption/rejeu
- [ ] P1.1 Rédiger `lab/README.md` : topologie labo A (Exchange 2013 [+2016]) et labo B (2019 + SE), prérequis, scripts
- [ ] Tableau de capture : corps de messages réels produits par Outlook/OWA (anonymisés) pour tester l'agent hors Exchange
- [ ] P4.1 Démarrer la spécification clean-room du connecteur Outlook (documentation publique uniquement)
- [ ] Créer `tests/matrix/messaging-cases.md` (matrice §11 avec statut par version)

## À vérifier à nouveau avant décision
- [ ] Ed25519 dans la BCL .NET 10 (non bloquant : ECDSA P-256 retenu)
- [ ] Compatibilité binaire d'un agent compilé contre Exchange 2019 CU15 sur Exchange SE (même lignée 15.2 ?) — **à tester, ne pas supposer**
- [ ] Rôle RBAC Exchange minimal pour `Set-MailboxMessageConfiguration` sur d'autres boîtes
