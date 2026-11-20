# Chantier S2 « Simple d'abord » — Affectations et Qui reçoit quoi

Brief : `docs/chantiers/SIMPLE.md` (règle commune en 10 points). Parti de `a78e8f2`. Fichiers modifiés :
`view-rules.js/.css`, `view-result.js/.css`, `ui-affectations-checks.js`, `ui-affectations-picker.js`,
`tests/e2e/ux-affectations.cjs`, `tests/e2e/regles-publications.cjs` (partie Affectations / Qui reçoit quoi seulement).
Aucune modification de `core.js`, `app.css`, `index.html`, `app.js`, des fichiers C# ni de `ux-parcours-complet.cjs`.
**Aucune règle métier, API ou droit modifié** : ordre d'évaluation, périodes (dates incluses), exceptions, verrouillage,
publication — tout est inchangé ; seul l'affichage change.

Captures (Playwright, `locale: 'fr-FR'`, données « Ville de Montval » de `tests/e2e/donnees/ux-donnees.cjs` :
`importDirectory`, affectation « Direction », campagne « Portes ouvertes — Conservatoire » du J+7 au J+20 avec la boîte
partagée en exception) dans le bloc-notes de session :
- avant : `/tmp/claude-0/-home-user-signature-mail/fc1fe5fc-a557-5607-a5ee-1ba80136d26c/scratchpad/s2/avant/`
- après : `/tmp/claude-0/-home-user-signature-mail/fc1fe5fc-a557-5607-a5ee-1ba80136d26c/scratchpad/s2/apres/`

| Vue | Fichiers (suffixe `-ordinateur` 1440×900, `-tablette` 820×1180 ; `-complet` = page entière) |
|---|---|
| Liste des affectations | `1-liste-*` |
| Formulaire (période + exception) | `2-formulaire-*` |
| Vérifier 3 dates | `3-trois-dates-*` (étape « Quand ? ») et `3-trois-dates-*-ecran` |
| Changement d'ordre (bilan avant validation) | `4-ordre-*` |
| Qui reçoit quoi, une personne ouverte (premier jour de la campagne, recherche « camille ») | `5-qui-recoit-quoi-*` ; sans filtre : `5b-*` |
| Après seulement : mode ordre sans changement, menu ⋯, nouvelle affectation, « À compléter », écart de « Tout le monde », réglages avancés, panneau Filtres ouvert, « Pourquoi » déplié, 420 px | `x-*` |

Scripts de capture : `…/scratchpad/s2/captures.cjs` et `extra.cjs` (mêmes vues avant et après).

## Avant / après, écran par écran

### 1. Liste des affectations (`#/rules`)

