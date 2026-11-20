# Chantier UX 2 — B : catalogue et création des signatures

Section 3 de la demande du 2026-11-20 (« Catalogue et création des signatures »). Brief commun : `docs/chantiers/UX2.md`.

## Ce qui est fait

### Catalogue (`#/templates`)
- **Carte reconnaissable** : miniature lisible (signature réelle à 80 %, rendue pour une personne qui reçoit le modèle,
  informations par défaut comprises), nom, **état** (« Publié (version N) », « Modifié, pas encore publié »,
  « Jamais publié »), mention « HTML expert » et nombre d'erreurs le cas échéant.
- **Utilisation réelle** : « 248 bénéficiaires aujourd'hui · 290 à partir du 1er mars » ; modèle utilisé seulement par une
  affectation future : « Aucun bénéficiaire aujourd'hui · 42 à partir du 1er mars » ; sans affectation : « Aucune affectation :
  personne ne reçoit ce modèle ». Le nombre ouvre « Qui reçoit quoi » filtré sur le modèle (`#/result/template:<id>`),
  avec « Retour : Modèles de signature ». Les affectations qui l'utilisent sont citées et cliquables (`#/rules?regle=<id>`).
- **« Modifier »** reste l'action principale ; **menu « Plus »** (bouton de menu, flèches, Origine/Fin, Échap) :
  Affecter cette signature, Renommer… (fenêtre), Dupliquer, Supprimer… (confirmation ; refus expliqué avec lien vers chaque
  affectation qui l'utilise). Recherche quand le catalogue dépasse 6 modèles. « Catalogue indisponible » + « Réessayer »
  si le calcul échoue (jamais un catalogue vide trompeur).

### Création guidée
- « Créer un modèle » ouvre un **choix visuel** de 4 points de départ avec miniature et description : institutionnelle
  avec logo (logo d'exemple à remplacer), compacte, avec bannière (bannière d'exemple), modèle vierge. Choix au clavier
  (boutons radio), nom obligatoire, puis l'éditeur.
- **Rien n'est créé avant « Enregistrer »** : l'éditeur s'ouvre sur un brouillon (`#/templates/nouveau?depart=…&nom=…`),
  badge « Pas encore enregistré ». Fermer la fenêtre, ou quitter le brouillon sans enregistrer, ne crée aucun modèle
  (la console prévient : « … n'est pas encore enregistré : si vous quittez sans enregistrer, il ne sera pas créé »).

### Éditeur (`#/templates/<id>`)
- **Deux volets sur ordinateur** : à gauche « Nom, police et couleurs » (accès direct aux couleurs et tailles), puis la
  **structure** en blocs compréhensibles (« Logo », « Identité », « Fonction et service », « Coordonnée : Mobile »,
  « Bannière », « Réseaux sociaux », « Mentions légales »…) ; **un clic ouvre les réglages d'un seul bloc**. À droite,
  **l'aperçu reste visible** (volet fixe) avec **« Aperçu pour… »** : une personne de l'annuaire (recherche ; 300 noms
  affichés au plus, la recherche couvre tout l'annuaire) ou un **profil d'essai** (nom long, téléphone absent, boîte
  partagée). Formats ordinateur / téléphone / version texte.
- **Lignes vides** : le résultat n'a aucune ligne inutile ; le bloc concerné porte « Masqué » et son réglage explique
  « Ligne masquée car le mobile est vide pour Jean Martin. » ; sous l'aperçu, la liste des lignes masquées pour la personne
  choisie (chaque ligne ouvre le bloc).
- **Vérifications** : chaque erreur ou remarque est un bouton qui **ouvre le bloc concerné** (volet « Modifier » sur
  tablette, focus dans le premier champ du bloc).
- **Réglages avancés** : conditions d'affichage dans « Réglages avancés : affichage sous condition » de chaque bloc ;
  le HTML écrit à la main (mode expert) dans « Réglages avancés » en bas du volet.
- **Annuler / Rétablir** (boutons et Ctrl+Z / Ctrl+Y ou Ctrl+Maj+Z) : saisie de texte (regroupée par champ),
  déplacements, suppressions, ajouts, mode expert ; 200 étapes. Après une suppression : « Annuler la suppression ».
- **Tablette (≤ 1024 px)** : onglets « Modifier / Aperçu » ; le bloc sélectionné est conservé d'un onglet à l'autre.
- **Saisie protégée** (socle) : `setLeaveGuard` avec enregistrement ; quitter l'écran ou « Publier » propose d'enregistrer ;
  en cas d'échec la saisie reste à l'écran et le message dit quoi corriger (nom manquant : champ signalé).
  L'ancien enregistrement automatique silencieux en quittant l'éditeur est remplacé par ce choix explicite.
- **Après l'enregistrement** : encadré « Modèle enregistré / créé » avec **« Affecter cette signature »**
  (`#/rules?nouvelle=1&modele=<id>`, retour possible) et, si le modèle est utilisé, « Voir les bénéficiaires ».
- **Modèle déjà utilisé** : encadré permanent « Modèle utilisé. Vos modifications enregistrées seront envoyées à
  248 personnes à la prochaine publication, puis à 290 à partir du 1er mars », avec chaque affectation (phrase, période,
  bénéficiaires du jour) et le lien vers la liste.

### API (fichiers du chantier)
- `GET /api/templates/overview` : `persons` (aujourd'hui, personnes actives), `upcoming` (changements dus aux affectations
  temporaires, 3 au plus sur 12 mois), `rules` (cible lisible, période, bénéficiaires du jour), `state`, `publishedVersion`.
- `GET /api/templates/{id}/usage` (éditeur, avec une personne d'exemple qui le reçoit).
- `GET /api/templates/starters` (points de départ ; enregistre seulement les deux images d'exemple, toujours sous le même nom).
- `POST /api/templates` accepte `template` (brouillon de l'éditeur) ou `starter`, en plus de `copyFrom`.
- `POST /api/preview` accepte `testProfile`, applique **les informations par défaut de l'organisation** (comme la
  publication : l'aperçu montrait jusqu'ici la fiche sans ces informations) et renvoie `personLabel` et `hidden`
  (emplacement + raison de chaque ligne masquée).
- Tests : `TemplateCatalogUxTests` (5) ; parcours Chromium `tests/e2e/ux-modeles.cjs` (nouveau), `editeur.cjs` (réécrit
  pour l'éditeur en deux volets), `console-smoke.cjs` (une ligne : ouvrir « Réglages avancés » avant le mode expert).

## Décisions ergonomiques prises seul
- « Bénéficiaires » = personnes actives de l'annuaire (pas les adresses ni les alias), cohérent avec « Qui reçoit quoi ».
- Le catalogue cite le premier changement à venir seulement (le détail est dans l'éditeur).
- Profils d'essai bâtis sur la société et l'adresse de la première personne de l'annuaire (jamais enregistrés).
- Choix d'une personne par recherche : la première personne trouvée devient celle de l'aperçu.

## Décisions touchant aux règles métier ou aux droits de publication
- **Aucune.** Le chantier ne change ni qui reçoit quoi, ni les priorités, périodes ou verrouillages, ni les droits de
  publication. À signaler : l'**aperçu de l'éditeur applique maintenant les informations par défaut de l'organisation**
  (comme la publication l'a toujours fait) ; ce n'est pas une règle nouvelle, l'aperçu devient fidèle.

## Points à valider
- Outlook 2019 : rendu des points de départ (colonnes du modèle « institutionnelle », bannière 500 px) dans un vrai
  message — à vérifier au pilote, comme le reste du rendu.
- Les images d'exemple des points de départ sont volontairement neutres (rectangles) : à remplacer par le vrai logo.

## Besoins hors périmètre (pour la conversation principale)
- `ServerApp.cs` : deux enregistrements étendus (`NewTemplateRequest` : `Template`, `Starter` ; `PreviewRequest` :
  `TestProfile`), paramètres facultatifs, compatibles.
- `app.js` : après le premier enregistrement d'un brouillon déclenché par « Enregistrer et continuer » ou « Publier »,
  l'adresse est remplacée par `history.replaceState` (`#/templates/<id>`) ; la variable `currentHash` d'app.js n'est pas
  informée. Effet limité (si l'utilisateur annule ensuite un changement d'écran, l'adresse affichée redevient celle du
  brouillon). Une fonction du socle « adresse remplacée » corrigerait ce cas.
- `app.css` garde d'anciennes règles `.block-card` / `.block-head` (marges) qui ne servent plus qu'à l'éditeur ; elles sont
  neutralisées dans `view-templates.css` et peuvent être retirées d'`app.css`.
- Écran « Affectations » (chantier C) : `#/rules?nouvelle=1&modele=<id>` est utilisé par « Affecter cette signature » ;
  `#/rules?regle=<id>` par les liens d'affectation du catalogue et de l'éditeur.
