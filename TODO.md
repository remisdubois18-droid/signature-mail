# TODO

Tâches de court terme. Vision d'ensemble : `ROADMAP.md`.

## En attente du commanditaire
- [ ] Q-B02 environnements de test ; Q-B04 domaine public + hôte exposé
- [ ] Réponses IMPORTANTES (`docs/QUESTIONS.md`), en particulier Q-I12 (exposition Internet) et Q-I14 (remise directe + DKIM)

## Fait le 2026-11-17
- [x] P1.1 (partiel) solution .NET 10, lockfiles, CI build/test/audit
- [x] P1.2 POC 1 rendu ; P1.3 POC 6 paquets signés ; moteur de règles

## Prochaines actions (réalisables maintenant)
- [ ] Compilateur de publication (règles + modèles + annuaire → variantes + empreintes → paquet signé)
- [ ] Serveur central minimal + console web + import CSV, livrable sur le poste du commanditaire
- [ ] CI : génération SBOM CycloneDX, scan de secrets
- [ ] P1.1 Solution .NET 10 (`src/`, `tests/`), CI GitHub Actions Linux + Windows, `packages.lock.json`, scan de secrets, SCA, SBOM CycloneDX
- [ ] P1.2 POC 1 : modèle de blocs → profils de sortie (passerelle, Outlook, complément, Gmail, texte) avec **empreinte canonique identique** entre profils
- [ ] P1.3 POC 6 : `SigMgr.Signature.Core` — manifeste, ECDSA P-256, activation atomique, tests de corruption/rejeu
- [ ] P1.4 POC G1 : conteneurs Postfix (`milter_default_action = accept` explicite) + milter C# ; banc d'essai SMTP ; corpus MIME ; injection de pannes ; mesures p50/p95/p99
- [ ] Rédiger la spécification clean-room de l'agent Outlook classique (CR-001) — documentation publique uniquement
- [ ] `tests/matrix/messaging-cases.md` (matrice des cas avec statut par plateforme)

## À vérifier à nouveau avant décision
- [ ] Pages officielles Microsoft/Google/Postfix lues directement (Q-N07)
- [ ] DKIM après retour vers Exchange Online (POC G2)
- [ ] Comportement de la signature Gmail sur les réponses et sur mobile (POC C1)
- [ ] Comportement de Postfix si le milter s'interrompt au milieu d'un remplacement de corps (POC G1)
- [ ] Fichier LICENSE de MimeKit au tag 5.0.0
