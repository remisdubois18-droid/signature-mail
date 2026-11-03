# Stratégie de test

Statut : v0.1 (phase 0). Sera détaillée au fil des chantiers.

## Principes

- Pyramide : beaucoup d'unitaires rapides, de l'intégration ciblée, peu d'E2E mais sur les parcours critiques.
- Tout bug corrigé → un test de non-régression qui échouait avant le correctif.
- Aucune compatibilité annoncée sans test réel sur le build exact (cf. `COMPATIBILITY.md`).
- Les tests ne contiennent jamais de vraies données personnelles : profils synthétiques uniquement.

## Niveaux

| Niveau | Périmètre | Où | Quand |
|---|---|---|---|
| Unitaires | Moteur de règles, moteur de templates, conditions/replis, canonicalisation/empreinte, format et vérification de paquet, helpers | CI Linux + Windows | Chaque commit |
| Propriétés / fuzz | Moteur de règles (déterminisme, ordre d'évaluation, règle par défaut toujours atteinte), canonicalisation, parseur de paquet, détection de zone de réponse, MIME | CI | Chaque commit (budget court) + nocturne (budget long) |
| Golden files | Rendu HTML/texte de modèles de référence | CI | Chaque commit |
| Intégration | Base (migrations montantes/descendantes), API + RBAC, AD (OpenLDAP en CI pour le protocole, AD réel au labo), adaptateurs OWA | CI + labo | Chaque PR (CI) / chaque release (labo) |
| Agent hors Exchange | Cœur de l'agent testé avec un faux pipeline (corps HTML/texte/TNEF capturés au labo, anonymisés) | CI Windows | Chaque PR |
| Agent dans Exchange | Matrice POC 4 par version | Labo | Chaque release agent |
| E2E | Outlook → Exchange → destinataire ; OWA → Exchange → destinataire ; SMTP → Exchange → destinataire | Labo | Chaque release |
| Compatibilité | Chaque génération Exchange × versions Outlook disponibles | Labo | Chaque release |
| Charge / endurance | 5 000 boîtes, pics, publication massive ; 72 h d'endurance agent | Labo | Avant chaque release mineure |
| Pannes | Central arrêté, base arrêtée, AD injoignable, exception injectée, paquet corrompu, disque plein | Labo | Chaque release |
| Sécurité | SAST, SCA, scan de secrets, DAST console, tests d'autorisation API exhaustifs (matrice rôle × endpoint), fuzzing MIME | CI + labo | Chaque PR (SAST/SCA/secrets) ; release (DAST) |
| Installation | Installation à blanc, mise à jour N-1→N, rollback, désinstallation, restauration de sauvegarde | Labo | Chaque release |

## Tests d'acceptation de référence

1. **§66 Enforcement** : suppression de la signature par l'utilisateur → restaurée par Exchange (Outlook, OWA, mobile, SMTP applicatif).
2. **§67 Continuité** : central + base + AD arrêtés → Exchange continue, dernière config valide, alerte.
3. **§68 Panne du filet** : exception injectée → mail envoyé + erreur journalisée + alerte. Jamais de mail bloqué.

## Matrice des cas messagerie

La matrice exhaustive (cahier §11) sera maintenue dans `tests/matrix/messaging-cases.md` dès la phase 1, avec pour chaque cas : comportement attendu, automatisé (oui/non), versions testées, résultat.

## Mesures de performance

Pour la latence ajoutée par l'agent : p50 / p95 / p99, mesurés côté agent (chronomètre haute résolution, agrégé localement) **et** de bout en bout (horodatages de suivi des messages Exchange), avec et sans agent, à charge identique.
