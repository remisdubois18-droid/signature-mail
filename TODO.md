# TODO

Tâches de court terme. Vision d'ensemble : `ROADMAP.md`.

## En attente du commanditaire
- [ ] Q-B02 environnements de test ; Q-B04 domaine public + hôte exposé
- [ ] Réponses IMPORTANTES (`docs/QUESTIONS.md`), en particulier Q-I12 (exposition Internet), Q-I14 (remise directe + DKIM) et Q-I20 (livraison de la passerelle en paquet)

## Fait le 2026-11-17
- [x] P1.1 (partiel) solution .NET 10, lockfiles, CI build/test/audit
- [x] P1.2 POC 1 rendu ; P1.3 POC 6 paquets signés ; moteur de règles
- [x] Compilateur de publication ; serveur local + console web + import CSV ; paquet Windows testé en CI
- [x] P1.4 POC G1 : Postfix réel + milter C#, fail-open, mesures p50/p95/p99
- [x] Passerelle : signature DKIM, jeton de soumission, paquet Linux + image conteneur testée en CI

## Prochaines actions (réalisables maintenant)
- [ ] Passerelle : contrôle d'autorisation indépendant du module (service de politique Postfix « fermé »), pour R-23
- [ ] Passerelle : fuzzing MIME, endurance (au moins plusieurs heures en CI planifiée), corpus élargi
- [ ] Passerelle : métriques de supervision (taux de fail-open, refus, DKIM) exposées localement
- [ ] Console : export de la publication et de la clé publique au format attendu par la passerelle (une seule archive)
- [ ] CI : génération SBOM CycloneDX, scan de secrets
- [ ] Rendu : profils de sortie multiples (passerelle, Outlook classique, complément Outlook sans CSS en ligne, Gmail) avec **empreinte canonique identique** entre profils
- [ ] Rédiger la spécification clean-room de l'agent Outlook classique (CR-001) — documentation publique uniquement
- [ ] `tests/matrix/messaging-cases.md` (matrice des cas avec statut par plateforme)

## À vérifier à nouveau avant décision
- [ ] Pages officielles Microsoft/Google/Postfix lues directement (Q-N07)
- [ ] Google Workspace : ajout d'un en-tête personnalisé dans une règle de routage (Q-I19)
- [ ] DKIM après retour vers Exchange Online (POC G2)
- [ ] Comportement de la signature Gmail sur les réponses et sur mobile (POC C1)
- [ ] Comportement de Postfix si le milter s'interrompt au milieu d'un remplacement de corps (POC G1)
