# Chantier UX — A : Annuaire (rapport)

Brief : `docs/chantiers/UX2.md` (section 2 de la demande du 2026-11-20). Branche du chantier, à partir de `59057c2`.

## Fait

**Liste** (`#/directory`)
- Colonnes : **Personne** (nom + adresse, pastille AD), **Service** (et fonction en dessous), **Signature prévue aujourd'hui**
  (nom du modèle, ou « Aucune (raison) »), **État** (active / désactivée, boîte partagée, compte technique).
- Recherche toujours visible ; les filtres (type, état, origine, groupe, signature prévue) sont dans un panneau « Filtres »
  dont le bouton affiche le nombre de filtres actifs ; filtres actifs rappelés en étiquettes retirables.
- Recherche et filtres reflétés dans l'adresse (`#/directory?q=…&groupe=…`) : retrouvés au retour ; contrat
  `#/directory?groupe=<nom>` respecté. Tri par colonne.
- Grand annuaire : 100 lignes affichées puis « Afficher 100 de plus » ; la signature prévue est calculée à part
  (`/api/directory/signatures`, calcul des affectations sans rendu : 0,6 s pour 3 000 personnes) et s'affiche après la
  liste. Mesuré dans Chromium : liste de 3 007 personnes affichée en ~0,4 s, recherche en ~0,2 s.
- Les actions de ligne (Modifier / Désactiver / Supprimer) passent dans la fiche : la liste se lit, la fiche agit.

**Fiche de consultation** (`#/directory?personne=<id>`, page) — dans l'ordre demandé :
1. **Identité** : fonction, service, société, téléphones (mobile « non renseigné » écrit), bureau, adresse, alias,
   **groupes** (liens vers l'annuaire filtré sur le groupe), **origine des données** (saisie, fichier, Active Directory
   avec l'heure de la dernière synchronisation et les champs tenus par l'AD).
2. **Aperçu de sa signature** avec ses coordonnées (`previewFrame`, compilation limitée à sa fiche : 0,04 à 0,3 s).
3. **Explication** : « Camille Martin reçoit la signature « Conservatoire » car Camille fait partie du groupe
   « Conservatoire » et que l'affectation « Conservatoire » de ce groupe est prioritaire sur « Tous les utilisateurs ». »
   Modèle → `#/templates/<id>`, affectation → `#/rules?regle=<id>` (retour « Retour : fiche de Camille Martin »).
   Cas couverts : affectation par défaut, adresse visée nommément, aucune signature, fiche désactivée, aucune
   affectation ; exceptions (« l'affectation X ne s'applique pas à cette personne ») ; campagne à venir ou terminée
   (« À venir : l'affectation « Portes ouvertes » s'appliquera du 01/03/2027 au 15/03/2027 inclus »).
