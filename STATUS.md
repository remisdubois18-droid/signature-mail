# STATUS

**Dernière mise à jour : 2026-11-17 — session 2, fin du premier incrément de code**

## Cadre en vigueur
- Produit **multi-plateforme** (ADR-010) : remplissage des signatures dans les logiciels + blocage à l'envoi, ciblage **utilisateur / groupe / tous**, installé chez le client.
- **Aucune action technique du commanditaire** (ADR-015) : tout ce qui est testable est construit et testé automatiquement ici ; la validation réelle (Outlook, Microsoft 365, Gmail, Exchange) se fera en **phase pilote** menée par un tiers. Le commanditaire testera ce qui peut l'être sur son poste (console, aperçus) quand ce sera livrable.

## Terminé et testé
| Composant | Contenu | Tests |
|---|---|---|
| Socle | Solution .NET 10 (`SignatureManager.slnx`), versions centralisées, **dépendances verrouillées** (`packages.lock.json`), source NuGet unique, avertissements = erreurs, CI GitHub Actions (actions épinglées par empreinte de commit, audit des vulnérabilités) | Build Release OK |
| `SigMgr.Signature.Core` (netstandard2.0 + net10.0) | **Empreinte canonique** des signatures (ADR-004), **marqueurs** de bloc, **paquets signés ECDSA P-256** (ADR-006) : vérification complète, anti-rejeu, chemins sûrs, activation atomique, rechargement re-vérifié, purge | 56 tests |
| `SigMgr.Rendering` | Modèle par blocs (texte, champ, image, séparateur, espace, liens, mentions, colonnes), champs dynamiques `{{champ\|repli}}`, conditions d'affichage, lignes vides masquées, HTML conservateur (tableaux + styles en ligne), texte brut, validation en français, **liste blanche email** | 41 tests dont 8 golden files relus |
| `SigMgr.Rules` | Règles **tous / groupe / utilisateur**, exceptions, aucune signature, niveau de verrouillage, priorités, validation (règle par défaut obligatoire, doublons, règles masquées), **compilation par adresse** (alias, conflits, comptes désactivés) | 22 tests dont déterminisme (200 permutations) et 5 000 personnes × 50 règles |

**Total : 119 tests, 0 échec ; aucun paquet vulnérable connu.**

## Ce qui ne fonctionne pas encore
- Pas encore d'application exécutable : ni console web, ni API, ni base de données, ni import d'annuaire.
- Pas de passerelle ni de connecteurs.
- Le rendu n'a été vérifié que dans un navigateur (Chromium), pas dans Outlook ni Gmail.

## Décisions prises pendant l'incrément
- Tests sur **Microsoft.Testing.Platform** (`global.json`) avec xUnit v3 : la plateforme VSTest n'est plus supportée par le SDK .NET 10 avec xUnit v3.
- La bibliothèque partagée vise aussi netstandard2.0 (future réutilisation par l'agent Outlook classique) ; quelques règles d'analyse « API récente » y sont désactivées, avec justification dans le `.csproj`.
- Caractères non ASCII encodés en entités HTML dans la sortie : robustesse maximale quels que soient le jeu de caractères et le client.
- Priorité des règles : **1 = évaluée en premier** ; la première règle applicable décide.

## Risques
Inchangés (voir `docs/AUDIT_CADRAGE.md` §3–4). Le principal reste la validation réelle tardive (R-21, ADR-015).

## Prochaine étape
1. **Compilateur de publication** : règles + modèles + annuaire → variantes rendues + empreintes → paquet signé (assemble les trois bibliothèques).
2. **Serveur central minimal + console web** livrable sur le poste du commanditaire : import CSV, éditeur de modèle simple avec aperçu sur un utilisateur réel, règles, publication. Mode de démonstration sans base externe, à décider (SQLite pour la démo, PostgreSQL en production).
3. Passerelle locale (POC G1).
