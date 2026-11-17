# ADR-015 — Développer et valider sans laboratoire chez le commanditaire

- **Statut** : **Accepté** (contrainte du commanditaire, 2026-11-17)
- **Date** : 2026-11-17
- **Remplace** : la priorisation d'ADR-014 (qui supposait un tenant d'essai monté par le commanditaire)
- **Liens** : ADR-010, ADR-011, ADR-012, ADR-014

## Contexte

Le commanditaire **n'a pas le temps de réaliser d'action technique** (création de comptes, installation, tests). Son rôle se limite au pilotage. Il n'y aura donc ni laboratoire ni tenant de test monté de son côté.

Faits sur l'environnement de développement (vérifiés le 2026-11-17) :
- conteneur Linux Ubuntu 24.04 ; **.NET SDK 10** et **Postfix** (3.8) installables depuis les dépôts Ubuntu ; Docker disponible ; NuGet joignable ;
- pas de Windows, pas d'Outlook, pas de tenant Microsoft 365 ni Google ;
- je ne peux pas créer de compte Microsoft ou Google : il faut une identité, un moyen de paiement et l'acceptation de conditions par une personne.

## Ce qui est testable ici, automatiquement

| Composant | Testable ici ? | Comment |
|---|---|---|
| Moteur de rendu (HTML + texte), règles utilisateur/groupe/tous, paquets signés | **Oui, entièrement** | Tests unitaires, golden files, tests de propriétés |
| Console d'administration + API + base | **Oui** | Tests d'intégration, navigateur headless (Chromium installé) |
| Import d'annuaire CSV, LDAP | **Oui** (OpenLDAP en conteneur) | Tests d'intégration |
| **Passerelle** (Postfix réel + module) | **Oui, de bout en bout en local** | SMTP réel, corpus MIME synthétique, injection de pannes, mesures de latence |
| Connecteurs Microsoft Graph / API Gmail | Partiellement | Code conforme aux API documentées, tests contre des simulateurs ; **pas de validation réelle** |
| Complément web Outlook | Partiellement | Logique testée avec Office.js simulé et navigateur headless ; **comportement réel d'Outlook non vérifiable** |
| Complément COM / agent Outlook classique | Très partiellement | Compilation possible ; **exécution impossible** (pas de Windows ni d'Outlook) |

## Décision

1. **Tout ce qui est testable ici est construit et testé automatiquement**, avec une intégration continue qui rejoue tous les tests à chaque modification. Aucune action du commanditaire n'est requise.
2. **Ordre de construction** :
   1. socle commun, indispensable dans tous les cas : rendu, règles, paquets signés, console, annuaires CSV/LDAP ;
   2. passerelle, entièrement testable en local ;
   3. connecteurs et compléments, écrits d'après les documentations officielles et testés contre des simulateurs.
3. **La validation en conditions réelles est reportée à une phase pilote**, réalisée par un tiers : l'équipe informatique d'un premier client pilote, sur un petit groupe d'utilisateurs et en suivant nos guides pas à pas, ou un testeur prestataire mandaté par le commanditaire.
4. Le choix « mode poste d'abord » ou « passerelle d'abord » pour la **première livraison** sera dicté par l'environnement du premier pilote (Microsoft 365, Google, Exchange). Le socle commun est le même dans les deux cas.
5. **Honnêteté de la matrice de compatibilité** : tout reste « NON TESTÉ » tant que la phase pilote n'a pas eu lieu. Aucune compatibilité n'est annoncée sur la seule base des simulateurs.

## Conséquences et risques

- **R-21** : défauts découverts seulement chez le pilote (comportements réels d'Outlook, de Gmail, d'Exchange Online). Mitigations :
  - pilote limité à un groupe d'utilisateurs : règle de flux Microsoft 365 ou unité organisationnelle Google ciblée, complément déployé à quelques personnes ;
  - fail-open systématique ;
  - retour arrière en une action, documenté ;
  - mode « contrôle à l'envoi » des compléments en avertissement plutôt qu'en blocage pendant le pilote.
- Le commanditaire devra **trouver un pilote ou mandater un testeur** : c'est une action de pilotage, pas une action technique.
- Les guides d'installation deviennent des livrables critiques : c'est l'équipe du pilote qui les exécutera.
