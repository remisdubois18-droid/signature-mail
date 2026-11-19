# Chantier C — Éditeur et modèles (étape L1.4) : rapport

Branche : `claude/lot1-editeur` (partie de `claude/funny-dijkstra-gda1ga`). Périmètre : `view-templates.js/css`,
`ServerApp.Templates.cs`, `src/server/SigMgr.Rendering/*`, plus un nouveau fichier `WorkspaceStore.Templates.cs`
(classe partielle, renommage). Aucun autre fichier de production modifié.

## Ce qui est fait

### Moteur de rendu (`SigMgr.Rendering`)
- **Bloc « Bannière »** (`type: "banner"`) : image de campagne (image du PC `asset:` ou https), texte obligatoire,
  **lien obligatoire**, 50 à 600 px de large, 10 à 300 px de haut. Rendu : `<a><img></a>` comme le logo (tableaux,
  styles en ligne). La version texte reçoit « texte (adresse) ».
- **Bloc « Réseaux sociaux »** (`type: "social"`) : liste de liens à libellé obligatoire ; **icône seulement si
  l'utilisateur en ajoute une** (aucune icône fournie par le logiciel). Sans icône : liens texte séparés par « | »
  (identique au bloc Liens) ; avec au moins une icône : une ligne de tableau, une cellule par réseau, icônes
  carrées 12 à 48 px, texte alternatif = libellé. Version texte : « LinkedIn (https://…) | … ».
- **Validation renforcée** : conditions d'affichage (champ connu, opérateur défini, valeur obligatoire pour
  « vaut / ne vaut pas », 200 caractères, 5 conditions au plus par bloc), listes de liens et de réseaux (12 au plus),
  messages en français simple avec un exemple. `TemplateValidator.CountBlocks` (blocs des colonnes compris).
- **Aucun changement du rendu existant** : les fichiers de référence « Golden » `classique-*` et `colonnes-*` sont
  identiques au bit près ; nouveaux fichiers `campagne-alice/bruno.html/.txt` relus (tableaux, styles en ligne,
  conformes à la liste blanche `EmailSafeHtmlPolicy`).

### API (`ServerApp.Templates.cs`)
- `GET /api/templates/overview` : pour chaque modèle, règles qui l'utilisent, **nombre de personnes qui le
  reçoivent aujourd'hui** (évaluation des règles, personnes actives), nombre d'erreurs, mode expert, **miniature**
  (rendu pour une personne qui reçoit le modèle, sinon la première de l'annuaire ; absente si le modèle a des erreurs).
  `GET /api/templates` reste inchangé (léger, utilisé par les autres écrans).
- `PUT /api/templates/{id}/name` : renommage. Noms validés côté serveur partout (création, enregistrement,
  renommage) : obligatoire, 80 caractères au plus, aucun caractère de contrôle.
- Duplication : « Copie de X », puis « Copie de X (2) »… ; modèle source inconnu → 404.
- Suppression : 404 si inconnu ; refus (409) **avec le nom des règles** qui utilisent le modèle.
- Enregistrement : un modèle hors limites dures (plus de 120 blocs, HTML expert de plus de 2 × la limite) est
  **refusé sans être écrit** ; les autres erreurs restent enregistrables (brouillon) et bloquent la publication, comme avant.

### Écran « Modèles » (`view-templates.js/css`)
- **Liste** en cartes : miniature réelle (iframe « sandbox » sans script), « Utilisé par la règle « … » · N personnes
  aujourd'hui », pastilles « HTML expert » / « N erreur(s) », boutons **Modifier, Dupliquer, Renommer** (en place,
  Entrée / Échap), **Supprimer** avec confirmation en place (plus de `window.confirm` sur cet écran) ; si une règle
  utilise le modèle, explication et lien « Ouvrir les règles » au lieu de la confirmation.
