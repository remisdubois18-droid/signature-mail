# Refonte — chantier R1 « Signatures et bannières »

Écran `#/templates` (catalogue, création, éditeur). Fichiers : `wwwroot/view-templates.js`, `view-templates.css`,
`ui-modeles-commun.js`, `ui-modeles-editeur.js`, `ui-modeles-apercu.js` et un nouveau module `ui-modeles-rapides.js`
(réglages rapides, importé par l'éditeur : rien à ajouter dans `index.html` ni `app.js`).
Une petite addition serveur en lecture seule dans `ServerApp.Templates.cs` (voir plus bas), avec son test.

Commits : `7f0df07` (refonte de l'écran, parcours adaptés), `5693d93` (finitions de mise en page).

## 1. Avant / après, écran par écran

### Catalogue (`#/templates`)

| Avant | Après |
|---|---|
| Titre « Modèles de signature », bouton « Créer un modèle » | Titre « Signatures et bannières » ; en tête, **les trois façons d'agir**, chacune avec son intitulé, sa phrase d'effet et un **schéma avant / après** dessiné (traits gris = signature personnelle, logo bleu = signature de l'organisation, bandeau = bannière, ancien logo jaune → nouveau logo) : « Utiliser une signature de l'organisation » → bouton bleu **« Créer une signature »** ; « Ajouter sous la signature de chacun » → **« Ajouter une bannière »** (`#/banniere`) ; « Retirer ou remplacer une image » → `#/image` |
| Une seule grille, compléments mêlés aux signatures | **Deux familles** : « Signatures de l'organisation » (placement `Replace`) et « Bannières et images ajoutées sous la signature » (`AppendToPersonal`), avec leur nombre et une phrase d'effet |
| Miniature d'un complément : « Signature écrite par X dans Outlook » | Bannière montrée sous un **« Exemple de signature personnelle »** (`personalExampleHtml`) ; image seulement retirée : l'ancienne image **barrée** et « le reste est conservé » |
| « Reçu par 3 personnes », « Personne aujourd'hui · 42 à partir du 1er mars », « Affecté à personne » | « **Reçue par 79 personnes** » (lien vers les personnes), « Reçue par 79 personnes jusqu'au 31 décembre inclus », « **Programmée du 1er au 31 décembre inclus pour 79 personnes** », « **Prévue pour 44 personnes** » (destinataires pas encore partis aux PC), « Destinataires en brouillon : rien n'est envoyé », « Arrêtée », « Terminée le … », « **Pas encore utilisée · Choisir les destinataires** » |
| Pastilles « Jamais publié » / « Modifié, pas encore publié », « Complément » | Pastille seulement s'il y a quelque chose à envoyer : « **Prête à envoyer** » (signature ou destinataires modifiés depuis le dernier envoi) ou « Brouillon » ; nature : « Bannière » / « Image retirée » ; erreurs |
| Menu ⋯ : Affecter, Voir l'affectation « X », Renommer, Dupliquer, Supprimer | Menu ⋯ : Choisir les destinataires, **Voir qui la reçoit**, « **Destinataires : Le groupe Ventes reçoit la signature « X »** » (phrase `ruleSentence`), « Mise en page détaillée… » (bannière de l'assistant), Renommer…, Dupliquer, Supprimer… |
| « Modifier » ouvre toujours l'éditeur | Une bannière qui a sa règle d'ajout (`layer: "Addition"`) s'ouvre dans **`#/banniere/<idRègle>`** (ou `#/image/<idRègle>` si elle ne fait que retirer une image) ; sinon l'éditeur |
| Dupliquer / supprimer un complément | Bannière de l'assistant : **Dupliquer** = copie en brouillon avec mêmes destinataires et dates (`POST /api/rules/{id}/action dupliquer`) puis assistant ; **Supprimer** = confirmation qui dit combien de personnes la perdront au prochain envoi, puis suppression de ses règles d'ajout et de la bannière. Signature choisie pour des destinataires : refus expliqué, liens vers ces destinataires |

### Création (« Créer une signature »)

| Avant | Après |
|---|---|
| « Créer un modèle » : 5 points de départ dont « Bannière sous la signature de chacun » | « Créer une signature de l'organisation » : **4 dispositions** avec aperçu et description visibles — « Avec logo et coordonnées », « Compacte, sans image », « Avec une bannière en bas », **« Vierge »** ; une ligne renvoie vers **« Ajouter une bannière »** pour une bannière sous la signature de chacun |
| « Nom du modèle » | « Nom de la signature » (« Pour la retrouver ici ; il n'apparaît pas dans la signature ») ; rien n'est créé avant « Enregistrer » (inchangé) |

### Éditeur (`#/templates/<id>`, `#/templates/nouveau?depart=…&nom=…`)

| Avant | Après |
|---|---|
| Type : bascule « Signature complète / Complément sous la signature de chacun » | Deux choix clairs avec **mini avant / après** : « **Signature de l'organisation** — remplace la signature de chacun » et « **Ajout sous la signature de chacun** — la signature personnelle est conservée ». Une bannière qui a sa règle d'ajout reste un ajout (premier choix grisé, expliqué). Avertissement si l'on change le type d'une signature déjà reçue |
| Logo, coordonnées, couleurs, bannière : à chercher dans la liste des blocs ; couleurs dans « Nom, police et couleurs » replié | **Réglages rapides** avant la liste détaillée : **Logo** (changer, retirer, ajouter en tête), **Coordonnées affichées** (cases Téléphone, Mobile, E-mail, Adresse, Site web : ajoutent ou retirent la ligne « libellé : valeur » au bon endroit ; une coordonnée écrite dans un texte est signalée « dans un texte »), **Couleurs** (5 jeux prêts à l'emploi + Texte / Accent / Liens), **Bannière** (image, texte, adresse au clic, retirer, ajouter). Pour une bannière : Bannière, **Images à retirer de leur signature** (image recherchée → « retirée »), Logo s'il y en a un, Couleurs. Tout passe par l'historique (**Annuler / Rétablir**, Ctrl+Z / Ctrl+Y) |
| « Nom, police et couleurs » | « **Nom et police** » (replié) |
| Contenu, conditions, colonnes, HTML expert | Inchangés, au second niveau : carte « Contenu de la signature » (tous les éléments, dans l'ordre ; « Plus d'options » de chaque bloc pour taille, lien, affichage sous condition ; colonnes), « Réglages avancés » (HTML expert). En mode expert, les réglages rapides disent qu'ils sont indisponibles |
| Aperçu d'un complément : « Signature écrite par X dans Outlook » | Aperçu toujours visible (volet collant ; onglets **Modifier / Aperçu** sur tablette, saisie conservée) ; une bannière y est montrée sous un « **Exemple de signature personnelle** » (`bannerPreview`), avec la légende ; images retirées : « l'image à retirer est enlevée … tout le reste est conservé » |
| « Utilisé par 79 personnes · Détails » (affectations, bénéficiaires) | « Reçue par 79 personnes · Détails » : ce que deviennent les modifications (« partiront au prochain envoi aux PC : elles concernent 79 personnes »), destinataires en **phrases** (avec « Ouvrir »), « Voir qui la reçoit », « Choisir d'autres destinataires ». Bannière de l'assistant : bandeau « Cette bannière a ses destinataires et ses dates. Les modifier dans l'assistant » |
| Après « Enregistrer » : « Modèle créé. Étape suivante… Affecter cette signature » ; modèle utilisé : notification « « Publier » l'enverra… » | Pas encore utilisée : « Signature « X » créée. Étape suivante : choisir qui la reçoit… Rien n'est envoyé aux PC » + bouton bleu **« Choisir les destinataires »** (`#/rules?nouvelle=1&modele=<id>`, ou l'assistant pour une bannière qui a sa règle). Déjà utilisée : encadré « **Modifications enregistrées. Elles partiront au prochain envoi aux PC** : N personnes concernées aujourd'hui. Rien ne change sur les PC avant que vous cliquiez sur « Envoyer aux PC », en haut à droite. » (destinataires en brouillon : « rien n'est envoyé aux PC tant que vous ne le décidez pas »). **Jamais d'envoi automatique** |
| « Enregistrer » toujours bleu | Un seul bouton bleu : « Enregistrer » tant qu'il y a quelque chose à enregistrer, sinon « Choisir les destinataires » |
| États « Publié (version N) », « Jamais publié »… | « Envoyée aux PC », « Modifiée, pas encore envoyée », « Pas encore envoyée », « Pas encore enregistrée » |
| Saisie protégée | Inchangée : `setLeaveGuard(fn, { save })` ; échec d'enregistrement : saisie gardée, message « … non enregistrée : <raison>. Vos modifications sont toujours à l'écran : réessayez avec « Enregistrer » (Ctrl+S). » |

Mots : plus aucun « modèle », « affectation », « publication / publier », « bénéficiaire », « annuaire » à l'écran (vérifié
par le parcours `ux-modeles`, qui échoue s'il en trouve un dans le catalogue ou l'éditeur). « Aperçu pour… » : groupe
« Personnes et services » (était « Annuaire »).

## 2. Ce qui a été déplacé, et où le retrouver

| Fonction | Avant | Maintenant |
|---|---|---|
| Couleurs Texte / Accent / Liens | « Nom, police et couleurs » (replié) | Réglages rapides › Couleurs (visibles), plus 5 jeux prêts à l'emploi |
| Nom, police, taille | « Nom, police et couleurs » | « Nom et police » (replié, sous les réglages rapides) |
| Images à retirer d'une signature personnelle | Ligne sous le type | Réglages rapides › « Images à retirer de leur signature » (mêmes identifiants) |
| Affecter cette signature | Menu ⋯, détails d'utilisation, après enregistrement | « Choisir les destinataires » aux mêmes endroits (+ ligne de la carte quand elle n'est pas utilisée) |
| Voir l'affectation « X » | Menu ⋯ | « Destinataires : <phrase> » dans le menu ⋯ et dans les détails d'utilisation (« Ouvrir ») |
| Créer un « complément » | Fenêtre de création | « Ajouter une bannière » (assistant) ; la mise en page détaillée reste possible : `#/templates/nouveau?depart=complement&nom=…`, ou type « Ajout sous la signature de chacun » dans l'éditeur, ou « Mise en page détaillée… » d'une bannière de l'assistant |
| Contenu détaillé (blocs) | Même carte que le type | Carte à part « Contenu de la signature », sous les réglages rapides |

Aucune fonction retirée.

## 3. Sélecteurs changés (pour les parcours que je ne possède pas)

- `console-smoke.cjs` : lignes 110 et 226, `text=Modèle enregistré.` → **`text=Signature enregistrée.`** (seul changement
  nécessaire : vérifié, le parcours passe avec ce seul remplacement). Les autres sélecteurs (`#tpl-add-block`,
  `button[data-add=…]`, `#tpl-dirty`, `#tpl-style > summary` puis libellé « Accent » suivi de son champ, désormais dans
  les réglages rapides et visible, `button.primary:has-text("Enregistrer")` quand il y a quelque chose à enregistrer,
  `#tpl-advanced > summary`, `.card:has(#expert-html) input[type=file]`, un seul `iframe.preview-frame`) sont conservés.
- `ux-parcours-complet.cjs` : passe sans changement (`#tpl-create`, `.tpl-starter[data-starter="banniere"]`,
  `#tpl-create-name`, `#tpl-preview-search`, `#tpl-next #tpl-assign`).
- `admin-ux.cjs` : ses attentes « Modèles de signature » (fil d'Ariane, titre d'onglet) viennent de `viewMeta` dans
  `core.js` (principal), pas de mon écran ; il échoue déjà plus haut sur l'en-tête (« Rien de publié »).
- Changés dans mes écrans :
  - titres de carte `.tpl-card h2` → **`.tpl-card h3`** (les familles portent les `h2`) ;
  - deux grilles : `#tpl-grid-signatures`, `#tpl-grid-bannieres` dans `#tpl-famille-signatures`,
    `#tpl-famille-bannieres` (un seul `.tpl-grid` n'existe plus) ; recherche `#tpl-search` ;
  - `#tpl-create` est dans la bande `.tpl-ways` (même identifiant, toujours bleu) ; nouveaux `#tpl-add-banner`
    (`#/banniere`), `#tpl-replace-image` (`#/image`) ;
  - `.tpl-edit` : était un `button.small`, devient un lien `a.btn-link.tpl-edit` (vers l'éditeur ou l'assistant) ;
  - `a.tpl-count-link` n'a plus d'infobulle « Affectation « X » » ; menu : `Affecter cette signature` →
    `Choisir les destinataires`, `.tpl-menu-rule` « Voir l'affectation « X » » → `.tpl-menu-rule[data-rule=<id>]`
    « Destinataires : <phrase> » ; nouveaux « Voir qui la reçoit », « Mise en page détaillée… » ;
  - pastilles : « Complément » → `.pill.tpl-kind` « Bannière » / « Image retirée » ; « Jamais publié » → « Prête à
    envoyer » ; éditeur `.tpl-state` : « Envoyée aux PC », « Modifiée, pas encore envoyée », « Pas encore envoyée »,
    « Pas encore enregistrée » ;
  - création : 4 `.tpl-starter` (plus de `complement`), `.tpl-starter-chosen` supprimé (description visible
    `.tpl-starter-desc`), lien `.tpl-create-other a[href="#/banniere"]`, erreur « Donnez un nom à la signature. » ;
  - type : `.tpl-placement-option` / `.tpl-segmented` → `.tpl-types .tpl-type` (radios `#tpl-placement-Replace`,
    `#tpl-placement-AppendToPersonal` inchangés) ;
  - réglages rapides `#tpl-quick` : `#tpl-quick-logo`, `#tpl-quick-contacts` (`#tpl-quick-contact-telephone|mobile|
    email|street|website`), `#tpl-quick-colors` (`.tpl-palette[data-palette=bleu|vert|bordeaux|orange|anthracite]`,
    `#tpl-quick-color-textColor|accentColor|linkColor`), `#tpl-quick-banner` (`[data-quick="banner:alt"]`,
    `[data-quick="banner:link"]`) ; `#tpl-removed`, `#tpl-removed-images` déplacés dedans (identifiants gardés) ;
  - `#tpl-save` perd la classe `primary` quand rien n'est à enregistrer ; `#tpl-assign` devient `primary`, texte
    « Choisir les destinataires » ; `#tpl-next.tpl-next-info` (signature déjà utilisée) ; `#tpl-impact-assign` :
    « Choisir les destinataires » / « Choisir d'autres destinataires » ; `#tpl-wizard-hint` ; carte des blocs
    `.tpl-structure-card` ;
  - notifications : « Modèle enregistré. » → « Signature enregistrée. » / « Bannière enregistrée. » ; « Modèle « X »
    créé. » → « Signature « X » créée. Rien n'est envoyé aux PC. ».

## 4. Besoins hors périmètre

Serveur (principal) :

1. **`GET /api/templates`** (chargé dans `state.templates`) ne renvoie que `id, name, blocks (nombre), errors` :
   `isBanner()` et la détection « image retirée » de `ruleSentence` (`ui-commun.js`) ne marchent donc jamais.
   Ajouter `placement` et `removeImages` (et, dans `ruleSentence`, accepter `blocks` sous forme de nombre comme le fait
   `isRemovalOnly` de `ui-modeles-commun.js`).
2. **Messages serveur encore en ancien vocabulaire**, affichés tels quels dans l'éditeur (« Vérifications », erreur
   d'enregistrement) : `ServerApp.Templates.cs` (« Donnez un nom au modèle. », « Modèle trop volumineux… », « Modèle à
   dupliquer introuvable. », « Ce modèle est utilisé par l'affectation… », « Point de départ inconnu. ») et
   `TemplateValidator` (« Seul un complément ajouté sous la signature… »). Noms des points de départ dans `DemoData`
   (« Modèle vierge », « Bannière sous la signature de chacun ») : la console les remplace par ses propres libellés.
3. **Supprimer une bannière et ses règles d'ajout en une fois** : aujourd'hui deux appels successifs
   (`POST /api/rules/{id}/action supprimer` puis `DELETE /api/templates/{id}`) ; un `DELETE /api/ajouts/{idRègle}`
   atomique serait plus sûr.
4. **Renommer** une bannière depuis le catalogue ne renomme que la bannière, pas sa règle (`rule.name`, montré dans
   « En cours ») : renommer les deux, ou laisser l'assistant le faire.
5. Addition faite (lecture seule, signalée) : `/api/templates/overview` renvoie `addition` (HTML de la bannière seule,
   sans la place de la signature personnelle) et `removeImages` ; test
   `TemplateCatalogUxTests.Catalogue_banniere_seule_et_images_retirees`. La miniature `thumbnail` et le point de départ
   `complement` gardent l'ancienne mention « Signature écrite par X dans Outlook » (plus affichée par mon écran).

Autres chantiers :

6. **Assistant `#/banniere/<idRègle>` et `#/image/<idRègle>`** (principal) : le catalogue et l'éditeur y envoient
   toute bannière qui a sa règle d'ajout. Une bannière sans règle (ancien complément, ou préparée dans l'éditeur)
   envoie « Choisir les destinataires » vers **`#/rules?nouvelle=1&modele=<id>`** : le formulaire de R2 doit alors créer
   une règle `layer: "Addition"` (bannière ajoutée sous la signature), ou l'assistant accepter `#/banniere?modele=<id>`
   — à trancher à la fusion.
7. **R2** : liens utilisés — `#/result/template:<id>` (« Voir qui la reçoit », nombre de personnes),
   `#/rules?regle=<id>` (destinataires d'une signature, y compris à dates : `#/campagne/<id>` serait peut-être plus
   juste une fois l'écran fait), `#/rules?nouvelle=1&modele=<id>`.
8. **Styles communs** des briques `bannerPreview` / `personalExampleHtml` (`.banner-preview`, `.preview-legend`) : absents
   de `app.css` ; j'ai stylé `.preview-legend` seulement dans l'aperçu de l'éditeur (`.tpl-preview-card`).
9. `viewMeta.templates.detail('nouveau')` (`core.js`) affiche « Nouvelle signature » aussi pour une nouvelle bannière
   (`depart=complement`) : mineur.
10. La mise en page utilise une requête de conteneur CSS (`@container`) pour le volet « Modifier » étroit : Edge et
    Chrome récents.

## 5. Tests

- `dotnet test --solution SignatureManager.slnx` : **531 tests, 0 échec** (530 + 1 nouveau ; 8 ignorés).
- `E2E_PORT=5814 tools/console-e2e.sh … tests/e2e/ux-modeles.cjs tests/e2e/editeur.cjs tests/e2e/ux-complement.cjs` :
  **les trois passent**.
  - `ux-modeles` (réécrit, même intention) : trois façons d'agir et leurs schémas, un seul bouton bleu, deux familles,
    utilisation réelle et retour, menu au clavier avec destinataires en phrase, refus de suppression expliqué,
    4 dispositions + lien vers l'assistant, brouillon jamais créé avant « Enregistrer », type avec avant / après,
    profil d'essai et lignes masquées, annuler / rétablir, **réglages rapides** (coordonnées décochées / ajoutées au bon
    endroit et masquées si vides, jeu de couleurs, logo ajouté en tête à la bonne taille, texte de bannière repris dans
    la liste détaillée — tous annulés par Ctrl+Z), erreur qui ouvre le bloc, enregistrement **sans envoi aux PC**,
    « Choisir les destinataires » seul bouton bleu, campagne « Programmée du … au … pour 2 personnes », bannière de
    l'assistant (famille, exemple de signature personnelle, ouverture dans l'assistant, « Mise en page détaillée »),
    signature utilisée (« partiront au prochain envoi aux PC »), tablette (onglets, saisie conservée), 3 000 personnes,
    et absence des mots interdits.
  - `editeur` : libellés adaptés (h3, « Pas encore utilisée », « Prévue pour 2 personnes », destinataires en phrase,
    couleurs dans les réglages rapides).
  - `ux-complement` : création guidée renvoyée vers « Ajouter une bannière » ; bannière préparée dans l'éditeur, aperçu
    sous l'exemple de signature personnelle, image recherchée « retirée », enregistrement, retour au type
    « Signature de l'organisation » puis Annuler, famille « Bannières », règle d'ajout → ouverture dans l'assistant et
    type verrouillé, envoi aux PC → plus de « Prête à envoyer », « Envoyée aux PC ».

## 6. Captures

Dossier : `/tmp/claude-0/-home-user-signature-mail/fc1fe5fc-a557-5607-a5ee-1ba80136d26c/scratchpad/r1/captures/`
(données réalistes « Ville de Montval », 80 personnes : signature de l'organisation, signature « Portes ouvertes »
programmée, bannière de Noël programmée et envoyée, bannière prête à envoyer, image retirée en brouillon).

- Avant : `avant-{ordinateur,tablette}-{1-catalogue,2-creation,3-editeur-signature,4-editeur-banniere,5-editeur-nouvelle}.png`,
  `avant-tablette-3b-editeur-signature-apercu.png`.
- Après : mêmes noms en `apres-…`, plus `4b-editeur-image-retiree`, `6-apres-enregistrement` (« Choisir les
  destinataires »), `7-signature-utilisee-enregistree` (« partiront au prochain envoi aux PC »), et
  `ux-modeles-reglages-rapides.png`, `ux-complement-editeur.png`, `ux-modeles-catalogue-apres.png`.
- Captures des parcours : `…/scratchpad/r1/e2e/`.
