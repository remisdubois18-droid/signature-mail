# Chantier UX 2-C — Affectations, campagnes temporaires et « Qui reçoit quoi »

Brief : `docs/chantiers/UX2.md` (section 4 de la demande du 2026-11-20). Branche du chantier (worktree), à partir du socle
`59057c2`.

## Fait

### Liste lisible au repos (`#/rules`)
- Une ligne = une phrase : « **Le groupe Conservatoire** reçoit **Portes ouvertes** du 1er au 14 mars inclus. » ; « ne
  reçoit **aucune signature** » pour les comptes techniques ; « **Tout le monde** reçoit … » pour l'affectation par défaut
  (marquée « Par défaut », avec une phrase d'explication).
- En dessous : « 42 bénéficiaires pendant la campagne · 1 exception · Priorité 5 » ; le nombre de bénéficiaires ouvre
  « Qui reçoit quoi » filtré sur l'affectation, **à la date de référence** (premier jour d'une campagne à venir) ; retour
  possible (`contextLink`).
- États visibles : En cours, À venir, Terminée, Désactivée ; « modifiable par la personne » si le verrouillage le permet.
- À droite : « Modifier » (action principale) et un menu « ⋯ » (Dupliquer, Désactiver / Réactiver, Supprimer), utilisable
  au clavier (Entrée pour ouvrir, Échap pour fermer).