- **Éditeur** :
  - palette « Ajouter un bloc » (10 types avec symbole et aide) ;
  - blocs **repliables** avec résumé (repliés si le modèle a plus de 4 blocs), « Tout déplier / Tout replier » ;
  - **réordonner** : poignée ⠿ à glisser (souris), ou poignée sélectionnée + **flèches ↑ ↓** (et **← →** pour changer
    de colonne), boutons ↑ ↓ ; chaque déplacement est annoncé aux lecteurs d'écran ;
  - **dupliquer** un bloc ; **supprimer** avec « Annuler la suppression » ;
  - **colonnes** modifiables : 1 à 3 colonnes, largeur (vide = automatique), alignement vertical, espace entre colonnes,
    blocs dans chaque colonne, blocs glissables d'une colonne à l'autre ou vers / depuis le premier niveau
    (pas de colonnes dans une colonne) ; retirer une colonne **déplace ses blocs** dans la voisine (rien n'est perdu) ;
  - **affichage conditionnel** sur chaque bloc : « Toujours afficher » / « Afficher seulement si… » le champ (nom,
    fonction, service…) **est rempli / est vide / vaut / ne vaut pas** une valeur ; plusieurs conditions (« et si ») ;
    indication immédiate « Affiché pour / Masqué pour <personne de l'aperçu> » ;
  - **bannière** et **réseaux sociaux** (réseau choisi dans une liste — LinkedIn, Facebook, Instagram, X, YouTube,
    TikTok, Autre —, adresse, icône facultative choisie sur le PC) ;
  - **erreurs rattachées au bloc** : bordure rouge, pastille « N erreur(s) », message dans le bloc ; dans
    « Vérifications », emplacement lisible (« Bloc 2 (Colonnes) › colonne 2 › bloc 3 (Texte) ») et bouton
    « Voir le bloc » ;
  - **aperçu** par personne, en largeur **Ordinateur / Téléphone (360 px) / Version texte** ; c'est le HTML exact
    produit par le moteur de publication ;
  - indicateur « Modifications non enregistrées », **Ctrl+S**, enregistrement automatique quand on quitte l'éditeur
    par le menu, alerte du navigateur si on ferme l'onglet avec des modifications.
- Mode expert (HTML) et images du PC : inchangés (même code, mêmes contrôles) ; vérifiés par `console-smoke.cjs`.

## Décisions et pourquoi

1. **Bannière = bloc distinct** (et non une option du bloc Image) : le lien et le texte sont obligatoires, la largeur
   permise est plus grande (600 px, largeur usuelle des messages), et la bannière apparaît dans la version texte.
2. **Aucune icône de réseau fournie** : les logos des réseaux sont des marques avec leurs propres conditions
   d'utilisation ; le logiciel affiche du texte par défaut, l'utilisateur ajoute ses icônes s'il le souhaite.
3. **Réseaux avec icônes rendus en tableau** (une cellule par lien) plutôt qu'en images en ligne : rendu stable dans
   Outlook classique (moteur Word), comme les colonnes existantes.
4. **« N personnes aujourd'hui » calculé par l'évaluation des règles**, pas par la compilation de publication : le
   chiffre reste disponible même si un autre modèle contient des erreurs.
5. **Liste détaillée sur un point d'entrée séparé** (`/templates/overview`) : `loadAll()` (chargé à chaque écran)
   n'en paie pas le coût (une miniature rendue par modèle).
6. **Enregistrement automatique en quittant l'éditeur** (au lieu d'une fenêtre « voulez-vous quitter ? ») : moins de
   travail perdu pour un non-spécialiste ; un modèle enregistré n'est envoyé à personne tant qu'on ne publie pas.
7. **Confirmations en place** (dans la carte) plutôt que `window.confirm` : cohérent avec la demande du chantier F,
   sans dépendre des composants qu'il écrit en parallèle. À la fusion, elles pourront utiliser la fenêtre de
   confirmation commune.
8. **Poignée seule glissable** : la sélection de texte dans les champs d'un bloc reste possible.
9. **Libellés des blocs locaux à l'écran** (`BLOCKS` dans `view-templates.js`) : `BLOCK_TYPES` de `core.js` (chantier F)
   n'est pas modifié.

## Faits à confirmer 🟡

- 🟡 Affichage dans **Outlook 2019 classique** (destinataire) des nouveaux blocs : le HTML suit les mêmes règles que
  l'existant (tableaux, styles en ligne, `width`/`height` en attributs, `display:block` sur les images), mais n'a pas
  été vu dans un vrai Outlook ici (pas de Windows dans l'environnement). À vérifier par le commanditaire : une
  signature avec bannière et icônes, envoyée depuis Outlook vers Gmail et vers Outlook.
- 🟡 Mise à l'échelle des images par Outlook sur un écran réglé à 125 % / 150 % (comportement connu de Word pour les
  images sans dimensions physiques) : non mesuré pour une bannière de 600 px.
