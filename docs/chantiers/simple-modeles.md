# Chantier S1 « Simple d'abord » — Modèles de signature (catalogue, création, éditeur)

Brief : `docs/chantiers/SIMPLE.md` (règle commune en 10 points). Parti du commit a78e8f2, branche
`worktree-agent-a72eb4feb7f8fb62f`. Fichiers modifiés : `view-templates.js`, `view-templates.css`, `ui-modeles-commun.js`,
`ui-modeles-editeur.js`, nouveau `ui-modeles-apercu.js` (champ « Aperçu pour… »). Aucun changement de `core.js`,
`app.css`, `index.html`, `app.js`, ni du serveur (C#) : règles métier, API et droits inchangés.

## Captures (bloc-notes de session, dossier du chantier)

Racine : `/tmp/claude-0/-home-user-signature-mail/fc1fe5fc-a557-5607-a5ee-1ba80136d26c/scratchpad/s1-modeles/captures/`

- `avant/` : console construite depuis a78e8f2 ; `apres/` : version finale. Même situation (annuaire réaliste de
  80 personnes, complément « Noël à Montval » affecté au groupe Communication), mêmes noms de fichiers :
  `1-catalogue`, `2-creation`, `3-editeur-classique` (+ `-apercu` sur tablette), `4-editeur-complement`, chacun en
  `-ordinateur` (1440 × 900) et `-tablette` (820 × 1180) ; `-page` = page entière.
- `etats/` (après seulement) : menu « ⋯ » ouvert, détails d'utilisation et « Nom, police et couleurs » dépliés, liste
  « Ajouter un bloc », bloc ouvert + liste « Aperçu pour… », lignes masquées, erreur dans « Vérifications », mode expert.

## Catalogue (`#/templates`)

| Avant | Après | Où retrouver ce qui a quitté l'écran |
|---|---|---|
| Phrase d'explication de 2 lignes sous le titre | Titre + « Créer un modèle » ; explication dans « ? Comment ça marche ? » | Aide repliée sous le titre |
| Compteur « 4 modèles » | Supprimé (affiché seulement pendant une recherche : « 2 modèle(s) sur 9 ») | — |
| « Modifier » bleu sur chaque carte (N boutons bleus) | « Modifier » discret ; seul « Créer un modèle » est bleu | — |
| « ⋯ Plus » | « ⋯ » (même menu, nom accessible « Plus d'actions pour « … » ») | — |
| État sur chaque carte (« Publié (version 3) », « Jamais publié »…) | État seulement s'il y a quelque chose à publier : modèle affecté, jamais publié ou modifié | « Publié (version N) » : pastille de l'éditeur, écran Publications |
| « HTML expert » | Retiré de la carte | Éditeur : « Réglages avancés » s'ouvre d'office sur le mode expert |
| « N erreur(s) » en pastille **et** dans la miniature | Pastille seulement (miniature : « Aperçu indisponible ») | — |
| « 248 bénéficiaires aujourd'hui · 290 à partir du 1er mars » | « Reçu par 248 personnes · 290 à partir du 1er mars » ; « Personne aujourd'hui · 42 à partir du … » ; « Affecté à personne » | Le nombre ouvre toujours « Qui reçoit quoi » filtré (avec retour) |
| Ligne « Affectation « Tous les utilisateurs » » (liens) | Retirée de la carte | Infobulle du nombre ; menu « ⋯ » → « Voir l'affectation « … » » (une entrée par affectation, avec retour) ; éditeur → « Détails » |

Menu « ⋯ » : Affecter cette signature · Voir l'affectation « … » · Renommer… · Dupliquer · Supprimer… (refus expliqué
avec liens si le modèle est utilisé). Clavier inchangé : flèches, Origine/Fin, Échap (rend le focus), Tab.

## Fenêtre « Créer un modèle »

| Avant | Après |
|---|---|
| « 1. Choisissez un point de départ (vous pourrez tout modifier ensuite) : » | « Point de départ » |
| 5 cartes avec description de 2 à 4 lignes chacune, sur 2 rangées | 5 cartes (miniature + nom) sur une rangée ; **une** description visible : celle du point de départ choisi (chaque description reste lue par les lecteurs d'écran et en infobulle) |
| « 2. Nom du modèle » + « Le nom sert à le retrouver… ; il n'apparaît pas dans la signature. » | « Nom du modèle » + « Il n'apparaît pas dans la signature. » (évite une confusion) |
| « Rien n'est créé tant que vous n'avez pas cliqué sur « Enregistrer » dans l'éditeur. » | Retiré : la pastille « Pas encore enregistré » de l'éditeur (infobulle : « Le modèle sera créé à votre premier « Enregistrer »… ») et l'avertissement en quittant le disent |
| « Continuer vers l'éditeur » | « Continuer » |

Comportement inchangé : rien n'est créé avant « Enregistrer » ; nom obligatoire ; choix au clavier ; Échap ferme.

## Éditeur (`#/templates/<id>`, `#/templates/nouveau?…`)

Premier écran (1440 × 900) : **3 blocs** — l'en-tête, la carte « Modifier » à gauche, la carte « Aperçu » à droite
(avant : en-tête, encadré « Modèle utilisé », carte « Type, nom, police et couleurs », aperçu, « Vérifications »).

| Avant | Après | Où le retrouver |
|---|---|---|
| Titre « Modifier le modèle « X » » / « Nouveau modèle « X » » | Titre « X » + pastille d'état ; à droite Annuler · Rétablir · Enregistrer (inchangés, Ctrl+Z/Y/S) | — |
| Encadré « Modèle utilisé » (phrase, liste des affectations, 2 boutons) toujours ouvert | Une ligne sous le titre : « Utilisé par 78 personnes · 90 à partir du 1er mars  **Détails ▾** » | « Détails » : phrase d'impact, affectations cliquables (période, bénéficiaires), « Voir les 78 bénéficiaires », « Affecter cette signature » |
| « Ce modèle n'est affecté à personne : vos modifications n'ont aucun effet… » + bouton | « Affecté à personne · Affecter cette signature » (lien-bouton) | — |
| Nouveau modèle : « Nouveau modèle : il sera créé à votre premier « Enregistrer »… » | Pastille « Pas encore enregistré » (infobulle) | — |
| Après enregistrement d'un modèle utilisé : encadré vert (impact, « Publier », 2 boutons) | Notification « Modèle enregistré. « Publier » l'enverra à 78 personnes. » | « Détails » de la ligne d'utilisation |
| Après création / enregistrement d'un modèle affecté à personne : encadré vert sur 3 lignes | Une ligne verte « Modèle « X » créé. Étape suivante : choisir qui le reçoit… » + « Affecter cette signature » | — |
| « Type de signature » : 2 grandes cartes avec description | 2 options compactes côte à côte + « ? » (explication), descriptions en infobulle | « ? » à droite des options |
| « Images à retirer… » : titre + paragraphe de 3 lignes + bouton | Une ligne : « Images à retirer de leur signature [Choisir l'image à retirer…] ? » ; vignettes et « Ne plus la retirer » dessous | « ? » de la ligne |
| Nom du modèle + aide, police, taille, 3 couleurs toujours visibles | Replié : « Nom, police et couleurs — Arial, 13 px ■ ■ ■ » (le résumé montre le résultat) | Clic sur la ligne ; un nom manquant à l'enregistrement l'ouvre et y place le curseur |
| « Structure de la signature » + phrase sur le glisser-déposer | « Contenu de la signature » + « ? Comment ça marche ? » (blocs, ↑ ↓ ⧉ ✕, poignée, flèches, lignes masquées) | Aide repliée |
| 4 boutons (↑ ↓ ⧉ ✕) sur **chaque** bloc | Boutons sur le bloc ouvert seulement ; la poignée ⠿ (glisser, flèches du clavier) reste sur chaque bloc | Ouvrir le bloc |
| « Ajouter un bloc » : 10 boutons toujours visibles | Un bouton « + Ajouter un bloc » qui ouvre la liste (icône, nom, aide courte ; clavier : flèches, Entrée, Échap) | — |
| Réglages d'un bloc : tailles, couleurs, lien, notes d'aide, 15 boutons « informations » toujours visibles | Essentiel visible (texte, valeur, image, texte de la bannière, adresse…) ; « Insérer une information de la personne (…) » replié ; « Plus d'options — taille, couleur, lien, affichage sous condition » | Dans chaque bloc ouvert ; « Plus d'options » s'ouvre d'office si le bloc a une condition |
| Image : bouton PC + « ou l'adresse d'une image déjà en ligne : » + champ | Bouton PC ; « ou l'adresse d'une image déjà en ligne » replié (ouvert si une adresse est utilisée) | — |
| « Aperçu pour… » : liste déroulante **et** champ de recherche | Un seul champ : affiche la personne ; un clic ou une frappe ouvre la liste (profils d'essai, puis annuaire, 300 noms au plus, la recherche couvre tout l'annuaire) | — |
| Note « C'est la signature exacte… » sous l'aperçu | « ? À propos de l'aperçu » | Aide repliée |
| Lignes masquées : phrase + liste | Une ligne repliable « 2 lignes masquées pour Jean Martin (information vide) » ; liste cliquable dedans ; pastille « Masqué » et explication dans le bloc inchangées | — |
| Carte « Vérifications » avec encadré vert « Aucun problème… » | Sans problème : une ligne verte « ✓ Aucun problème détecté… » ; en cas de problème : encadré « Vérifications — 1 erreur à corriger » (chaque erreur ouvre son bloc) | — |
| « Réglages avancés — HTML (mode expert) » | Inchangé (replié en bas à gauche) | — |

Fonctions vérifiées présentes (parcours) : Annuler/Rétablir (texte, déplacement, suppression, mode expert), type
complète/complément, images à retirer, police et couleurs, mode expert HTML, blocs (ajout, déplacement clavier et souris,
duplication, suppression annulable), aperçu ordinateur/téléphone/texte, « Aperçu pour… » personne ou profil d'essai,
lignes masquées expliquées, vérifications et erreurs cliquables, impact d'un modèle utilisé, « Affecter cette signature »,
renommer/dupliquer/supprimer, création sans modèle fantôme, saisie protégée, onglets Modifier/Aperçu sur tablette.

Correction au passage : l'éditeur de condition écrivait « null » sous « Toujours afficher ce bloc » (défaut antérieur,
`replaceChildren(…, null)`).

## Sélecteurs changés (pour la fusion)

`ux-parcours-complet.cjs` (non modifié) : **aucun des sélecteurs qu'il utilise n'a changé**, il passe tel quel. Il
utilise `#tpl-create`, `.tpl-create-dialog .tpl-starter[data-starter="banniere"]`, `.tpl-starter-radio[value="banniere"]`,
`#tpl-create-name`, `.block-card[data-type="banner"]`, `.block-toggle`, `input[placeholder^="Ex. : Portes ouvertes"]`,
`input[placeholder="https://www.votre-site.fr/evenement"]`, `#tpl-preview-search` (désormais le champ unique « Aperçu
pour… » : `fill` y choisit la première personne trouvée, comme avant) et `#tpl-next #tpl-assign` (toujours présent après
la création).

Changés ou retirés :
- `#tpl-preview-for` (liste déroulante) : retiré → `#tpl-preview-search` puis `#tpl-preview-list [data-value="p:<id>"]`
  ou `[data-value="essai:<profil>"]` (`role="option"`).
- `.tpl-palette`, `.tpl-palette-item` : retirés ; `button[data-add="<type>"]` existe toujours mais dans la liste ouverte
  par `#tpl-add-block`.
- `#tpl-name`, couleurs et police : dans `details#tpl-style`, replié (ouvrir `#tpl-style > summary`).
- `#tpl-issues .ok-box` → `#tpl-issues .tpl-ok` ; titre `.tpl-checks-title` seulement en cas de problème ; `#tpl-checks`
  est dans la carte d'aperçu.
- `#tpl-impact` : `details.tpl-usage-fold` (résumé « Utilisé par N personnes », contenu `.tpl-usage-body`), ou
  `.tpl-usage-line` avec `#tpl-impact-assign` (modèle affecté à personne), vide pour un nouveau modèle.
- `#tpl-next` : seulement pour un modèle affecté à personne (création comprise).
- Titre `h1` : le nom seul (avant « Modifier le modèle « X » »).
- Boutons `button[aria-label^="Monter|Descendre|Dupliquer|Supprimer"]` d'un bloc : seulement sur le bloc ouvert.
- `details.block-advanced` : « Plus d'options » ; contient maintenant tailles, couleurs, lien d'image, taille des
  icônes en plus de l'affichage sous condition.
- `.tpl-chips` : `details` replié ; adresse d'image en ligne dans `details.tpl-inline-more`.
- `#tpl-placement` : `div` (était un `fieldset`) ; radios `#tpl-placement-Replace` / `#tpl-placement-AppendToPersonal`
  inchangés.
- Catalogue : `.tpl-rules` retiré ; « Modifier » n'est plus `button.primary` (classe `.tpl-edit`) ; textes
  « Reçu par N personnes » / « Personne aujourd'hui » / « Affecté à personne » (avant « N bénéficiaires aujourd'hui » /
  « Aucun bénéficiaire aujourd'hui » / « Aucune affectation : personne ne reçoit ce modèle ») ; `.tpl-count-link` porte
  un `title` (affectations) ; menu : entrée « Voir l'affectation « … » » en plus.
- Création : `.tpl-starter-desc` retiré (description en `.tpl-sr-only` + `.tpl-starter-chosen`) ; bouton « Continuer ».

Parcours adaptés : `ux-modeles.cjs`, `editeur.cjs` (même intention, nouveaux emplacements, quelques vérifications
ajoutées : un seul bouton bleu au catalogue, menu « Ajouter un bloc » au clavier, actions absentes d'un bloc fermé,
« Vérifications » absent sans problème, détails d'utilisation repliés, choix au clavier dans « Aperçu pour… »).
`ux-complement.cjs` passe sans modification.

## Tests

- `dotnet test --solution SignatureManager.slnx` : vert (518 tests : 510 réussis, 8 ignorés, 0 échec).
- `tools/console-e2e.sh <captures> tests/e2e/ux-modeles.cjs tests/e2e/editeur.cjs tests/e2e/ux-complement.cjs` : vert.
  Une première exécution a échoué sur `editeur` parce que S2 lançait au même moment `tools/console-e2e.sh` sur les
  mêmes ports fixes (5191+) : le parcours a parlé à la console de S2, dont le parcours réécrivait les affectations.
  Une deuxième, lancée pendant que je prenais des captures en parallèle, a dépassé un délai de 8 s dans `ux-modeles`
  (machine chargée). Relancé seul : vert (journal `…/s1-modeles/e2e-officiel.log`). Le script mériterait de vérifier
  que son port est libre (hors périmètre, `tools/`).
- Également verts avec ces changements (copie du script sur d'autres ports) : `console-smoke` (après l'adaptation
  ci-dessous), `ux-parcours-complet`, `admin-ux`, `console-partagee`.
- Captures des parcours : `…/s1-modeles/e2e-officiel/` (script officiel) et `…/s1-modeles/e2e-shots/`.

## Besoins hors périmètre

1. **`tests/e2e/console-smoke.cjs`** (parcours de la conversation principale) cliquait directement les 10 boutons
   « Ajouter un bloc » et la couleur « Accent ». Adaptation minimale de 3 lignes, **dans un commit séparé** (7b732a8) à
   garder ou reprendre : `await page.click('#tpl-add-block')` avant `button[data-add="text"]` et
   `button[data-add="image"]`, `await page.click('#tpl-style > summary')` avant la couleur « Accent ».
2. **`docs/GUIDE_DEMO_WINDOWS.md`, étape 2** (points 1, 3, 4) décrit les anciens emplacements. Proposition :
   - 1. « Chaque carte montre la signature et **qui la reçoit** (« Reçu par 79 personnes » : cliquez pour voir les noms) ;
     un état n'apparaît que s'il y a quelque chose à publier. Le menu **⋯** propose affecter, voir l'affectation,
     renommer, dupliquer, supprimer. »
   - 3. « À gauche, le **contenu** : cliquez sur un bloc pour ouvrir ses réglages (ses boutons monter, descendre,
     dupliquer, supprimer apparaissent alors) ; **+ Ajouter un bloc** ouvre la liste des blocs. À droite, l'**aperçu** :
     « Aperçu pour » une personne de l'annuaire ou un profil d'essai… »
   - 4. « … La police et les couleurs sont dans « Nom, police et couleurs » ; tailles et conditions dans « Plus d'options »
     de chaque bloc ; le HTML dans « Réglages avancés ». »
3. **Socle (`core.js` / `app.css`)**, suggestions :
   - `helpTip` : une option « compacte » (seulement le « ? », libellé pour les lecteurs d'écran) et un placement
     « l'explication s'ouvre sous la ligne » ; je l'obtiens par CSS dans `view-templates.css`
     (`display: contents` sur `.help-tip`).
   - Menu déroulant : `popupMenu` (dans `ui-modeles-commun.js`) et le `details.more-menu` des Affectations font la même
     chose ; un composant commun dans `core.js` harmoniserait les écrans (S2 peut le réutiliser).
   - `app.css` garde d'anciennes règles `.block-card` / `.block-head` (déjà signalé par le chantier B).
4. **Bloc-notes partagé entre chantiers** : les chantiers S1, S2 et S3 écrivent dans le même bloc-notes de session et
   S3 utilise aussi les ports 5301/5302 et les dossiers `ws-avant`/`ws-apres` à sa racine. Entre 14 h 52 et 15 h 08
   (2026-11-20), mes premiers essais ont utilisé ces mêmes ports et dossiers (dont un `rm -rf …/ws-apres` et un
   `pkill -f "server-apres/SignatureManager.dll"`) : les captures de S3 (et un serveur de S2 sous `s2/server-apres`)
   ont pu être perturbées pendant ce créneau. Depuis, S1 travaille uniquement dans `scratchpad/s1-modeles/` (ports
   5381-5389, arrêt par numéro de processus) et a refait ses captures « avant » depuis a78e8f2. Pour les prochains
   chantiers : un sous-dossier et une plage de ports par chantier.
5. **`tools/console-e2e.sh`** démarre ses consoles sur des ports fixes (5191+) sans vérifier qu'ils sont libres : deux
   chantiers qui le lancent en même temps se mélangent (voir « Tests »). Proposition : refuser un port déjà occupé, ou
   accepter une base de ports en variable d'environnement.

## Décisions ergonomiques prises seul (aucune règle métier ni droit touché)

- « Reçu par N personnes » au lieu de « N bénéficiaires aujourd'hui » (mot du brief : « 79 personnes ») ; « aujourd'hui »
  reste implicite et le changement à venir est sur la même ligne.
- État sur la carte seulement pour un modèle **affecté** jamais publié ou modifié : un modèle affecté à personne n'a rien
  à publier pour personne.
- « Modifier » des cartes et « Affecter cette signature » de l'étape suivante en boutons discrets (une seule action
  bleue par écran : « Créer un modèle » au catalogue, « Enregistrer » dans l'éditeur).
- Après l'enregistrement d'un modèle déjà utilisé, la notification remplace l'encadré vert (même information).

## Points à valider

- Lisibilité du « ? » seul pour « Type de signature » et « Images à retirer » auprès du service communication (le libellé
  complet est dans l'infobulle et pour les lecteurs d'écran).
- Libellé « Contenu de la signature » (avant « Structure de la signature »).