4. **Diffusion** : trois éléments côte à côte pour qu'un technicien situe un écart —
   ① affectation prévue aujourd'hui, ② **version publiée n° N** (ce qu'elle donne à cette adresse, « identique à la
   prévision » ou « changera à la prochaine publication » avec la raison), ③ **postes** (« Version 12 signalée par 1 sur 2 »,
   dernier retour). Puis le tableau des postes connus pour ses adresses (compte Outlook ou compte associé) : version
   appliquée (« Aucune version signalée (la version 1 est publiée) » — jamais « à jour » en version 0), dernier retour formulé
   précisément (« Dernier retour aujourd'hui à 10 h 42 » / « Aucun retour de ce poste depuis mardi à 16 h 10 »), alertes,
   lien vers la fiche du poste. Aucun poste : « Aucun poste n'a encore remonté d'information pour … » + explication.
   Lecture des postes en échec : **« Suivi indisponible » + « Réessayer »** (jamais « aucun poste ») ; la fiche et
   l'explication restent affichées (lectures indépendantes).
- Lien « Annuaire » de la fiche : ramène à la dernière liste affichée, recherche et filtres compris.

**Formulaire « Modifier les informations »** (`#/directory?personne=<id>&modifier=1`, page ; ajout : `?nouvelle=1`)
- Groupes : **sélection multiple avec recherche** (`ui-annuaire-groups.js`, motif combobox/listbox : flèches, Entrée,
  Échap, Retour arrière ; « Créer le groupe « … » ») à la place d'un nom par ligne.
- Champ tenu par l'AD : lecture seule, pastille « AD », et sous le champ « À corriger dans l'Active Directory (attribut
  « title »), puis synchroniser » (attribut lu dans les réglages de synchronisation).
- **Erreurs à côté du champ** concerné (le serveur indique désormais le champ : adresse, alias, groupes, champ de
  signature, adresse déjà utilisée), focus sur le champ, **saisie conservée**.
- `setLeaveGuard(…, { save })` : quitter l'écran ou cliquer sur **« Publier » propose d'enregistrer d'abord** ; testé de
  bout en bout (la revue d'impact s'ouvre sur ce qui vient d'être enregistré). Même protection pour les réglages de
  l'Active Directory.
- Désactiver / Supprimer : fenêtres de confirmation du socle (`confirmDialog`), formulations sur l'effet après publication.

**Import de fichier et synchronisation AD** — aperçu existant conservé, plus :
- Compteurs **cliquables** pour isoler en un clic : désactivations, retraits, modifications, ajouts, **lignes en erreur
  ou laissées de côté** ; « Tous » liste d'abord désactivations et retraits ; recherche dans les changements.
- Encadré « N personnes ne recevront plus de signature » avec « Voir les N ».
- **Tout est consultable nominativement** : l'aperçu envoie jusqu'à 1 000 changements **par catégorie** (les
  80 désactivations restent visibles derrière 1 100 ajouts) ; au-delà, « Charger la suite » (`/api/directory/changes/{jeton}`).

## API ajoutées (fichiers du chantier)

| Point d'entrée | Rôle |
|---|---|
| `GET /api/directory/signatures?date=` | Signature prévue de chaque personne (calcul des affectations, sans rendu). |
| `GET /api/directory/people/{id}/details` | Fiche : aperçu, explication structurée, état de publication par adresse, attributs AD. |
| `GET /api/directory/changes/{jeton}?kind=&offset=` | Changements d'un aperçu, par catégorie et par pages de 1 000. |
| Erreurs de `POST/PUT /api/directory/people` | `{ message, field }` : champ concerné (message inchangé). |

`ServerApp.DirectoryPeople.cs` (nouveau, appelé depuis `MapDirectoryApi`), `ServerApp.Directory.cs` (aperçu par
catégorie, champ des erreurs), `WorkspaceStore.Directory.cs` (`StagedChanges`, champ des refus),
`DirectoryValidation.cs` (`FieldError` : `ArgumentException` inchangée, champ dans `Data`).
Réutilisés : `RulesExplainer`, `PublicationCompiler`, `PublicationComparer.SameSignature`, `ServerApp.Names` (socle),
`/api/agents`.

## Tests

- `tests/SigMgr.Server.Tests/DirectoryPeopleUxTests.cs` (5 tests) : explication de groupe prioritaire, états de
  publication jamais / identique / changera (fiche modifiée, changement de groupe), exception, campagne à venir, fiche
  désactivée, signature prévue de la liste, champ des erreurs (adresse, alias, fonction, groupes, doublons), aperçu
  80 désactivations + 1 100 ajouts consultable en entier, pages, jeton périmé.
- `dotnet test --solution SignatureManager.slnx` : **497 tests, 0 échec** (8 sautés : OpenLDAP absent).
- `tests/e2e/ux-annuaire.cjs` (nouveau) : 3 007 personnes, affichage progressif, recherche et filtres dans l'adresse,
  **parcours au clavier** jusqu'à la fiche, explication et liens, retour contextuel (fiche → affectation → fiche → liste
  filtrée), version 0 jamais « à jour », **« Suivi indisponible » sur panne simulée puis « Réessayer »**, formulaire :
  erreur à côté du champ alias, **saisie conservée**, groupe créé, **« Publier » → « Enregistrer et vérifier » → revue**,
  import avec **80 désactivations listées nominativement**, lignes en erreur, rien de modifié avant validation ;
  **tablette 820×1180** sans débordement (liste, fiche, formulaire).
- `tests/e2e/annuaire-ad.cjs` adapté (ajout par la page, modification depuis la fiche, désactivation / suppression,
  champ AD en lecture seule avec l'attribut) : OK.
- Autres parcours (`console-partagee`, `console-smoke`, `editeur`, `postes`, `regles-publications`) : OK.
  `admin-ux.cjs` échoue **à cause du socle** (voir ci-dessous), pas de l'annuaire.

Captures (ordinateur 1440×900 et tablette 820×1180) produites par `ux-annuaire.cjs` : `ux-annuaire-liste.png`,
`-filtres.png`, `-fiche.png`, `-suivi-indisponible.png`, `-formulaire-erreur.png`, `-import-desactivations.png`,
`-tablette-liste.png`, `-tablette-fiche.png`, `-tablette-formulaire.png`.

## Décisions

- Fiche et formulaire en **pages** (pas en fenêtre) : contenu large (aperçu, postes), liens partageables, et le bouton
  « Publier » de l'en-tête reste utilisable pendant la saisie (enregistrement proposé d'abord).
- Le premier clic sur une personne ouvre la fiche ; « Modifier » n'est plus dans la liste.
- Signature prévue de la liste calculée par les affectations seules (sans rendu) pour rester rapide ; la fiche, elle,
  compile la signature de la personne (aperçu exact).
- Champs AD : lecture seule *focusable* (`readonly`) plutôt que désactivés, pour pouvoir lire et copier la valeur.
- Aucune pronominalisation genrée dans les phrases générées (« Camille fait partie… », « cette personne »).

### Décisions touchant aux règles métier de diffusion ou aux droits

- **Aucune.** Les calculs réutilisent les fonctions existantes (affectations, compilation, comparaison de publication) ;
  aucune règle de priorité, période, exception ou verrouillage n'est modifiée ; pas de nouveau droit.
- À noter : la validation d'un import ou d'une synchronisation reste soumise à la confirmation existante en cas de
  changement massif (inchangé) ; l'aperçu montre maintenant tout avant cette confirmation.

## Points à valider

- Pilote : lisibilité de l'explication avec des affectations réelles (noms longs, nombreuses exceptions).
- Outlook 2019 : rien de spécifique à ce chantier (la fiche affiche ce que les postes signalent ; l'agent n'est pas modifié).

## Besoins hors périmètre (pour la conversation principale)

1. **`tests/e2e/admin-ux.cjs` ligne 44** attend la fenêtre « Quitter sans enregistrer ? » ; le socle l'a renommée
   « Modifications non enregistrées » (`canLeave` → `choiceDialog`). Mettre à jour le parcours (bouton
   `[data-choice="leave"]`).
2. **Retour à plusieurs niveaux** : `rememberReturn` ne garde qu'un niveau (liste → fiche → affectation → fiche : le
   retour vers la liste est perdu). Contourné dans l'annuaire par le lien « Annuaire » de la fiche (dernière liste
   filtrée). Une pile de retours dans `core.js` le généraliserait.
3. `currentPlaceLabel()` n'utilise que le détail du chemin (`#/vue/détail`) : pour un écran adressé par paramètre
   (`?personne=`), le libellé est celui de la vue. L'annuaire passe son propre libellé (« fiche de … ») à
   `rememberReturn` ; un `viewMeta.label(params)` dans le socle serait plus général.
4. `viewMeta.directory.detail` (socle) cherche une personne par le détail du chemin ; la fiche utilise `?personne=` :
   sans effet, peut être simplifié.
5. Écran **Postes** : accepter `#/agents?adresse=<adresse>` (contrat) — la fiche lie directement `#/agents/<id>` pour
   l'instant.
