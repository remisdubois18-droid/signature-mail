# ADR-006 — Paquets de configuration signés, activation atomique, anti-rejeu

- **Statut** : Proposé (à confirmer par POC 6) — révisé le 2026-11-17 (ADR-010)
- **Date** : 2026-11-03
- **Liens** : cahier §7 ; ADR-005 ; `THREAT_MODEL.md` (T-05, T-06, T-12)

## Contexte

Les configurations publiées doivent être versionnées, atomiques, vérifiées, signées, conservées localement et rollbackables. Un paquet invalide, corrompu, incomplet, non signé ou signé par une clé inconnue doit être rejeté ; la dernière configuration valide reste active.

Contrainte forte : la vérification s'exécute **dans l'agent Exchange (.NET Framework 4.8)** et dans le connecteur Outlook.

## Options d'algorithme

| Option | Natif .NET Framework 4.8 | Natif .NET 10 | Commentaire |
|---|---|---|---|
| Ed25519 | Non (bibliothèque tierce nécessaire) | Non natif dans la BCL à ce jour (à re-vérifier) | Écarté : dépendance crypto tierce dans Exchange |
| ECDSA P-256 / SHA-256 | Oui (`ECDsa`/CNG) | Oui | **Proposé** |
| RSA-PSS 3072 / SHA-256 | Oui (`RSACng`) | Oui | Alternative acceptable |

Règle : aucune cryptographie maison ; uniquement les primitives de la plateforme.

## Format proposé

```
pkg-<installationId>-<version>/
  manifest.json      # version, installationId, émis_le, clé (kid), schéma, hachages SHA-256 de chaque fichier
  manifest.sig       # signature ECDSA P-256 sur les octets exacts de manifest.json
  data/*.json        # contenu (variantes, tables de décision), éventuellement compressé
```

- Signature sur les **octets exacts** (pas de canonicalisation JSON à reproduire côté client).
- `installationId` : empêche le rejeu d'un paquet d'une autre installation.
- `version` : entier strictement croissant. Un **rollback fonctionnel** = nouvelle publication (version N+1) reprenant le contenu de la version K. Un paquet de version ≤ version active est rejeté (anti-rejeu / anti-retour arrière malveillant).
- Clé privée : magasin de certificats Windows du serveur central, clé CNG **non exportable** (option : TPM / HSM). Jamais dans la base, jamais dans un fichier de configuration.
- Clés publiques de confiance : liste `trusted-keys` installée avec l'agent/le connecteur (par MSI, donc protégée par la signature de l'installateur et les ACL).

## Activation atomique (côté Exchange / poste)

1. Le service de synchronisation télécharge dans `staging/<version>/`.
2. Vérifie : signature du manifeste → clé connue → `installationId` → version > active → hachage de chaque fichier → validation de schéma.
3. Renomme `staging/<version>` en `packages/<version>` puis remplace le pointeur `current` par écriture dans un fichier temporaire + renommage atomique (même volume NTFS).
4. L'agent détecte le changement de pointeur **hors du chemin de traitement des mails** (minuterie), recharge et **re-vérifie** la signature (défense en profondeur), puis bascule la référence en mémoire de façon atomique (échange de référence immuable, pas de verrou dans le chemin chaud).
5. En cas d'échec à n'importe quelle étape : la version active reste en place, alerte émise.
6. Conservation des N dernières versions valides (défaut : 10) pour retour rapide manuel.

## Rotation de clé

- Chaque clé a un `kid`. La liste de confiance peut contenir 2 clés pendant une rotation.
- Rotation planifiée : déployer la nouvelle clé publique (mise à jour agent/connecteur) → signer avec la nouvelle clé → retirer l'ancienne.
- **Perte ou compromission de la clé privée** : procédure documentée dans `BACKUP_RESTORE.md` / `SECURITY.md` (révocation par mise à jour de la liste de confiance via installateur signé). La clé privée doit être sauvegardée hors ligne (séquestre) sinon toute perte impose un redéploiement de la liste de confiance sur tous les agents et postes.

## Décision (proposée)

ECDSA P-256/SHA-256, manifeste signé sur octets exacts, versions monotones, activation par pointeur atomique, re-vérification au chargement.

## Conditions de révision

POC 6 : temps de vérification, comportement en cas de coupure, taille de paquet.

## Révision 2026-11-17 (ADR-010)

- Les consommateurs du paquet complet sont désormais les **instances de passerelle** (et non plus les serveurs Exchange) ; les connecteurs reçoivent des tranches.
- Le serveur central pouvant tourner sous Linux, la clé privée de publication n'est plus forcément dans le magasin de certificats Windows : options par ordre de préférence — HSM / KMS du client (PKCS#11 ou API cloud), TPM, sinon fichier chiffré par une clé maîtresse fournie au démarrage (jamais stockée à côté). Le choix est documenté par mode de déploiement.
- La vérification dans la passerelle reste en .NET (ECDSA P-256 natif), sans dépendance tierce.
