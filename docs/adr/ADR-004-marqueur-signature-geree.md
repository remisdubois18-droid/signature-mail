# ADR-004 — Marqueur de signature gérée et vérification d'intégrité

- **Statut** : Proposé (à confirmer par POC 2, POC 3 et POC 4)
- **Date** : 2026-11-03
- **Liens** : cahier §10, `docs/POC_PLAN.md` (POC 2/3/4), ADR-005, `THREAT_MODEL.md` (T-08, T-09)

## Contexte

L'agent Exchange doit distinguer : signature absente, valide, obsolète, modifiée, d'un autre expéditeur, marqueur falsifié — sans appel réseau, sans doublon, de manière idempotente.

Un commentaire HTML `<!-- signature-managed -->` ne suffit pas : l'utilisateur peut supprimer la signature visible en conservant le commentaire (ou le copier depuis un autre message).

## Analyse : pourquoi un HMAC côté client ne protège rien

L'idée « marqueur + HMAC » suppose un secret. Si ce secret est connu du connecteur Outlook, il est présent sur **chaque poste** et extractible par tout utilisateur un peu motivé : le HMAC n'authentifie alors plus rien. Un secret partagé uniquement entre agents Exchange n'aide pas non plus, puisque c'est le client qui insère la signature.

**Conclusion : la validité ne doit pas reposer sur un secret, mais sur une comparaison avec ce que l'agent sait devoir trouver.** L'agent possède localement (paquet signé, ADR-005/006) la signature attendue pour chaque adresse d'expédition. Il n'a donc besoin du marqueur que pour **délimiter** le bloc, pas pour lui faire confiance.

## Options de délimitation (à mesurer en POC 2/3)

| Option | Description | Risque principal |
|---|---|---|
| D1 | Signets nommés début/fin (`<a name="smsig-b">` … `<a name="smsig-e">`) | Comportement de l'éditeur Word/OWA sur les signets à vérifier |
| D2 | `span` masqué (`display:none; mso-hide:all`) contenant un jeton | Texte masqué visible dans certains clients si le style est retiré ; filtres anti-spam |
| D3 | Commentaires HTML début/fin | Supprimés par certains éditeurs ; triviaux à recopier (sans gravité, cf. ci-dessus) |
| D4 | Attributs `id`/`class` sur le tableau de signature | Réécrits par Word (`MsoNormal…`) |
| D5 | Aucun marqueur : recherche de l'empreinte textuelle attendue | Coût CPU, ambiguïté de délimitation pour le remplacement |

Proposition : **D1 + D5 en repli**. D5 est de toute façon nécessaire pour le texte brut (pas de balisage possible ; on s'appuie sur le séparateur standard `-- ` de la RFC 3676 et l'empreinte).

## Format du jeton (proposé)

`sm1.<signatureVariantId>.<publicationVersion>`

- `sm1` : version du format.
- `signatureVariantId` : identifiant opaque de la variante compilée (pas de donnée personnelle).
- `publicationVersion` : numéro monotone de publication.

Pas de nom, pas d'adresse, pas de hachage d'adresse : l'expéditeur est déjà dans les en-têtes, et le marqueur ne doit pas créer de nouvelle donnée personnelle.

## Algorithme de vérification (agent)

1. **Zone de nouvelle rédaction** `R` : partie du corps située avant l'historique cité (heuristiques par client : séparateurs Outlook, OWA, texte « De : / From: », `-----Original Message-----`, etc.). Pour un nouveau message, `R` = corps entier. Les signatures présentes dans l'historique cité ne sont **jamais** modifiées.
2. Recherche de la paire de délimiteurs dans `R`.
3. Canonicalisation du bloc : extraction du texte visible, normalisation Unicode NFC, espaces insécables → espaces, compression des blancs, suppression des caractères de largeur nulle, + liste ordonnée des cibles de liens (`mailto:`, `tel:`, `https:`). Empreinte = SHA-256 de cette forme canonique.
4. Décision :

| Situation | Classification | Action par défaut |
|---|---|---|
| Aucun délimiteur dans `R` et empreinte attendue introuvable | **ABSENTE** | Insérer la signature attendue en fin de `R` |
| Aucun délimiteur mais texte canonique attendu trouvé dans `R` (marqueur perdu par l'éditeur) | **VALIDE (sans marqueur)** | Ne rien faire (anti-doublon) |
| Délimiteurs présents, empreinte ∈ empreintes acceptées pour l'expéditeur dans la publication courante | **VALIDE** | Ne rien faire |
| Empreinte ∈ empreintes d'une publication antérieure pour cet expéditeur (fenêtre de grâce) | **OBSOLÈTE** | Remplacer le bloc (paramétrable : accepter pendant N jours) |
| Empreinte connue mais pour **un autre** expéditeur | **MAUVAIS EXPÉDITEUR** | Remplacer le bloc par celle du bon expéditeur |
| Empreinte inconnue (texte modifié, partiellement supprimé, jeton recopié) | **MODIFIÉE / FALSIFIÉE** | Remplacer le bloc |
| Jeton illisible / format inconnu | **MARQUEUR INVALIDE** | Remplacer le bloc si fin de bloc délimitable, sinon insérer et journaliser |
| Délimiteur de début sans fin (ou inverse) | **INDÉLIMITABLE** | Ne rien supprimer ; insérer ; journaliser (risque de doublon visuel mesuré en POC) |

5. Après action, le résultat doit être **VALIDE** si l'on rejoue l'algorithme (idempotence testée systématiquement).

« Modifiée » et « falsifiée » ne sont pas distinguables sans secret et n'ont pas besoin de l'être : l'action est la même. La distinction n'a d'intérêt que statistique (journal agrégé, sans contenu).

## Décision (proposée)

Délimitation D1, détection par empreinte attendue (D5) en repli et pour le texte brut, aucun secret côté client, empreintes acceptées par expéditeur fournies par le paquet signé.

## Conséquences

- Le paquet de l'agent contient, par adresse d'expédition, les empreintes acceptées (courante + fenêtre de grâce) et le HTML/texte à insérer.
- Les modifications cosmétiques introduites par Outlook/Word (espaces, retours à la ligne) doivent être absorbées par la canonicalisation ; tout écart non absorbé provoque un remplacement (invisible pour le destinataire, mais mesuré : métrique « faux modifié » en POC 2).
- Le placement sous la réponse (et non en bas du fil) dépend de la détection de `R`, qui est heuristique : c'est un **risque majeur** (R-07) mesuré en POC 4.

## Conditions de révision

Si D1 ne survit pas à Outlook/OWA (POC 2/3), passer à D5 seul. Si la canonicalisation produit > 1 % de faux « modifiée », revoir la forme canonique.
