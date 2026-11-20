# Refonte — chantier R2 « Destinataires et périodes »

Conception commune : [REFONTE.md](REFONTE.md). Branche du chantier, partie de `fbd1d96`. Fichiers modifiés :
`view-rules.js/.css`, `view-result.js/.css`, `ui-affectations-text.js`, `ui-affectations-checks.js`, **nouveaux**
`ui-affectations-actions.js`, `view-campagne.js/.css` ; `ui-affectations-picker.js` **supprimé** (remplacé par les briques
communes `audiencePicker` / `searchPicker`). Parcours : `tests/e2e/ux-affectations.cjs` (réécrit, même intention) et la
partie destinataires de `tests/e2e/regles-publications.cjs`. Aucun changement serveur.

**Pour la fusion (deux lignes, reprises telles quelles)** — inscrites localement pour tester :

- `app.js` : `import { renderCampagne } from './view-campagne.js';` et `campagne: renderCampagne` dans `registerViews`.
- `index.html` : `<link rel="stylesheet" href="/assets/view-campagne.css">` (après `view-rules.css`).

Écran exporté : `export async function renderCampagne(main, detail, params)` (`#/campagne/<id>`, `detail` = identifiant).

## 1. Ce que demandait le commanditaire, et où c'est

| Demande | Où |
|---|---|
| Décisions en phrases lisibles (« Le groupe Conservatoire reçoit la signature « Portes ouvertes » du 1er au 15 mars inclus. ») | toutes les lignes de `#/rules`, la vérification du formulaire, la fiche (`ruleSentence`) |
| Voir qui est inclus, exclu, couvert par une règle prioritaire | formulaire (colonne « Vérification ») et fiche (« Qui est concerné ») : nombre, puis nom par nom avec la raison (« exclu(e) par une exception », « la ligne « Direction », plus haut dans la liste, décide pour elle », « désactivé(e) ») |
| Pour une campagne, ce qu'une personne recevra avant, pendant et après | fiche `#/campagne/<id>` : choix d'une personne, trois colonnes (la veille / le premier jour / le lendemain de la fin) avec la phrase « « Portes ouvertes » + bannière « Noël » » et l'aperçu ; formulaire : « Voir avant, pendant et après » pour toutes les personnes concernées |
| Reprendre, dupliquer, prolonger, arrêter depuis la fiche | fiche : Reprendre le brouillon / Modifier, Modifier les dates / Prolonger (+ une semaine, + un mois), Dupliquer, Arrêter / Reprendre la campagne, Supprimer, Envoyer aux PC |
| Brouillon repris depuis la liste sans doublon ni perte de saisie | rubrique « Brouillons » : « Reprendre » rouvre **le même** brouillon (bannière → `#/banniere/<id>`, image → `#/image/<id>`, signature → formulaire `?regle=<id>`) ; l'enregistrement réécrit la même ligne (`PUT /api/rules/{id}`) ; vérifié par le parcours (une seule ligne après reprise) |
| Enregistrer ne déclenche jamais l'envoi | deux boutons explicites « Enregistrer pour plus tard » (`draft: true`) et « Enregistrer » (prête) ; aucune action de l'écran n'appelle `/api/publish` ; l'envoi passe par `publishNow` (bilan + confirmation) |
| Après l'action, savoir où retrouver le brouillon ou suivre l'envoi | encadré `#rules-done` après enregistrement : « Brouillon enregistré … gardé dans « Brouillons » ci-dessous et dans l'accueil (En cours). Rien n'est envoyé aux PC. » / « Enregistrée, prête à envoyer … Elle partira au prochain envoi aux PC … suivez l'envoi dans « Envois aux PC » » + bouton « Envoyer aux PC » ; sur la fiche, chaque action dit qu'elle partira au prochain envoi |
| Jamais « modèle », « affectation », « publication » | vérifié par le parcours sur la liste ; restent quelques textes **venant du serveur** (§ 6) |

## 2. Avant / après par écran

### Liste `#/rules` — « Destinataires et périodes »