- Aucun champ modifiable dans la liste. La priorité se change par la poignée (glisser), les boutons ↑ ↓ ou les flèches du
  clavier sur la poignée (le focus suit l'affectation, annonce vocale).

### Changement de priorité : on voit qui change avant de valider
- Tout changement d'ordre ouvre un encadré « Nouvel ordre de priorité, pas encore enregistré » avec **la liste nominative
  des personnes qui changent de signature** (de « A » à « B », à partir de quelle date : aujourd'hui et les jours où une
  campagne commence ou finit). « Valider le nouvel ordre » n'est actif qu'une fois le bilan calculé ; « Annuler » rétablit.
- Désactiver, réactiver ou supprimer une affectation affiche le même bilan dans la fenêtre de confirmation.
- Ordre non validé : quitter l'écran ou « Publier » propose de l'enregistrer (`setLeaveGuard` avec `save`).

### Formulaire guidé (`#/rules?nouvelle=1[&modele=<id>|&copie=<id>]`, `#/rules?regle=<id>`)
1. **Quelle signature ?** cartes à choix unique (recherche au-delà de 8 modèles), « Aucune signature », lien vers le modèle.
   Venant d'un modèle (`modele=`), il est présélectionné.
2. **Pour qui ?** Tout le monde / Un groupe / Une personne ou une adresse, avec recherche-sélection au clavier (motif ARIA
   combobox : flèches, Entrée, Échap) ; nombre de personnes actives et désactivées du groupe ; une adresse hors annuaire
   (boîte partagée) peut être saisie en entier.
3. **Quand ?** Tout le temps / Pendant une période (premier et dernier jour inclus ; l'un des deux peut rester vide).
   **« Vérifier 3 dates : veille, premier jour, lendemain de la fin »** : bilan par date (« 44 × Signature classique »,
   « 42 × Portes ouvertes »), verdict « la signature habituelle revient toute seule » (ou les personnes pour qui ce n'est pas
   le cas), détail par personne dépliable.
4. **Exceptions** : recherche de personnes, adresses ou groupes ; puces supprimables.
5. **Nom et priorité** : nom proposé automatiquement (« Portes ouvertes — Conservatoire »), place dans la liste (par défaut
   juste avant « Tout le monde ») ; **Réglages avancés** : verrouillage (Imposée / Modifiable par la personne), active.
- **Vérification** (colonne de droite, collante sur ordinateur ; sous le formulaire sur tablette), calculée sur le
  brouillon : la phrase ; « Groupe Conservatoire : 45 personnes » ; « **42** recevront « Portes ouvertes » le 1er mars
  (premier jour) » ; **l'écart nommé et motivé** (« Accueil du conservatoire — exclu(e) par une exception (boîte
  partagée) », « Camille Directrice — reçoit « Signature classique » : l'affectation « Direction » est prioritaire »,
  « Ancien professeur — désactivé(e) dans l'annuaire ») ; boîtes partagées incluses signalées ; liste des bénéficiaires ;
  **ce qui change par rapport à ce qui est enregistré** (populations touchées par l'enregistrement).
- Champs incomplets : liste « À compléter » dont chaque ligne mène à l'étape concernée, message sous le champ.
- Erreur d'enregistrement : la saisie reste à l'écran, encadré « Affectation non enregistrée : … Votre saisie est
  conservée » ; `save` renvoie `{ ok: false, message }` (utilisé par « Publier » et en quittant l'écran).
- Après enregistrement : retour à la liste, ligne mise en évidence et focus sur son « Modifier » ; une affectation créée
  puis enregistrée via « Publier » passe en mode modification (pas de doublon au second enregistrement).

### « Qui reçoit quoi » (`#/result`)
- Filtres existants conservés (`#/result/template:<id>`, `rule:<id>`, `template:none`) ; recherche, filtres et date
  recopiés dans l'adresse (`?q=&template=&rule=&date=`) → le « Retour » d'une fiche ou d'une affectation les retrouve.
- La date vient de l'adresse (aujourd'hui par défaut), bouton « Aujourd'hui ».
- Liens contextuels : personne → `#/directory?personne=<id>`, affectation → `#/rules?regle=<id>`, modèle →
  `#/templates/<id>` ; dans « Pourquoi cette signature ? », liens vers le modèle et l'affectation qui décident, et chaque
  étape du parcours ouvre l'affectation.
- Affichage par paquets de 200 lignes (annuaire volumineux).

### API (calculs sur le brouillon, rien n'est enregistré ; `ServerApp.Affectations.cs`)
- `POST /api/rules/summary` `{ rules, date }` : par affectation, état (`permanent`, `current`, `upcoming`, `ended`,
  `disabled`), date de référence, bénéficiaires, exclus, servis par une affectation prioritaire, désactivés, population.
- `POST /api/rules/compare` `{ before, after, date, limit }` : personnes dont la signature (modèle ou aucune) change,
  aujourd'hui et aux jours où une campagne commence, finit ou vient de finir ; date du premier changement.
- `POST /api/rules/timeline` `{ rules, index, dates, limit }` : qui reçoit quoi à ces dates parmi la population visée.
- `POST /api/rules/coverage` (ajouts compatibles) : `disabled` (personnes visées mais désactivées), `kind` de chaque
  personne, `decidedBySignature`, `limit` et compteurs complets (`appliedCount`…).
- `GET /api/rules/explain` (ajouts) : `ruleName`, `position`, `templateId`, `signature`, `reason`, `templateId` par étape ;
  textes au vocabulaire « affectation » (« grâce à l'affectation « X » (priorité 2) »).

### Tests
- `tests/SigMgr.Server.Tests/AffectationsApiTests.cs` (6 tests) : écart 45/42 nominatif, bilan à la date de référence et
  états, trois dates et retour de la signature habituelle, changement de priorité (une personne), désactivation (42),
  vocabulaire et liens de l'explication, entrées mal formées.
- `tests/e2e/ux-affectations.cjs` : parcours complet (voir en-tête du fichier), clavier, saisie conservée après une erreur
  500 simulée, garde « ordre non enregistré », retour avec filtres, tablette 820 px sans débordement, 3 000 personnes
  (liste ≈ 0,3 s, formulaire ≈ 0,8 s, « Qui reçoit quoi » ≈ 1 s en local).
- `tests/e2e/regles-publications.cjs` : partie « Règles » réécrite pour la nouvelle interface (exception via le formulaire,
  ordre au clavier et à la souris validé, duplication par le menu) ; partie publications inchangée.

Captures (ordinateur 1440×900 et tablette 820×1180) produites par le parcours : `ux-affectations-formulaire.png`,
`ux-affectations-trois-dates.png`, `ux-affectations-erreur-conservee.png`, `ux-affectations-liste.png`,
`ux-affectations-priorite.png`, `ux-affectations-qui-recoit-quoi.png`, `ux-affectations-liste-tablette.png`,
`ux-affectations-formulaire-tablette.png`.

## Décisions

### Règles métier de diffusion : AUCUNE modifiée
L'interface rend les règles lisibles sans les changer :
- **Ordre d'évaluation** inchangé : l'ordre de la liste est la priorité (renumérotée 10, 20, 30… à l'enregistrement, comme
  avant). La première affectation qui concerne une personne (et dont elle n'est pas exclue) décide.
- **Périodes** : dates incluses, comme avant ; « à partir du » / « jusqu'au » toujours possibles (un jour vide).
- **Exceptions** : même sens (la personne exclue passe à l'affectation suivante).
- **Verrouillage** : mêmes deux niveaux, déplacés dans « Réglages avancés » (valeur par défaut inchangée : Imposée).
- **Personnes désactivées** : toujours sans signature ; elles sont seulement *comptées et nommées* dans l'écart.
- Point à faire valider (affichage, pas règle) : un **changement de signature** est compté quand le modèle reçu change
  (ou « aucune signature ») ; un simple changement de verrouillage ou d'affectation donnant le même modèle n'est pas
  compté comme « change de signature ».
- Désactiver, réactiver ou supprimer une affectation depuis la liste **s'enregistre après confirmation** (avec le bilan),
  comme un enregistrement du formulaire — rien n'est publié : la publication reste une action séparée (droits de
  publication inchangés).

### Ergonomie (choix courants)
- Formulaire sur une page avec étapes numérotées (et non un assistant à « Suivant ») : tout reste visible, la
  vérification se met à jour à chaque saisie.
- Date de référence d'une affectation : aujourd'hui ; premier jour pour une campagne à venir ; dernier jour pour une
  campagne terminée.
- Vocabulaire : « affectation » partout dans les écrans C (et dans les textes de `/api/rules/explain`).

## Points à valider / hors périmètre

- **Outlook 2019** : rien de spécifique à ce chantier (calculs côté console) ; la campagne réelle (bascule le premier jour,
  retour le lendemain) reste à constater sur un poste pendant le pilote.
- **Pour la conversation principale** :
  - `app.js` (`onHashChange`) garde en mémoire l'adresse au moment de la navigation : après un `history.replaceState`
    (filtres de « Qui reçoit quoi », `?enregistree=` de la liste), un clic sur un lien vers l'adresse *d'origine* exacte est
    ignoré. Suggestion : comparer à `location.hash` courant plutôt qu'à la variable `currentHash`, ou exposer une fonction
    `replaceRoute(hash)` dans `core.js` qui met aussi à jour cette variable.
  - Les textes de `/api/rules/explain` parlent désormais d'« affectation » et de « priorité n » : si le chantier A
    (fiche personne) affiche ce résumé, ses tests doivent attendre ce vocabulaire.
  - `view-publications.js` (principal) parle encore de « Règles : n modifié(s) » dans l'historique.
- Possible suite : aperçu de la signature pour un bénéficiaire d'exemple dans la vérification (aujourd'hui : lien vers le
  modèle et vers « Qui reçoit quoi ») ; regroupement visuel des campagnes terminées (repliées) si la liste s'allonge.