- 🟡 Glisser-déposer : testé dans Chromium (moteur d'Edge et Chrome). Non testé dans Firefox ; le clavier et les
  boutons ↑ ↓ restent disponibles partout.

## Limites restantes

- Pas d'icônes de réseaux intégrées (décision 2) ; pas de recadrage d'image dans la console.
- Conditions limitées aux opérateurs existants (rempli, vide, vaut, ne vaut pas ; « et » uniquement, pas de « ou »).
- Pas de colonnes imbriquées (limite du moteur, inchangée), 3 colonnes au plus.
- L'aperçu « Téléphone » montre la largeur d'un téléphone ; il ne simule pas les particularités de chaque application
  mobile.
- Annuler / rétablir généralisé (Ctrl+Z) non fait : seule la suppression d'un bloc peut être annulée.

## Menaces (à reporter dans `THREAT_MODEL.md`)

- **T-C1 — Images distantes (bannière, icônes en https)** : chaque ouverture du message par le destinataire peut
  charger l'image depuis le serveur distant (suivi, adresse IP), et le contenu distant peut changer après publication.
  *Mesures* : https seulement, image du PC (embarquée dans la publication) proposée en premier ; *reste* : choix de
  l'administrateur, à expliquer dans le guide.
- **T-C2 — Lien de bannière / réseau trompeur** (administrateur malveillant ou compte administrateur volé) :
  redirection de tous les destinataires vers un site d'hameçonnage. *Mesures* : liens http(s) seulement, adresse
  visible dans la version texte et dans l'éditeur, modification réservée aux administrateurs (chantier A),
  historique des publications (chantier E). *Reste* : `http://` encore accepté pour les liens (comme le bloc Liens).
- **T-C3 — Miniatures de la liste** : le HTML de chaque modèle est affiché dans des iframes `sandbox` sans
  `allow-scripts` ; il provient du moteur (valeurs échappées) ou du mode expert (assaini par `ExpertHtml`). Aucune
  insertion par `innerHTML` dans la console.
- **T-C4 — Données personnelles dans `/api/templates/overview`** : les miniatures contiennent les informations d'une
  personne réelle de l'annuaire (comme l'aperçu existant). Le point d'entrée doit être protégé comme le reste de
  `/api` en mode serveur (chantier A) ; en mode poste il n'écoute que `127.0.0.1`.
- **T-C5 — Saturation par un modèle énorme** : `PUT /api/templates/{id}` refuse désormais un modèle hors limites dures
  (blocs, longueur du HTML expert) au lieu de l'écrire ; l'évaluation de `/overview` est linéaire (personnes ×
  modèles, une seule miniature par modèle).
- **T-C6 — Anti-CSRF** : les nouveaux points d'entrée en écriture (`PUT …/name`) passent par le contrôle
  d'en-tête existant (testé : refus sans en-tête).

## Tests

| Projet | Avant | Après |
|---|---|---|
| `SigMgr.Rendering.Tests` | 60 | **100** (bannière, réseaux, conditions, emplacements dans les colonnes, JSON de la console, Golden « campagne ») |
| `SigMgr.Server.Tests` | 45 | **52** (liste détaillée, miniature, renommage, duplication, suppression contrôlée, limites, aperçu par personne) |
| `SigMgr.Publishing.Tests` | 11 | **12** (images de bannière et d'icônes embarquées dans la publication) |
| Gateway / Rules / Signature.Core | 118 / 24 / 56 | inchangés, verts |
| Navigateur | `console-smoke.cjs` | `console-smoke.cjs` (2 lignes adaptées : palette d'ajout au lieu de la liste déroulante) + **`tests/e2e/editeur.cjs`** |

`tests/e2e/editeur.cjs` : liste (usage, miniature, refus de suppression expliqué, dupliquer, renommer, supprimer avec
annulation puis confirmation), nouveau modèle, colonnes (largeur, alignement, logo du PC redimensionné), déplacement
au clavier entre colonnes et annonce aux lecteurs d'écran, condition « Service vaut Ventes » (masqué pour Alice,
affiché pour Bruno), réseaux sociaux avec icône du PC, bannière du PC (1200×240 → 600×120), dupliquer / supprimer /
annuler, glisser-déposer, aperçu ordinateur / téléphone / texte, erreur rattachée au bloc, Ctrl+S, enregistrement
automatique en quittant, usage après ajout d'une règle, pas de débordement horizontal à 820 px, aucune erreur JavaScript.

Commandes passées avant chaque envoi : `dotnet restore SignatureManager.slnx --locked-mode`,
`dotnet build SignatureManager.slnx -c Release -warnaserror` (0 avertissement), `dotnet test --project` sur les
6 projets, `tools/console-e2e.sh` (les deux parcours OK). Aucun `packages.lock.json` modifié, aucune dépendance ajoutée.

## Notes pour l'orchestrateur

- Fusion avec F : l'écran utilise les classes communes (`card`, `stack`, `row`, `grid-2`, `grid-fields`, `tabs`,
  `pill`, `issues`, `ok-box`, `warning-box`, `button-link`, `block-card`, `chips`, `thumb`) et ses propres classes
  préfixées `tpl-` dans `view-templates.css`. Importe de `core.js` : `FIELDS, FONTS, LINK_KINDS, state, h, api, toast,
  debounce, fitImage, imagePicker, previewFrame, personName, refreshStatus, showAssets` (plus `issuesList` ni
  `BLOCK_TYPES`). Si F remplace `toast` ou ajoute une fenêtre de confirmation, les confirmations en place peuvent être
  conservées ou basculées.