Avant (`avant-liste-*.png`) : titre « Affectations », une seule liste numérotée où bannières, brouillons et signatures se
mélangeaient comme des « priorités » ; une ligne « Chacun garde sa propre signature » s'affichait « reçoit …. » ; les
nombres restaient sur « calcul… » (le calcul échouait en 500 dès qu'une bannière était dans la liste) ; aucun brouillon
signalé ; « Désactiver » réécrivait toute la liste (le brouillon d'un collègue pouvait être perdu).

Après (`apres-liste-*.png`) :

- En-tête : « Destinataires et périodes — Qui reçoit quelle signature, quelles bannières, et quand. », une seule action
  principale « Choisir qui reçoit une signature », aide repliée.
- Rappel sobre : « 2 lignes prêtes à envoyer : elles partiront au prochain envoi aux PC. · 2 brouillons gardés pour plus
  tard » (lien vers la rubrique).
- **Signature de chacun** : lignes lues de haut en bas (numéro = place), une phrase par ligne, état (Prête à envoyer,
  Programmée, Active, Terminée, Arrêtée ; une ligne permanente déjà envoyée n'affiche rien), « Par défaut », exceptions,
  « modifiable par la personne », nombre de personnes **cliquable** (→ « Signature de chacun » filtré, à la date de la
  campagne). Campagne (dates) : clic sur la ligne ou « Voir la fiche » ; ligne permanente : « Modifier ». « ⋯ » : Modifier
  (campagnes), Dupliquer, Arrêter / Reprendre, Supprimer. « Changer l'ordre » gardé (poignées, flèches, clavier, bilan
  « qui change de signature » avant d'enregistrer). Lien « Voir la signature de chaque personne » (second niveau).
- **Bannières et images ajoutées sous la signature** : phrases « La bannière « Noël » est ajoutée sous la signature de
  tout le personnel du 1er au 31 décembre inclus. », état, nombre de personnes (calculé par la console), « Voir la
  fiche » ; « Ajouter une bannière » (`#/banniere`) et « Retirer ou remplacer une image » (`#/image`) ; terminées et
  arrêtées repliées.
- **Brouillons** : bordure pointillée, « Brouillon · Bannière / Signature de chacun · Préparé par Bruno Martin aujourd'hui
  à 10 h 12 » (`stampText`), « concernerait N personnes », « Reprendre », « ⋯ » : Voir la fiche, Supprimer le brouillon.
- Actions de la liste et de la fiche : **une ligne à la fois** (`POST /api/rules/{id}/action`), avec bilan avant
  confirmation (qui change de signature, ou combien de personnes ont la bannière).
- Nouvel ordre : liste complète envoyée **avec la révision** (`PUT /api/rules?revision=`) ; les bannières ne bougent pas,
  un brouillon reste devant la même ligne ; 409 → « Un collègue a modifié la liste entre-temps : elle vient d'être
  actualisée. Refaites votre changement d'ordre. » (vérifié par le parcours).

### Formulaire `#/rules?nouvelle=1` (`&modele=<id>`, `&copie=<id>`), `?regle=<id>` — « Choisir qui reçoit une signature »

Avant (`avant-formulaire-*.png`, `avant-nouvelle-*.png`) : « Nouvelle affectation », un seul destinataire, « Tout le
monde / Un groupe / Une personne », pas de « garder sa propre signature », bannières proposées comme signatures,
« Réglages avancés : priorité, verrouillage, active », un seul bouton qui réécrivait toute la liste.

Après (`apres-formulaire-*.png`, `apres-nouvelle-*.png`, `apres-formulaire-personnelle-bureau.png`) :

1. **Quelle signature ?** — signatures de l'organisation (les bannières sont exclues), puis « Chacun garde sa propre
   signature » (`KeepPersonal`) et « Aucune signature » (comptes techniques). Lien vers la signature choisie.
2. **Pour qui ?** — `audiencePicker` : tout le personnel / un ou plusieurs groupes / des personnes précises (plusieurs =
   `alsoTargets`), exceptions repliées ; « Une adresse qui n'est pas dans Personnes et services ? » (alias, boîte
   partagée hors annuaire) → destinataires ou exceptions (fonction de l'ancien écran conservée). Nouvelle ligne : « Un ou
   plusieurs groupes » d'emblée.
3. **Quand ?** — `periodPicker` (dates incluses, phrase « Visible du lundi 1er mars au lundi 15 mars 2027 inclus, puis
   retirée automatiquement. ») ; « Voir avant, pendant et après » (personnes concernées la veille, le premier jour, le
   lendemain de la fin, et « chacun retrouve sa signature d'avant »).
4. **Nom** — proposé automatiquement ; « Plus d'options » : place dans la liste, « Modifiable par la personne ? Non
   (recommandé) / Oui » (seulement pour une signature de l'organisation).

Vérification (à droite ; dessous sur tablette) : phrase, nombre de personnes qui la recevront, personnes visées, qui ne
la recevra pas et pourquoi (exclues, couvertes par une ligne plus haut, désactivées), et si **une même ligne plus haut
décide pour tous** : « Personne ne la recevra : la ligne « Tous les utilisateurs », placée plus haut … Placez cette
ligne plus haut » ; qui change de signature une fois envoyée ; **aperçu** pour la première personne incluse (exemple de
signature personnelle pour « sa propre signature »).

Boutons : « Supprimer » (ou « Supprimer le brouillon »), « Annuler », **« Enregistrer pour plus tard »** (nouvelle ligne
ou brouillon ; un brouillon peut être incomplet), **« Enregistrer »** (prête à envoyer ; « Enregistrer les
modifications » pour une ligne déjà prête ou envoyée — elle ne peut pas redevenir brouillon), phrase d'explication sous
les boutons. Enregistrement : `PUT /api/rules/{id}` (`nouvelle` pour créer) avec une priorité calculée pour la place
choisie (au milieu d'un écart quand il existe : les autres lignes ne sont pas modifiées, leur auteur reste le bon).
Avant d'enregistrer une ligne existante, elle est relue : supprimée entre-temps → message, saisie gardée ; modifiée par
un collègue → « Voir sa version » ou « Enregistrer ma version ». Échec : saisie conservée + « cliquez de nouveau sur
« Enregistrer » ». Quitter avec une saisie : `setLeaveGuard` ; « Enregistrer et continuer » garde une nouvelle ligne
**en brouillon** (le message le dit).

### Fiche `#/campagne/<id>` (nouvel écran)

Avant : n'existait pas (`avant-campagne-*.png` : la console retombait sur l'accueil).

Après (`apres-campagne-*.png`, `apres-campagne-signature-*.png`, `apres-campagne-brouillon-bureau.png`) — pour une
bannière comme pour une signature à dates (et une ligne permanente) :

- En-tête : type (« Bannière ajoutée sous la signature », « Signature avec des dates »), nom + état, phrase ; **une**
  action principale selon l'état : Brouillon → « Reprendre le brouillon » ; Prête → « Envoyer aux PC » ; Programmée /
  Active → « Modifier » ; Terminée → « Dupliquer » ; Arrêtée → « Reprendre la campagne ».
- Encadré d'état en clair (« Envoyée aux PC : elle commencera le mardi 1er décembre 2026. », « Brouillon gardé pour plus
  tard : rien n'est envoyé aux PC, même quand un collègue envoie ses changements… »).
- Actions : Modifier (→ `#/banniere/<id>`, `#/image/<id>` ou le formulaire), Modifier les dates / Prolonger (panneau,
  `periodPicker`, « D'une semaine », « D'un mois »), Dupliquer (bannière : copie en brouillon par la console puis sa
  fiche ; signature : formulaire prérempli), Arrêter / Reprendre, Envoyer aux PC (brouillon : `publishNow({ ready: [id] })`,
  le bilan le nomme), Supprimer. Sous les boutons : « Chaque action partira au prochain envoi aux PC… » ; après une
  action, encadré `#campagne-notice` + « Envoyer aux PC ».
- **En résumé** : signature ou bannière (lien), pour qui, **combien** (nombre réel : bilan de bannière, ou couverture
  calculée comme si la ligne était en place ; « concernerait » pour un brouillon ou une ligne arrêtée, « concernait » pour
  une campagne terminée), sous quelle signature (bannière), autres bannières empilées, quand (`periodSentence`), état,
  auteur et heure.
- **Qui est concerné** : inclus (liste repliée), exclus, couverts par une ligne plus haut / sans signature, désactivés ;
  « N PC équipés connus utilisent au moins une de ces adresses (personnes prévues, pas PC confirmés) ».
- **Ce qu'une personne recevra avant, pendant et après** : liste des personnes concernées (200 au plus), trois colonnes
  datées (`/api/signature` et `/api/rules/explain` aux trois dates ; pour un brouillon ou une ligne arrêtée, « pendant »
  est calculé comme si elle était en place : `/api/ajouts/bilan` avec la personne, ou `/api/preview` de la signature) ;
  « Pour toutes les personnes concernées » (signature) : le bilan avant / pendant / après de tout le monde, à la demande.

### « Signature de chacun » `#/result` (ancien « Qui reçoit quoi »)

Avant (`avant-signature-de-chacun-*.png`) : « Qui reçoit quoi », les personnes qui gardent leur propre signature
apparaissaient « Aucune signature », les bannières n'apparaissaient pas, vocabulaire « affectation / modèle /
publication ».

Après (`apres-signature-de-chacun-*.png`, `apres-signature-de-chacun-banniere-bureau.png`) : lien de retour vers
« Destinataires et périodes » ; tableau Personne / Signature : « Sa propre signature », « Aucune signature » ou le nom de
la signature, puis **« + bannière « Noël » »** (lien vers la fiche), puis « selon « Tous les utilisateurs » ». Filtres :
Signature (dont « Sa propre signature »), **Bannière** (avec au moins une, sans, ou telle bannière), Ligne, Date ;
`#/result/rule:<id>` accepte aussi l'identifiant d'une bannière. « Pourquoi cette signature ? » réécrit dans les mots de
l'écran (rang dans la liste telle qu'affichée, brouillons non comptés ; bannières et leur sort). Sur tablette, choisir
une personne amène le détail à l'écran.

## 3. Ce qui a été déplacé

- « Qui reçoit quoi » devient « Signature de chacun », second niveau de la liste (lien de rubrique et nombres
  cliquables) ; il n'a plus d'entrée de menu (déjà le cas dans `core.js`).
- « Désactiver / Réactiver » → « Arrêter / Reprendre » (« ⋯ » et fiche) ; la case « Affectation active » du formulaire
  disparaît : une nouvelle ligne à mettre de côté = « Enregistrer pour plus tard » ; une ligne envoyée = « Arrêter ».
- « Priorité » (réglages avancés) → « Place dans la liste » dans « Plus d'options » ; « Verrouillage » → « Modifiable par
  la personne ? ».
- Exceptions : dans l'étape « Pour qui ? » (repliées), plus d'étape à part.
- « Vérifier 3 dates » → « Voir avant, pendant et après » (formulaire) et la fiche de campagne.
- Dupliquer une ligne : formulaire prérempli « Copie de … » (rien n'est enregistré avant un des deux boutons).

## 4. Sélecteurs changés (pour `console-smoke.cjs` et `ux-parcours-complet.cjs`, non modifiés)

Liste : titre « Affectations » → « Destinataires et périodes » ; `#rule-new` (même id) libellé « Choisir qui reçoit une
signature » ; `#assign-list` ne contient plus que la signature de chacun (hors brouillons) — bannières `#banner-list`
(+ `#banner-past`), brouillons `#draft-list` ; classes `state-disabled|permanent|current|upcoming|ended` →
`state-brouillon|prete|programmee|active|terminee|arretee` ; pastilles « À venir / En cours / Désactivée » →
« Programmée / Active / Arrêtée / Prête à envoyer / Terminée » ; `.assign-who` « N bénéficiaires » → « N personnes » ;
lignes à dates : « Voir la fiche » au lieu de « Modifier » ; « ⋯ » : « Désactiver / Réactiver » → « Arrêter /
Reprendre » ; nouveaux `#rules-status`, `#rules-done`, `#rules-done-send`, `#rules-result` ; `#rules-live` « priorité N »
→ « Ne sur M » ; `#order-validate` « Valider le nouvel ordre » → « Enregistrer le nouvel ordre ».

Formulaire : h1 « Nouvelle affectation » → « Choisir qui reçoit une signature » (brouillon : « Reprendre le brouillon
« … » ») ; `#target-All|Group|User` → `#target-all|groups|people` ; `#target-search` inchangé, sa liste
`#target-search-liste` → `#target-search-list` (Entrée choisit la première proposition ; flèche bas passe à la
suivante) ; `#target-selected` → puces `#audience-box ul.chips[aria-label="Destinataires choisis"]` (« Groupe
Conservatoire ») ; `#exclusion-search` → `#target-except` (dans `details#target-exceptions`, à déplier) ;
`#exclusion-list` → `#audience-box ul.chips[aria-label="Exceptions"]` (nom seul) ; `#period-period` → `#rule-period`
(`#rule-from`, `#rule-until` inchangés) ; `#rule-sentence` « Le groupe X reçoit Y » → « Le groupe X reçoit la signature
« Y » » ; `#check-dates` « Vérifier 3 dates » → « Voir avant, pendant et après » (visible seulement avec des dates),
jours « Veille du début / Premier jour / Lendemain de la fin » → « Avant / Pendant / Après », verdict « la signature
habituelle revient toute seule » → « chacun retrouve sa signature d'avant » ; `#check-gap` : « l'affectation « D » est
prioritaire » → « la ligne « D », plus haut dans la liste, décide pour elle », « dans l'annuaire » → « dans Personnes et
services » ; `#rule-enabled` supprimé ; nouveaux `#rule-save-draft`, `#rule-preview`, `#target-address`,
`#check-included`, `#check-shadowed-all` ; l'enregistrement appelle `PUT /api/rules/{id}` (et non plus `PUT /api/rules`) ;
après « Enregistrer », la liste montre `.assign-row.recent` comme avant (le nom est dans `.assign-name`, masqué quand la
phrase le dit déjà).

« Signature de chacun » : h1 « Qui reçoit quoi » → « Signature de chacun » ; `#result-count` « N adresse(s) » → « N
adresses » / « 1 adresse sur 7 » ; « Signatures temporaires : changements le » → « Changements prévus le » ; nouveau
`#result-banner` ; puce « Affectation » → « Ligne » ; « Pourquoi » : liens « Affectation « X » » → « Ligne « X » »,
« Modèle « X » » → « Signature « X » », étapes « Priorité N — « X » » → « N. « X » ».

À reprendre dans `console-smoke.cjs` (étape 4, `newAssignment`) : `#target-User`/`#target-Group` →
`#target-people`/`#target-groups`, `#target-selected` → puce, `#period-period` → `#rule-period`, texte « Signatures
temporaires : changements le » → « Changements prévus le ». Dans `ux-parcours-complet.cjs` (étape affectation) :
h1, `#target-*`, `#target-search-liste`, `#target-selected`, `#period-period`, `#exclusion-search`/`#exclusion-list`,
phrase, verdict, « 42 bénéficiaires » → « 42 personnes ».

## 5. Tests

- `dotnet test --solution SignatureManager.slnx` : **vert**, 530 tests (522 réussis, 8 ignorés comme avant) ; aucun fichier
  serveur touché.
- `E2E_PORT=58xx tools/console-e2e.sh <dossier> tests/e2e/ux-affectations.cjs` : **OK** — liste en rubriques, brouillon de
  bannière repris dans l'assistant, aucun mot interdit, formulaire depuis une signature, plusieurs vérifications (45 →
  43 → 42), avant / pendant / après, « Enregistrer pour plus tard » avec erreur simulée (saisie conservée), **brouillon non
  envoyé quand un collègue envoie**, reprise sans doublon puis « Enregistrer » (prête, pas envoyée, « Envoyer aux PC »
  ouvre le bilan sans rien envoyer), ordre avec **conflit de révision**, fiche (avant / pendant / après, prolonger d'une
  semaine, arrêter, reprendre, dupliquer), fiche de bannière, signature de chacun (bannières, filtres, pourquoi, retour),
  tablette sans débordement, 3 000 personnes (liste ≈ 0,4 s, formulaire ≈ 0,8 s, signature de chacun ≈ 0,8 s, fiche ≈ 1 s).
- `tests/e2e/regles-publications.cjs` : la partie **destinataires** passe (ordre clavier et souris avec révision,
  exception, copie en brouillon, signature de chacun, export) ; la partie **envois** (chantier R3) échoue déjà sur
  `fbd1d96` — titre « Vérifier avant la première publication » devenu « Vérifier avant le premier envoi aux PC » — non
  modifiée ici.
- `console-smoke.cjs` et `ux-parcours-complet.cjs` échouent sur les sélecteurs listés au § 4 (non modifiés, à reprendre
  à la fusion). `ux-modeles.cjs` et `admin-ux.cjs` échouaient déjà sur des textes hors de ce chantier.

## 6. Besoins hors périmètre

Serveur (à faire par le principal) :

1. `GET /api/templates` : ajouter `placement` (et le nombre d'images retirées, ou un `kind`). Sans cela, `isBanner()` est
   toujours faux et `ruleSentence` ne reconnaît pas une image retirée (`blocks` est un nombre dans la liste) : une règle
   « image retirée » se lit « La bannière … est ajoutée ». R2 reconnaît les bannières par les règles d'ajout qui les
   utilisent (`bannerTemplateIds`) et la fiche lit le modèle complet (`GET /api/ajouts/{id}`).
2. Textes serveur encore à l'ancien vocabulaire, visibles dans ces écrans : erreur de `POST /api/rules/{id}/action`
   (« Cette affectation n'existe plus… »), 409 de `PUT /api/rules` (« … les affectations entre-temps … »), messages de
   `RulesEngine.Validate` (« À vérifier »), export `GET /api/assignments/export` (colonnes « Affectation », « Remplie
   seulement », nom `qui-recoit-quoi-*.csv` → `signature-de-chacun-*.csv`, et pas de filtre « sa propre signature » ni
   « bannière »), `summary` / `steps[].text` de `/api/rules/explain` (R2 les réécrit côté navigateur ; `position` y compte
   les brouillons).
3. `PUT /api/rules/{id}` : pas de contrôle « modifiée entre-temps » par ligne ; R2 relit la ligne avant d'enregistrer et
   demande (non atomique). Une révision par ligne (ou l'heure de `stamps`) rendrait le contrôle sûr.
4. `PUT /api/rules/{id}` avec `priority ≤ 0` place la ligne **après** « tout le personnel » (elle ne concerne alors
   personne) ; R2 envoie toujours une priorité, mais un appel sans priorité devrait plutôt la placer avant la ligne par
   défaut.
5. `POST /api/rules/summary` répond 500 si on lui envoie une règle d'ajout ; R2 n'envoie que la signature de chacun.
6. `POST /api/ajouts/bilan` calcule « aujourd'hui » pour une bannière terminée (0 personne) ; R2 envoie alors la règle
   sans ses dates pour dire qui elle concernait.

Briques communes (`ui-commun.js`, principal) :

7. `ruleSentence` : accord au pluriel (« Les groupes Sports et Urbanisme garde sa propre signature » → « gardent leur
   propre signature » ; « reçoit » → « reçoivent »).
8. `audiencePicker` : une valeur initiale `{ target: { kind: 'Group', value: null } }` affiche une puce « Groupe null » ;
   R2 part de « tout le personnel » puis coche « Un ou plusieurs groupes ». `searchPicker` : une option « adresse saisie »
   (hors annuaire, alias) éviterait le repli « Une adresse qui n'est pas dans Personnes et services ? » de R2.
9. Styles des briques (`.choice-row`, `.choice`, `.search-picker`, `.suggestions`, `li.chip`, `.chip-remove`, `.fold`,
   `.period-*`, `.rule-sentence`, `.preview-legend`) : absents d'`app.css` ; R2 les a mis dans `view-rules.css` sous
   `.dest-screen`, à remonter dans `app.css`.
10. `ruleState` : une ligne arrêtée jamais envoyée s'affiche « Prête à envoyer » (vrai, mais « Arrêtée » serait plus
    parlant).

Accueil (principal) : la carte « Campagnes en cours et à venir » de `view-home.js` mène encore à `#/rules?regle=` ; mener à
`#/campagne/<id>`.

Navigation (`core.js`, principal) : `navigate()` ne vérifie le jeton qu'après le rendu d'un écran ; un écran lent (accueil)
peut encore se dessiner par-dessus l'écran suivant si l'on change d'adresse pendant son chargement (vu en enchaînant
vite accueil → formulaire dans un essai automatisé).

## 7. Captures

Bloc-notes du chantier, `…/scratchpad/r2/` :

- `captures/avant-*-{bureau,tablette}.png` et `captures/apres-*-{bureau,tablette}.png` (1440 × 900 et 820 × 1180,
  `locale: 'fr-FR'`, données de la Ville de Montval : `tests/e2e/donnees/ux-donnees.cjs` + bannières et brouillons) :
  `liste`, `formulaire`, `nouvelle`, `signature-de-chacun`, `campagne` (bannière), `campagne-signature`, plus
  `apres-formulaire-personnelle-bureau.png`, `apres-enregistree-bureau.png`, `apres-campagne-brouillon-bureau.png`,
  `apres-signature-de-chacun-banniere-bureau.png` ;
- `e2e/ux-affectations-*.png` (parcours) et `e2e/regles*.png`, `e2e/qui-recoit-quoi-pourquoi.png`.
