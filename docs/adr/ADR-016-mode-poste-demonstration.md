# ADR-016 — « Mode poste » : console de démonstration locale sous Windows

- **Statut** : Accepté
- **Date** : 2026-11-17
- **Liens** : ADR-015 (validation sans laboratoire), ADR-002, ADR-003, ADR-006, ADR-007

## Contexte

Le commanditaire veut **essayer le produit sur son poste Windows**, sans installation technique et sans laboratoire (ADR-015). Le serveur central cible (PostgreSQL, authentification, multi-utilisateurs) n'est pas nécessaire pour juger l'ergonomie, les modèles, les règles et le résultat.

## Décision

1. **Un exécutable Windows autonome** (`SignatureManager.exe`, .NET 10 autonome en fichier unique) : double-clic → serveur local + ouverture du navigateur. La console est **embarquée** dans l'exécutable : il fonctionne même s'il est lancé seul.
2. **Stockage en fichiers JSON** dans `%LOCALAPPDATA%\SignatureManager\poste`, avec écritures atomiques. La base PostgreSQL du mode serveur (ADR-003) remplacera cette implémentation derrière la même façade (`WorkspaceStore`).
3. **Données de démonstration fictives** au premier lancement (société « Exemple SA », domaine réservé `exemple.fr`).
4. **Sécurité adaptée à un usage local** :
   - écoute sur `127.0.0.1` uniquement ;
   - contrôle de l'en-tête Host (anti « DNS rebinding ») ;
   - en-tête anti-CSRF obligatoire et origine locale pour toute modification ;
   - CSP stricte (aucun script en ligne) ;
   - aucune donnée insérée par `innerHTML` dans la console ;
   - aperçus affichés dans une iframe sandbox sans scripts.
5. **Pas d'authentification en mode poste** : la console n'est joignable que depuis la session locale. L'authentification (OIDC / Kerberos) et les rôles arrivent avec le mode serveur.
6. **Clé de publication protégée par DPAPI** (portée utilisateur) sous Windows. Ailleurs (tests Linux), fichier aux droits restreints : acceptable en démonstration uniquement.
7. **Console v0 en JavaScript natif, sans dépendance ni étape de build**. L'éditeur glisser-déposer (P5.2) pourra justifier un framework ; ce choix sera tranché à ce moment-là, licences vérifiées.
8. **Distribution** : l'artefact « SignatureManager-win-x64 » est produit par la CI à chaque modification et **testé sur un vrai Windows** (runner GitHub `windows-2025`) : démarrage, console, publication, présence de la clé DPAPI, refus anti-CSRF.

## Conséquences

- L'exécutable n'est **pas signé** (Authenticode) : Windows SmartScreen affiche un avertissement. La signature dépend de Q-I07 (certificat) et est obligatoire avant toute diffusion à des tiers.
- Le mode poste n'est **pas** un mode de production : un seul utilisateur, pas d'audit, pas de sauvegarde automatisée.
- Le notice des composants tiers du paquet est un résumé ; les notices complètes du runtime .NET seront jointes au bundle de release (RELEASE_CHECKLIST §6).