- Fusion avec A : nouveaux points d'entrée sous `/api` : `GET /api/templates/overview`, `PUT /api/templates/{id}/name`.
- Le parcours `console-smoke.cjs` clique désormais `button[data-add="text"]` / `button[data-add="image"]`.

## Questions ouvertes pour le commanditaire

1. Souhaitez-vous que le logiciel propose des icônes de réseaux sociaux toutes prêtes ? (Aujourd'hui : non, pour
   éviter tout problème de droits sur les logos ; vous pouvez ajouter les vôtres.)
2. Quitter l'éditeur enregistre automatiquement le modèle (sans le publier). Préférez-vous une question
   « Enregistrer les modifications ? » ?
3. Une bannière de 600 px de large vous convient-elle comme maximum ?

## Paragraphe pour le CHANGELOG

**Éditeur de modèles (lot 1, étape L1.4).** Liste des modèles avec miniature, nombre de règles et de personnes
concernées, duplication, renommage et suppression contrôlée (refus expliqué si une règle utilise le modèle).
Éditeur : blocs repliables, réordonnancement par glisser-déposer ou au clavier, duplication, suppression annulable,
colonnes modifiables (largeur, alignement, blocs déplaçables d'une colonne à l'autre), affichage conditionnel
(« afficher seulement si le champ … est rempli / vaut … »), nouveaux blocs **Bannière** (image cliquable de campagne)
et **Réseaux sociaux** (liens texte, icônes seulement si ajoutées), erreurs signalées sur le bloc concerné, aperçu
par personne en largeur ordinateur ou téléphone et en version texte, Ctrl+S et enregistrement automatique. Rendu
inchangé pour les modèles existants (fichiers de référence identiques) ; HTML toujours en tableaux et styles en ligne
pour Outlook.

## Texte pour le guide du commanditaire

### Créer ou modifier une signature

1. Cliquez sur **Modèles** dans le menu. Chaque carte montre à quoi ressemble la signature et **qui la reçoit**
   (« Utilisé par la règle … · 3 personnes aujourd'hui »).
2. Cliquez sur **Modifier**. À droite, l'**aperçu** montre la signature exacte qui sera envoyée. Choisissez une
   personne dans « Pour : » pour voir sa signature, et les onglets **Ordinateur**, **Téléphone** ou
   **Version texte**.
3. À gauche, la signature est faite de **blocs** (texte, ligne d'information, logo, colonnes…). Cliquez sur un bloc
   pour l'ouvrir et le modifier. Pour changer l'ordre, faites glisser la poignée **⠿**, ou cliquez dessus puis
   utilisez les **flèches du clavier**. Les boutons à droite permettent de **dupliquer** (⧉) ou de **supprimer** (✕)
   un bloc ; « Annuler la suppression » le remet en place.
4. Pour ajouter un bloc, cliquez sur son nom en bas, dans « Ajouter un bloc ».
5. Cliquez sur **Enregistrer** (ou Ctrl+S). Les destinataires ne voient le changement qu'après **Publier**.

### Logo à gauche, texte à droite

Ajoutez un bloc **Colonnes**. Dans la colonne 1, choisissez « Image / logo » et votre logo sur le PC. Indiquez une
largeur pour la colonne 1 (par exemple 110) et « Au milieu » pour l'aligner. Vous pouvez faire glisser des blocs
d'une colonne à l'autre.

### Afficher une ligne seulement pour certaines personnes

Ouvrez le bloc, puis dans « Affichage » choisissez **Afficher seulement si…**, puis par exemple
« Service » « vaut » « Ventes ». Sous la condition, la console indique si le bloc est affiché ou masqué pour la
personne de l'aperçu.

### Bannière et réseaux sociaux

- **Bannière** : choisissez une image sur le PC (600 pixels de large au plus), écrivez un court texte (affiché si
  l'image est bloquée) et l'adresse ouverte au clic. Pour une campagne limitée dans le temps, utilisez une règle
  avec une période.
- **Réseaux sociaux** : choisissez le réseau, collez l'adresse de votre page. Sans icône, le nom du réseau s'affiche
  en lien. Vous pouvez ajouter une petite icône choisie sur le PC, si vous avez le droit de l'utiliser.

### Si quelque chose ne va pas

Le cadre **Vérifications** liste les problèmes en français ; le bloc concerné est entouré de rouge. Cliquez sur
**Voir le bloc** pour y aller. Un modèle avec des erreurs peut être enregistré, mais pas publié.

### Gérer les modèles

Dans la liste : **Dupliquer** crée une copie à modifier, **Renommer** change le nom, **Supprimer** demande
confirmation. Un modèle utilisé par une règle ne peut pas être supprimé : changez d'abord la règle.
