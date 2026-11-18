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
| Intégration | Base (migrations montantes/descendantes), API + RBAC, annuaires (OpenLDAP en CI, AD/Entra/Google en environnements de test), connecteurs de remplissage (API simulées en CI) | CI + labo | Chaque PR (CI) / chaque release (labo) |
| Passerelle locale | Postfix réel + milter en conteneurs, corpus MIME anonymisé, injection de pannes, conformité du protocole milter | CI Linux | Chaque PR |
| Console — parcours | Parcours du guide Windows dans Chromium : qui reçoit quoi, éditeur, Tester la passerelle (6 situations), modèle et règle modifiés puis simulés, publication, kit (`tests/e2e/console-smoke.cjs`) | CI Linux | Chaque PR |
| Passerelle — DKIM | Deux vérificateurs indépendants de notre signataire : MimeKit (unitaires, cas limites de canonicalisation) et dkimpy (après passage dans Postfix) | CI Linux | Chaque PR |
| Passerelle — paquet | Image construite depuis le paquet livré, comme chez le client ; configuration fermée par défaut, compte de service, relance, persistance, sonde, HA à secrets partagés (`tools/gateway-container.sh`) | CI Linux | Chaque PR |
| Intégration plateformes | Routage, anti-boucle, DKIM/DMARC, connecteurs (M365, Google, Exchange, Zimbra) | Environnements de test | Chaque release |
| E2E | Client (Outlook, OWA, Gmail, mobile, SMTP applicatif) → plateforme → passerelle → destinataire externe, par plateforme | Environnements de test | Chaque release |
| Compatibilité | Chaque plateforme × clients couverts (`COMPATIBILITY.md`) | Environnements de test | Chaque release |
| Charge / endurance | 5 000 boîtes, pics, publication massive ; 72 h d'endurance passerelle | Banc de charge | Avant chaque release mineure |
| Pannes | Central arrêté, base arrêtée, AD injoignable, exception injectée, paquet corrompu, disque plein | Labo | Chaque release |
| Sécurité | SAST, SCA, scan de secrets, DAST console, tests d'autorisation API exhaustifs (matrice rôle × endpoint), fuzzing MIME | CI + labo | Chaque PR (SAST/SCA/secrets) ; release (DAST) |
| Installation | Installation à blanc, mise à jour N-1→N, rollback, désinstallation, restauration de sauvegarde | Labo | Chaque release |

## Tests d'acceptation de référence

1. **§66 Blocage** : suppression ou modification de la signature par l'utilisateur → restaurée par la passerelle, sur chaque plateforme et chaque client couvert.
2. **§67 Continuité** : serveur central + base + annuaires arrêtés → passerelle et connecteurs continuent sur la dernière configuration valide, alerte.
3. **§68 Panne du filet** : exception injectée dans le module de la passerelle → mail envoyé inchangé + erreur journalisée + alerte. Jamais de mail bloqué.
4. **Passerelle arrêtée** (toutes instances) → retard mesuré, aucune perte ; contournement d'urgence rejoué.

## Matrice des cas messagerie

La matrice exhaustive (cahier §11) sera maintenue dans `tests/matrix/messaging-cases.md` dès la phase 1, avec pour chaque cas : comportement attendu, automatisé (oui/non), versions testées, résultat.

## Mesures de performance

Pour la latence ajoutée par la passerelle : p50 / p95 / p99, mesurés dans le module (chronomètre haute résolution) **et** de bout en bout (horodatages des en-têtes `Received` et suivi des messages de la plateforme), avec et sans passerelle, à charge identique.