| Avant | Après | Où le retrouver |
|---|---|---|
| Description de 2 lignes (priorité expliquée) | Une phrase : « Qui reçoit quelle signature, et quand. » | Explication de la priorité dans « ? Comment ça marche ? » (en-tête) |
| Carte « Comment la priorité fonctionne » toujours affichée | Supprimée | Même aide « ? » (4 étapes + comment changer l'ordre) |
| Ligne sur 3 niveaux : nom en gris, phrase, « 42 bénéficiaires · 1 exception · Priorité 2 » ; à gauche poignée ⠿, numéro et ↑ ↓ | Ligne = **numéro · phrase · « 42 bénéficiaires » · Modifier · ⋯** ; sous la phrase, seulement ce qui apporte quelque chose : état (En cours, À venir, Terminée, Désactivée), « Par défaut », nom de l'affectation s'il ne répète pas la phrase, exceptions, « modifiable par la personne » | Nom toujours en infobulle de la ligne ; numéro = priorité (« Priorité n » n'est plus répété) |
| Poignées et flèches toujours visibles | Bouton discret **« Changer l'ordre »** dans l'en-tête ; poignées ⠿ et ↑ ↓ n'apparaissent qu'en mode ordre | `#order-mode` |
| « Pour toutes les personnes qu'aucune affectation… » sous « Tout le monde » | Pastille « Par défaut » | Infobulle de la pastille et aide « ? » |
| Encadré « À vérifier » en bas de page | En haut, et seulement s'il y a un problème | — |
| État vide : titre + texte | Une phrase + bouton « Nouvelle affectation » | — |

Inchangé : « Modifier » (lien), menu « ⋯ » (Dupliquer, Désactiver/Réactiver, Supprimer — chacun avec le bilan nominatif
dans la fenêtre de confirmation), nombre de bénéficiaires cliquable vers « Qui reçoit quoi » filtré, à la date de
référence (« pendant la campagne », « au dernier jour »), avec retour ; mise en évidence de l'affectation enregistrée.

### 2. Changement d'ordre (mode « Changer l'ordre »)

- Entrée : « Changer l'ordre » → encadré « Changer l'ordre » : une consigne (« Faites glisser ⠿ ou utilisez ↑ ↓. La plus
  haute décide. ») et « Terminer ». Les lignes montrent poignée, numéro et ↑ ↓ ; « Modifier » et « ⋯ » sont masqués le
  temps de réordonner.
- Dès qu'un déplacement est fait : « Nouvel ordre, pas encore enregistré », **bilan nominatif** (qui passe de « A » à
  « B », à partir de quelle date), « Annuler » (rétablit et quitte le mode) et « Valider le nouvel ordre » (actif une fois
  le bilan calculé). Bordure orange seulement dans ce cas (bleue sinon).
- Inchangé : glisser-déposer, boutons ↑ ↓ (le focus suit désormais aussi l'affectation déplacée avec ↑ ↓), flèches du
  clavier sur la poignée, annonce vocale, garde « ordre non enregistré » en quittant l'écran ou avec « Publier ».
- Retiré de l'encadré : la phrase d'explication (dans l'aide « ? »).

### 3. Formulaire d'affectation (`#/rules?regle=…`, `?nouvelle=1[&modele=…|&copie=…]`)

| Avant | Après | Où le retrouver |
|---|---|---|
| Description de 2 lignes sous le titre | Aucune | « ? Comment ça marche ? » sous le titre (vérification, période, exceptions, priorité) |
| 5 cartes séparées, grands titres | **Une seule carte, 5 étapes compactes** séparées par un filet | — |
| Étape 1 : « Aucune signature » avec texte d'exemple | Carte d'une ligne | Exemple en infobulle |
| Étape 2 : libellé au-dessus de la recherche + aide « adresse hors annuaire » ; phrase pour « Tout le monde » | Recherche seule (libellé lu par les lecteurs d'écran), indication dans le texte indicatif : « Nom ou adresse e-mail (même hors annuaire)… » | Nombre de personnes de « Tout le monde » : dans la vérification |
| Étape 3 : « Pendant une période (campagne, salon, congés…) », aide de 2 lignes, bouton « Vérifier 3 dates : veille, premier jour, lendemain de la fin » sur sa ligne | « Pendant une période » ; **« Vérifier 3 dates »** à côté des deux dates ; libellés « Premier jour (inclus) / Dernier jour (inclus) » conservés | Détail des 3 dates en infobulle du bouton et dans « ? » ; « à partir du / jusqu'au » dans « ? » |
| Étape 4 : « Aucune exception. », libellé + aide | Puces des exceptions (si présentes) + recherche « Exclure une personne, une adresse ou un groupe… » | Sens d'une exception dans « ? » |
| Étape 5 « Nom et priorité » : nom + aide, priorité + aide, « Réglages avancés » (verrouillage, active) | « Nom » ; **« Réglages avancés : priorité 2, imposée »** (valeurs lisibles sans déplier) contenant priorité, verrouillage, active | Priorité : « Réglages avancés » |
| Boutons Annuler · Supprimer cette affectation (encadré rouge) · Enregistrer | « Supprimer cette affectation » discret à gauche ; Annuler · **Enregistrer** à droite | `#rule-delete` |

Inchangé : recherche-sélection au clavier (flèches, Entrée, Échap), modèle présélectionné, lien vers le modèle (avec
retour), nom proposé automatiquement, liste « À compléter » avec retour à l'étape, message sous le champ, saisie
conservée après une erreur d'enregistrement, garde de sortie et enregistrement par « Publier ».

### 4. Vérification (colonne de droite ; sous le formulaire sur tablette)

Ordre de lecture : **phrase**, puis **« 42 recevront « Portes ouvertes » le 27 novembre (premier jour) »**, puis « Groupe
Conservatoire : 45 personnes dans l'annuaire » (en petit), puis l'écart.

- **Écart nommé** : jusqu'à 5 personnes, les noms et motifs restent affichés (c'est l'explication : « Camille Rousseau —
  reçoit « Signature classique » : l'affectation « Direction » est prioritaire ») ; au-delà, résumé (« 12 personnes ne la
  recevront pas : 2 exceptions, 10 servies par une affectation prioritaire. ») et noms repliés dans « Voir ces personnes
  et pourquoi ».
- **Bénéficiaires** : repliés (« Voir les 42 bénéficiaires »), comme avant.
- **Ce qui change** : n'apparaît plus pour une affectation ouverte sans modification (rien ne change) ; pour une nouvelle
  affectation ou une saisie modifiée, une ligne « Avec cette affectation : **42 personnes changent de signature** » dont
  la liste nominative est repliée. « Personne ne change » : simple ligne grise au lieu d'un encadré vert.
- Boîtes partagées incluses : la note reste (elle évite un oubli d'exception).

### 5. « Vérifier 3 dates »

- Retiré : « Le premier jour, 42 personnes reçoivent … (case surlignée) » (doublon de la case « Premier jour »).
- Verdict « la signature habituelle revient toute seule » : **ligne verte** (encadré seulement si problème : liste des
  personnes qui n'auraient pas la même signature).
- « N personnes désactivées ne sont pas comptées » : déplacé dans « Détail par personne » (replié, inchangé).
- Titre « Qui reçoit quoi à ces dates » (le nom du groupe n'est plus mis en minuscules).

### 6. Qui reçoit quoi (`#/result…`)

| Avant | Après | Où le retrouver |
|---|---|---|
| Description de 2 lignes | « La signature de chaque adresse, avant publication. » | « ? » : rien n'est envoyé avant publication, usage des filtres, contenu de l'export |
| Date « À la date du » + « Aujourd'hui » en haut à droite ; 2 listes déroulantes + « Effacer les filtres » toujours visibles | **Recherche + bouton « Filtres »** (pastille = nombre de filtres actifs) ; panneau : Signature, Affectation, À la date du (+ « Aujourd'hui ») ; filtres actifs en **puces retirables** (« Affectation : Portes ouvertes — Conservatoire ✕ », « Date : 27 novembre 2026 ✕ ») + « Effacer les filtres » | Panneau `#result-filters` (Échap le referme) ; les filtres restent dans l'adresse |
| « Signatures temporaires : changements le … » dans l'en-tête | Sous la barre de recherche (seulement s'il y a des campagnes) | — |
| Tableau 4 colonnes : Personne, Affectation, Signature, Verrouillage | **Personne / Signature** ; sous la signature, en petit : « par « Portes ouvertes — Conservatoire » » (lien) et « · modifiable par la personne » si c'est le cas | Verrouillage : « Pourquoi cette signature ? » et export (colonnes Règle appliquée, Verrouillage) |
| Détail : titre « Nom — adresse », 2 boutons, aperçu, « Pourquoi » déplié, « Version texte » | Nom, puis une ligne « adresse · Fiche de la personne · Tester avec cette personne » ; aperçu ; **« Pourquoi cette signature ? » replié** (son état est retenu d'une personne à l'autre) ; « Version texte » repliée | — |

Inchangé : recherche, filtres et date dans l'adresse (`?q=&template=&rule=&date=`, `#/result/rule:<id>`,
`template:<id>`, `template:none`) et retour depuis une fiche ou une affectation ; export filtré ; affichage par paquets de
200 ; liens vers fiche personne, modèle, affectation et chaque étape du parcours de priorité, avec retour.

### Inventaire : rien n'a disparu

Phrase par affectation, bénéficiaires cliquables, états, « Par défaut », exceptions, verrouillage ; changement d'ordre
(glisser, ↑ ↓, clavier) avec bilan nominatif ; Dupliquer / Désactiver / Réactiver / Supprimer avec bilan ; formulaire
guidé (signature, population avec recherche, période, exceptions, nom, priorité et verrouillage en avancé, active) ;
vérification avec écart nom par nom, bénéficiaires, ce qui change ; « Vérifier 3 dates » avec détail par personne ;
saisie protégée ; Qui reçoit quoi : filtres dans l'adresse, date, export, « Pourquoi cette signature ? », version texte,
liens avec retour. Tout est visible ou à un clic (aide « ? », « Réglages avancés », « Filtres », « Voir … », menu ⋯).

## Sélecteurs

### Utilisés par `ux-parcours-complet.cjs` : tous conservés
`#target-Group`, `#target-search`, `#target-search-liste`, `#target-selected`, `#period-period`, `#rule-from`,
`#rule-until`, `#rule-sentence`, `#exclusion-search`, `#exclusion-list`, `#check-population`, `#check-applied strong`,
`#check-gap` (son texte contient toujours les noms et motifs tant que l'écart est ≤ 5 personnes ; au-delà, les noms sont
dans un `<details>` replié et n'apparaissent plus dans `innerText`), `#check-dates`, `#timeline-verdict.ok-box` (classe
gardée, affichée comme une ligne verte), `#rule-save`, `#assign-list .assign-row:has-text(…)`, `.assign-who` (texte
« 42 bénéficiaires » inchangé, « pendant la campagne » dans le même lien), `#result-count` (même format).
Parcours vérifié vert sans modification.

### Changés (pour les autres parcours et la fusion)
- `.assign-meta` → **supprimé** : `.assign-sub` (état, nom s'il apporte quelque chose, exceptions, verrouillage) et
  `.assign-who-cell` (nombre de bénéficiaires). « Priorité n » n'est plus écrit : `.assign-rank` contient n.
- `.assign-name` : toujours présent (`textContent`) mais `hidden` quand tous ses mots figurent dans la phrase.
- `.drag-handle`, `.move` (↑ ↓) : **seulement après un clic sur `#order-mode`**. ↑ ↓ ont désormais `.move-up` / `.move-down`
  et sont dans `.assign-actions` ; `.assign-order` et `.assign-priority` n'existent plus.
- `#order-panel` : visible dès l'entrée en mode ordre (consigne + `#order-done` « Terminer ») ; bilan et `#order-cancel` /
  `#order-validate` comme avant ; « Annuler » quitte aussi le mode. `.order-help` supprimé (aide `.page-head .help-toggle`).
- Formulaire : `.form-step` ne sont plus des `.card` (une `.card.rule-form-steps`) ; `#rule-position` est dans
  `details.advanced` (cliquer `details.advanced summary`) ; libellés de `#rule-name`, `#target-search`, `#exclusion-search`
  en `.sr-only` ; nouveau `#rule-delete` ; texte du bouton `#check-dates` : « Vérifier 3 dates ».
- `#rule-changes` : vide pour une affectation non modifiée ; sinon `details.check-changes` (fermé) dont le résumé contient
  « N personnes changent de signature ».
- Bilans sans changement (`changesView`) : `p.ok-text` au lieu de `.ok-box` (même texte).
- Trois dates : `#timeline-title` est un `h3.small-title` ; la phrase « Le premier jour, … (case surlignée) » n'existe plus.
- Qui reçoit quoi : `#result-template`, `#result-rule`, `#result-date` (et « Aujourd'hui ») sont dans `#result-filters`,
  **replié par défaut** (ouvrir avec `#result-filters-toggle` ; `inputValue` fonctionne replié, pas `selectOption`) ;
  nouveaux `#result-active` (puces, `#result-reset`) ; tableau à 2 colonnes, affectation dans `.result-via a.result-rule` ;
  `#result-why` **fermé** par défaut (cliquer `#result-why summary`) ; détail : `h2` = nom seul ; version texte dans
  `details.result-text`. Le premier `a.date-link` de l'écran reste le lien « changements le … » (`console-smoke`).
- Clic au centre d'une ligne de « Qui reçoit quoi » : peut tomber sur un lien ; préférer focus + Entrée sur `tbody tr`.

## Tests

- `dotnet test --solution SignatureManager.slnx` : 518 tests, 510 réussis, 8 ignorés, 0 échec.
- `tools/console-e2e.sh <captures> tests/e2e/ux-affectations.cjs tests/e2e/regles-publications.cjs` : verts (3 000
  personnes : liste ≈ 0,3 s, formulaire ≈ 0,8 s, Qui reçoit quoi ≈ 0,8 s).
- Également verts, sans modification : `ux-parcours-complet`, `console-smoke`, `admin-ux`, `ux-modeles`, `ux-annuaire`,
  `editeur`.
- Ajouts aux parcours : pas de poignée au repos, aide repliée, une seule action principale, liste « ce qui change »
  repliée, priorité résumée dans « Réglages avancés », nom en doublon masqué, deux colonnes et puces de filtres dans Qui
  reçoit quoi, « Pourquoi » replié, Échap ferme le panneau « Filtres » et rend le focus. 420 px, 820 px : pas de
  débordement horizontal.

## Points à valider (affichage seulement)

- Nom d'affectation masqué dans la liste quand il répète la phrase (« Direction » sous « Le groupe Direction reçoit… ») ;
  il reste en infobulle et partout ailleurs (Qui reçoit quoi, explications, formulaire).
- Priorité déplacée dans « Réglages avancés » du formulaire (valeur affichée dans le résumé) ; la place par défaut reste
  « juste avant Tout le monde ».
- « Pourquoi cette signature ? » replié par défaut dans Qui reçoit quoi (le brief le demandait) : la phrase « grâce à
  l'affectation … » demande un clic de plus ; l'affectation qui décide reste lisible dans le tableau.

## Besoins hors périmètre (pour la conversation principale)

1. **`tools/console-e2e.sh` — ports fixes (5191, 5192…)** : plusieurs sessions sur le même poste lancent le script en même
   temps ; un parcours peut alors interroger la console d'une autre session (constaté : échec intermittent puis vert en
   relançant). Suggestion : base de port paramétrable (`SIGMGR_E2E_PORT`) ou recherche d'un port libre. Pour mes
   vérifications, j'ai aussi utilisé une copie du script décalée sur 5791+ (bloc-notes, `console-e2e-s2.sh`).
2. **Fil d'Ariane pour les écrans à paramètres** (`core.js`) : `#/rules?regle=<id>` n'a pas de `detail`, donc pas de fil
   « Affectations › Portes ouvertes ». J'ai gardé le petit lien « ← Toutes les affectations ». Suggestion : une fonction
   `setCrumb(libellé)` appelée par l'écran (comme `setPlaceLabel`), ou `pageHeader({ back })`.
3. **Menu « ⋯ » commun** : `button` (app.css) centre son contenu ; mon `.more-menu` corrige localement. Les écrans S1
   (catalogue) et S3 (annuaire) ont le même besoin : un `moreMenu(items)` dans `core.js` éviterait trois versions.
4. **Styles en double** : `.sr-only` et `.link-button` existent dans `app.css` et dans `view-rules.css` (chargé partout :
   sa version de `.link-button` impose 13 px à toute la console, comme avant ce chantier). À unifier dans `app.css`.
5. **Export CSV** (`ServerApp.Rules.cs`) : en-tête « Règle appliquée » → « Affectation » (vocabulaire de l'interface).
6. Quand `ux-parcours-complet.cjs` sera adapté : `#timeline-verdict` pourra perdre la classe `ok-box` (gardée pour
   compatibilité, affichée en ligne verte).
