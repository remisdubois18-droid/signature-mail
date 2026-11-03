# STATUS

**Dernière mise à jour : 2026-11-03 — fin de session 1 (phase 0)**

## Terminé
- Audit du cahier des charges (72 sections) : `docs/AUDIT_CADRAGE.md` (19 constats A-01 → A-19, 13 risques R-01 → R-13).
- Vérification des hypothèses techniques Exchange / Outlook / OWA et des licences, sources primaires : `docs/research/VERIFICATIONS.md` + notes brutes.
- Roadmap complète, plan de POC avec seuils GO/NO-GO et portes G0 → G4.
- ADR 001 → 009 (statut Proposé, ou Ouvert pour la licence).
- Modèle de menaces v0.1, stratégie de test v0.1, matrice de compatibilité (tout « NON TESTÉ »), registre des composants tiers, registre clean-room, checklist de release.
- Questions regroupées : `docs/QUESTIONS.md` (3 BLOQUANT, 11 IMPORTANT, 7 NON BLOQUANT).

## Ce qui fonctionne
Rien d'exécutable à ce jour (choix délibéré : pas de code avant la levée des risques structurants).

## Ce qui ne fonctionne pas / bloque
- **Note de cadrage V3 non fournie** (Q-B01) : l'audit ligne à ligne de la note reste à faire.
- **Aucun labo Exchange accessible** (Q-B02) et **DLL Exchange de référence indisponibles** (Q-B03) : les POC 2/3/4/5 ne peuvent pas démarrer.
- learn.microsoft.com / support.microsoft.com / techcommunity.microsoft.com non joignables depuis l'environnement : vérifications faites via les dépôts sources de la documentation Microsoft et le Download Center (Q-N07).

## Tests effectués
Aucun (pas de code).

## Décisions et constats majeurs
1. **Fail-open vs « garantie »** : la promesse doit devenir une garantie mesurée avec exceptions comptabilisées (A-01).
2. **Relais SMTP non fail-open** par construction : pas de bascule automatique d'Exchange si le relais tombe (A-03). Option B rétrogradée en plan B.
3. **Option C ajoutée** : règles de transport natives comme ligne de base et plan de secours (A-04).
4. **Pas de HMAC côté client** : la validité de la signature est vérifiée contre la signature attendue, connue localement par l'agent (ADR-004).
5. **Configuration compilée côté serveur** : ni moteur de templates ni moteur de règles dans Exchange (ADR-005).
6. **.NET 10 LTS** pour le serveur (.NET 8 fin de support le 10/11/2026) ; .NET Framework pour l'agent, un build par génération Exchange (aucune garantie Microsoft de portabilité).
7. **Set-OutlookSignatures non intégrable** : EUPL-1.2 + DLL propriétaire obligatoire → clean-room (CR-001).
8. **New Outlook ne supporte pas Exchange on-premise** (doc Microsoft du 23/06/2026).
9. Exchange 2016/2019 ne reçoivent plus aucun correctif depuis la fin de l'ESU (octobre 2026) ; Exchange SE CU1 non publié.

## Risques principaux
R-02 (labo), R-01 (stabilité de l'agent), R-03 (survie du marqueur), R-05 (placement sous la réponse), R-04 (RTF/TNEF). Détail : `docs/AUDIT_CADRAGE.md` §3.

## Prochaine étape
1. Obtenir les réponses aux questions BLOQUANTES (porte G0).
2. En parallèle, sans attendre le labo : P1.2 (socle dépôt + CI + SBOM), P1.3 (POC 1 génération), P1.4 (POC 6 paquet signé).
3. Dès le labo disponible : POC 4A (agent) + POC 4C (règle native) sur la première génération Exchange choisie (Q-I09).
