# ADR-009 — Licence du produit

- **Statut** : **Ouvert — décision du commanditaire requise (Q-I01)**
- **Date** : 2026-11-03
- **Liens** : cahier §35–§38, §69 ; `THIRD_PARTY_COMPONENTS.md` ; CR-001

## Contexte

La licence du produit conditionne les composants tiers utilisables (catégorie B), les obligations de publication de sources et le modèle commercial. Tant qu'elle n'est pas décidée, la politique la plus restrictive s'applique (H-012).

## Options

| Option | Conséquences principales |
|---|---|
| **Propriétaire commerciale** | Maîtrise totale ; seules les licences catégorie A sont utilisables sans précaution ; aucun code copyleft intégré ; clean-room pour le connecteur Outlook |
| Open source permissive (MIT/Apache-2.0) | Adoption facilitée ; modèle économique par support/services ; catégorie B toujours problématique (copyleft) |
| Open source copyleft (EUPL-1.2, AGPL…) | Compatible avec l'EUPL de Set-OutlookSignatures **sur le papier**, mais la DLL propriétaire de ce dernier reste non intégrable ; obligations de publication des sources pour toute distribution et, avec EUPL/AGPL, pour l'usage en réseau |
| Double licence | Complexité juridique (accords de contribution) |

## Recommandation

**Propriétaire commerciale**, cohérente avec l'objectif « conserver la maîtrise juridique du produit ». Elle est compatible avec tous les candidats retenus (catégorie A) et ne change rien au choix clean-room pour le connecteur (déjà imposé par la DLL propriétaire de Set-OutlookSignatures).

## Décision

À prendre par le commanditaire.
