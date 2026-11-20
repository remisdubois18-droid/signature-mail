# Chantier « Simple d'abord » — simplifier chaque écran sans perdre de fonction

Demande du commanditaire (2026-11-20) : « les pages ne sont pas assez intuitives, il y a trop d'information, on s'y perd.
Simplifie au maximum sans perdre en fonctionnalité. » Il est non technicien ; le public est le service communication.

## Règle commune (à appliquer à chaque écran)

1. **En-tête** : un titre ; au plus **une phrase courte** (≤ 12 mots) ou rien. Toute explication plus longue va dans
   `pageHeader({ ..., help })` (aide repliée « ? Comment ça marche ? ») ou `helpTip(texte)` (core.js), ou disparaît si
   l'écran se comprend seul.
2. **Une seule action principale** visible (bouton bleu). Les actions secondaires : bouton discret ou menu « ⋯ ».
3. **Montrer le résultat, pas le paramétrage** : listes en lecture ; les réglages s'ouvrent au clic, un à la fois.
4. **Divulgation progressive** : détails, historiques, explications, compteurs secondaires, réglages techniques →
   repliés (`<details>` « Détails », « Plus d'options », « Réglages avancés ») ou dans la fiche.
5. **Pas de doublon** : une information n'apparaît qu'une fois par écran.
6. **Au premier écran (1440 × 900)** : au plus 3 blocs visibles sans défiler, hors liste.
7. **Tableaux** : 3 à 4 colonnes utiles ; le reste dans la fiche, l'export ou une infobulle.
8. **États vides** : une phrase + un bouton. **Encadrés d'erreur ou d'avertissement** : seulement quand il y a un
   problème (sinon une simple ligne verte, ou rien).
9. **Textes d'aide sous les champs** : seulement s'ils évitent une erreur ; sinon supprimés ou dans le « ? ».
10. **Aucune fonction retirée** : tout ce qui existait reste accessible (au pire un clic de plus). Règles métier, API,
    droits : inchangés. Les identifiants (`id`) utilisés par les tests restent si possible ; sinon adapter les tests.

## Déjà fait dans la structure commune (conversation principale, ne pas refaire)

- Bandeau jaune « Modifications non publiées » supprimé ; la pastille de l'en-tête est cliquable (ouvre le bilan).
- Fil d'Ariane affiché seulement pour un élément ouvert (« Modèles de signature › Noël ») ; le menu indique l'écran.
- Menu sans intertitres ; « Tester la passerelle » rangé dans Paramètres.
- `helpTip(contenu)` et `pageHeader({ title, description, actions, help })` dans `wwwroot/core.js`.
- Bug « null » affiché dans l'éditeur sous le type de signature : corrigé.

## Répartition

| Chantier | Écrans | Fichiers (seul à les modifier) | Parcours à garder verts |
|---|---|---|---|
| S1 Modèles | catalogue, création, éditeur | `view-templates.*`, `ui-modeles-*.js` | `ux-modeles`, `editeur`, `ux-complement` |
| S2 Affectations | liste, formulaire, ordre, Qui reçoit quoi | `view-rules.*`, `view-result.*`, `ui-affectations-*.js` | `ux-affectations`, `regles-publications` (partie Affectations) |
| S3 Annuaire | liste, fiche, formulaire, import, AD | `view-directory.*`, `ui-annuaire-*.js` | `ux-annuaire`, `annuaire-ad` |
| Principal | structure, tableau de bord, publications, postes, paramètres, comptes | le reste | `admin-ux`, `postes`, `console-smoke`, `console-partagee`, `ux-parcours-complet` |

`ux-parcours-complet.cjs` traverse tous les écrans : ne le modifiez pas ; notez dans votre rapport les sélecteurs que
vous avez changés (la conversation principale l'adapte à la fusion). Pas de modification de `core.js`, `app.css`,
`index.html`, `app.js` : un besoin commun → le noter dans le rapport.

## Pistes par écran (point de départ, à juger sur place)

- **Catalogue** : titre + « Créer un modèle » ; carte = miniature, nom, une ligne « 79 personnes » (cliquable), état
  seulement s'il y a quelque chose à publier ; « Modifier » + « ⋯ ».
- **Éditeur** : en haut titre + Annuler/Rétablir/Enregistrer ; « Modèle utilisé » réduit à une ligne ; type de
  signature compact ; police et couleurs repliées ; « Ajouter un bloc » = un bouton qui ouvre la liste des blocs (pas
  12 boutons visibles) ; « Aperçu pour… » en un seul champ ; « Vérifications » seulement s'il y a un problème.
- **Affectations** : titre + « Nouvelle affectation » ; l'explication de la priorité dans « ? » ; ligne = phrase +
  « 79 personnes » + « Modifier » + « ⋯ » ; poignées et flèches d'ordre seulement en mode « Changer l'ordre ».
- **Formulaire d'affectation** : étapes compactes ; dans la vérification, le résumé d'abord, les listes de noms repliées.
- **Qui reçoit quoi** : recherche + « Filtres » (panneau) ; tableau Personne / Signature ; explication repliée.
- **Annuaire** : titre + « Ajouter une personne » + « ⋯ » (importer, Active Directory, exporter) au lieu d'onglets
  toujours visibles ; fiche : identité compacte, aperçu + une phrase d'explication, diffusion résumée en une ligne avec
  « Détails » ; « Modifier » + « ⋯ » (désactiver, supprimer).

## Méthode et conventions

- Partir du commit indiqué, dans votre copie (worktree). Lancer la console : `dotnet build src/server/SigMgr.Server -c
  Release -o <dossier>` puis `dotnet <dossier>/SignatureManager.dll --port <p> --workspace <dossier vide> --no-browser`
  (données de démonstration) ; données plus réalistes : `tests/e2e/donnees/ux-donnees.cjs` (`importDirectory`,
  `simulateAgent`). Captures **avant** puis **après** (Playwright, `require('playwright')`, 1440×900 et 820×1180,
  `locale: 'fr-FR'`) dans le bloc-notes de session ; les citer dans le rapport.
- JavaScript natif, aucune donnée par `innerHTML` (utiliser `h()`), aperçus par `previewFrame`, CSP `script-src 'self'`.
  Interface en français simple, clavier et tablette (820 px, pas de défilement horizontal) préservés.
- Tests : `dotnet test --solution SignatureManager.slnx` et `tools/console-e2e.sh <captures> tests/e2e/<fichier>.cjs`
  (parcours de votre chantier) verts. Adapter les parcours touchés (même intention, nouveaux emplacements).
- Rapport `docs/chantiers/simple-<chantier>.md` : avant/après par écran (ce qui a été replié, déplacé, retiré de l'écran
  et où le retrouver), sélecteurs changés, besoins hors périmètre.
- Commits dans votre branche, messages en français, terminés par :
  `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>` et
  `Claude-Session: https://claude.ai/code/session_01FeHsbiwYiJLrvhYMJVDeLM`
  (`git -c user.name="Claude" -c user.email="noreply@anthropic.com" commit …`). Pas de push, pas de pull request.

## Fusion (2026-11-20)

- Chantiers fusionnés : S3 Annuaire, S1 Modèles, S2 Affectations, plus la structure, le tableau de bord, Publications,
  Postes et Paramètres (conversation principale). Rapports : `simple-annuaire.md`, `simple-modeles.md`,
  `simple-affectations.md`.
- Besoins hors périmètre traités : ports libres dans `tools/console-e2e.sh` (`E2E_PORT`), `.link-button` et `.sr-only`
  définis une seule fois (`app.css`), colonne « Affectation » dans l'export « Qui reçoit quoi », guide de test Windows
  et guide d'installation mis à jour, curseur du premier champ conservé, Paramètres allégé (exemples dans les champs).
- Non repris (sans effet visible) : un composant « ⋯ » commun dans `core.js` — les trois menus (Modèles, Affectations,
  Annuaire) ont le même aspect ; fil d'Ariane pour `#/rules?regle=` (lien « ← Toutes les affectations » gardé).
- Vérification : 518 tests .NET (510 réussis, 8 OpenLDAP ignorés), 12 parcours Chromium verts ; captures avant / après
  des 12 écrans (1440 × 900, mêmes données) dans `artifacts/captures-simple/` (non versionné).
