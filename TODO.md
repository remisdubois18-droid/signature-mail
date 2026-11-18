# TODO

Tâches de court terme. Vision d'ensemble : `ROADMAP.md`.

## En attente du commanditaire
- [ ] Q-B02 environnements de test ; Q-B04 domaine public + hôte exposé
- [ ] Réponses IMPORTANTES (`docs/QUESTIONS.md`), en particulier Q-I12 (exposition Internet) et Q-I14 (remise directe + DKIM)

## Fait le 2026-11-17
- [x] P1.1 (partiel) solution .NET 10, lockfiles, CI build/test/audit
- [x] P1.2 POC 1 rendu ; P1.3 POC 6 paquets signés ; moteur de règles
- [x] Compilateur de publication ; serveur local + console web + import CSV ; paquet Windows testé en CI
- [x] P1.4 POC G1 : Postfix réel + milter C#, fail-open, mesures p50/p95/p99
- [x] Passerelle : signature DKIM, jeton de soumission, paquet Linux + image conteneur testée en CI
- [x] (18/11) DKIM et lignes longues ; console : « Tester la passerelle », kit passerelle, parcours Chromium en CI
- [x] (18/11) Agent Outlook classique (CR-001) ; signatures temporaires ; onglet Expert (HTML) ; logo choisi sur le PC ; signature tapée à la main remplacée par la passerelle

## À faire après le test du commanditaire (Outlook 2019)
- [ ] Confirmer sur Outlook 2019 : signature installée, logo intégré au message (dossier `_files`), remise en place, désinstallation (guide, étape 7)
- [ ] Passerelle : intégrer les images du PC dans le message (CID) quand aucune adresse d'hébergement n'est configurée
- [ ] Agent : fichier `.rtf`, signature différente par compte pour les réponses, taille de l'exécutable

## Prochaines actions (réalisables maintenant)
- [ ] Passerelle : contrôle d'autorisation indépendant du module (service de politique Postfix « fermé »), pour R-23
- [ ] Passerelle : endurance (au moins plusieurs heures en CI planifiée), corpus de messages réels élargi (fuzzing MIME de base fait le 18/11)
- [ ] Passerelle : métriques de supervision (taux de fail-open, refus, DKIM) exposées localement
- [ ] CI : génération SBOM CycloneDX, scan de secrets
- [ ] Rendu : profils de sortie multiples (passerelle, Outlook classique, complément Outlook sans CSS en ligne, Gmail) avec **empreinte canonique identique** entre profils
- [ ] Passerelle : mesurer l'heuristique « signature tapée à la main » sur un corpus réel (phase pilote, T-41)
- [ ] `tests/matrix/messaging-cases.md` (matrice des cas avec statut par plateforme)

## À vérifier à nouveau avant décision
- [ ] Pages officielles Microsoft/Google/Postfix lues directement (Q-N07)
- [ ] Google Workspace : ajout d'un en-tête personnalisé dans une règle de routage (Q-I19)
- [ ] DKIM après retour vers Exchange Online (POC G2)
- [ ] Comportement de la signature Gmail sur les réponses et sur mobile (POC C1)
- [ ] Comportement de Postfix si le milter s'interrompt au milieu d'un remplacement de corps (POC G1)
