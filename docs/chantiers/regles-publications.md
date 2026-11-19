# Chantier E — Règles et publications (étape L1.4) : rapport

Branche : `claude/lot1-regles-publications` (partie de `claude/funny-dijkstra-gda1ga`). Date : 19/11/2026.

## 1. Ce qui est fait

### Règles (écran « Règles », `view-rules.js/css`)
- **Ordre de priorité expliqué** : encadré « Comment l'ordre des règles fonctionne » (lues de haut en bas, la première qui concerne la personne décide, règle désactivée ou hors période sautée, « Tous les utilisateurs » en dernier).
- **Ordre modifiable** sans saisir de numéro : poignée ⠿ à **glisser-déposer**, boutons **↑ ↓**, et **clavier** (poignée sélectionnée + flèches haut/bas ; le focus suit la règle déplacée ; annonce pour lecteur d'écran). La colonne « Ordre » affiche la position (1, 2, 3…) ; la priorité enregistrée est recalculée (10, 20, 30…) d'après l'ordre affiché.
- **Exceptions** (personnes ou groupes exclus) : ajout / retrait dans le panneau « Détails » de la règle, explication en clair (« c'est la règle suivante qui décide pour elle »).
- **Activer / désactiver** (case « Active », badge « Désactivée »), **dupliquer** (copie placée juste en dessous, nouvel identifiant attribué par le serveur), supprimer, périodes (inchangé).
- **« Pour qui cette règle s'applique »** : sous chaque nom, « → N personnes » ; dans « Détails » : qui reçoit la signature, qui est concerné mais servi par une règle placée avant (et laquelle), qui est exclu ; calculé **sur le brouillon affiché** (avant même d'enregistrer), à la date d'aperçu ; lien « Voir ces personnes dans Qui reçoit quoi ».
- Nouvelle règle insérée juste avant la règle par défaut « Tous les utilisateurs ».
- Vérifications affichées avec le **nom** de la règle plutôt que son identifiant.

### Qui reçoit quoi (`view-result.js/css`)
- **Recherche** (nom ou adresse), **filtres** par signature (dont « Aucune signature ») et par règle, compteur « N adresse(s) sur M », bouton « Effacer les filtres ». Filtre prérempli par l'adresse `#/result/rule:<id>` ou `#/result/template:<id>`.
- **Export** « Exporter (Excel) » : fichier CSV (UTF-8 avec BOM, séparateur `;`) avec les mêmes filtres que l'écran ; colonnes Nom, Adresse, Règle appliquée, Signature, Verrouillage, Signatures temporaires.
- **« Pourquoi cette signature ? »** pour la personne sélectionnée : une phrase de résumé (« Bruno Leroy reçoit la signature « Équipe commerciale » grâce à la règle n° 3 … : Bruno Leroy fait partie du groupe « Ventes » … ») puis le parcours de toutes les règles dans l'ordre, avec le sort de chacune (ne la concerne pas, exclue par une exception, désactivée, hors période, s'applique ✓, concernerait aussi mais déjà décidé).

### Publications (`view-publications.js/css`)
- **Historique détaillé** (une carte par version) : date, adresses, signatures différentes, sans signature, changements programmés, points d'attention, et **« Ce qui a changé » depuis la version précédente** : modèles, règles, personnes (ajouté / modifié avec le détail — « signature », « exceptions », « groupes », « téléphone »… — / retiré) et adresses dont la signature change (nouvelles, retirées, modifiées).
- **Modifications non publiées** : ce qui a été enregistré depuis la dernière publication et les adresses qui changeront ; erreurs bloquantes éventuelles.
- **Postes par version** (lecture de `/api/agents`) : nombre de postes à jour / en retard, barre par version, badge « N postes » sur chaque version.
- **Retour arrière** : « Revenir à cette version » (encart de confirmation en clair, annulable) → les modèles et règles de cette version sont **republiés comme une nouvelle version** (numéro supérieur), marquée « Retour à la version X ». L'historique n'est jamais réécrit ; les postes, qui refusent une version plus ancienne, appliquent la nouvelle.

### Serveur
- `SigMgr.Rules/RulesExplainer.cs` : `Explain` (parcours des règles pour une personne) et `Coverage` (pour qui chaque règle s'applique), tolérants à un brouillon incomplet, **mêmes correspondances que le moteur** (`RulesEngine.Matches` passé de `private` à `internal`, aucune autre modification du moteur).
- `SigMgr.Publishing/PublicationComparer.cs` : lecture de `data/assignments.json` d'un paquet existant et comparaison adresse par adresse. **Le format des paquets n'est pas modifié** (aucun champ ajouté ni retiré) ; les identifiants de variante ne dépendent pas du numéro de version, donc un même contenu republié est reconnu identique.
- `WorkspaceStore.Publications.cs` : à chaque publication, enregistrement **hors du paquet signé** de `source/` (modèles, règles, annuaire) et `history.json` (origine, changements) ; `GetPublicationHistory`, `GetPendingChanges`, `HasUnpublishedChanges`, `RestorePublicationAsync`, `PublishedAssignments`. Numéro de version = plus grand numéro existant (compteur **ou dossier sur disque**) + 1 : jamais de version égale ou inférieure, même après un arrêt brutal.
- `WorkspaceStore.cs` (partie publication) : `PublishAsync` délègue à `PublishLocked` (même verrou, même comportement, plus les sources et l'historique).
- API (toutes les modifications exigent l'en-tête anti-CSRF, comme le reste) :
  - `GET /api/publications` : mêmes champs qu'avant **plus** `restoredFromVersion`, `changes`, `canRestore` (ajout compatible).
  - `GET /api/publications/pending` : `lastPublishedVersion`, `hasUnpublishedChanges`, `changes`, `addresses`, `canPublish`, `issues`.
  - `POST /api/publications/{version}/restore` : retour arrière (409 si version absente, déjà en place ou sans sources ; 400 si la publication échoue — rien n'est alors modifié).
  - `POST /api/rules/coverage` `{ rules, date }`, `GET /api/rules/explain?address=&date=`, `GET /api/assignments/export?date=&q=&template=&rule=`.
  - `PUT /api/rules` : **validation stricte** ajoutée (500 règles et 200 exceptions par règle au plus, identifiants `[A-Za-z0-9._-]` ≤ 64, nom ≤ 200, valeurs ≤ 320, énumérations connues, cible et liste d'exceptions obligatoires) ; une règle dupliquée (même identifiant) reçoit un nouvel identifiant. Les erreurs **de fond** (pas de règle par défaut…) restent enregistrables et bloquent seulement la publication, comme avant.

## 2. Décisions et pourquoi

1. **Retour arrière = modèles + règles de l'ancienne version, annuaire d'aujourd'hui.** On revient en arrière presque toujours pour annuler une erreur de modèle ou de règle. Rétablir l'ancien annuaire redonnerait une signature à des personnes parties, retirerait les nouveaux arrivants et serait aussitôt défait par la synchronisation Active Directory (chantier D). Les modèles créés depuis sont **gardés** (inutilisés par les règles rétablies) pour ne pas perdre de travail.
2. **Nouvelle version, jamais réécriture** : le contenu est recompilé et signé sous le numéro suivant ; la nouvelle version est marquée « Retour à la version X ». Les postes et la passerelle n'ont rien à changer.
3. **Tout ou rien** : la compilation et la signature ont lieu avant toute écriture ; en cas d'échec, ni les modèles, ni les règles, ni le compteur ne bougent. Le brouillon remplacé est sauvegardé dans `publications/<n>/brouillon-remplace/`.
4. **Sources et historique hors du paquet signé** (`publications/<n>/source/`, `history.json`) : le paquet lu par l'agent et la passerelle reste strictement identique ; le kit passerelle et l'archive des agents n'empaquettent que `package/`.
5. **Images** : au retour arrière, une image absente du magasin est reprise du paquet de l'ancienne version (nom contrôlé, pas de chemin).
6. **Comparaison des personnes propriété par propriété** (JSON) : les champs que le chantier D ajoutera à `DirectoryRecord` sont pris en compte sans modification de mon code (libellé générique « autres informations » s'ils sont inconnus).
7. **Ordre = position affichée** : plus de saisie de numéro de priorité (source d'erreurs « priorité déjà utilisée ») ; la priorité est recalculée. L'ordre d'évaluation est inchangé pour les règles existantes.
8. **Confirmation dans la page** plutôt que `window.confirm` (que le chantier F remplace) : encart lisible, annulable, testable ; à remplacer par le composant commun de F à l'harmonisation si souhaité.
9. **Export CSV plutôt que .xlsx** : aucune dépendance ajoutée ; ouverture directe par Excel.

## 3. Faits 🟡 à confirmer

- 🟡 Excel 2019 en français ouvre le CSV (UTF-8 avec BOM, séparateur `;`) d'un double-clic avec les accents et les colonnes corrects — comportement courant, non vérifié sur le PC du commanditaire.
- 🟡 Le glisser-déposer (HTML5) ne fonctionne pas au doigt sur écran tactile dans la plupart des navigateurs ; les boutons ↑ ↓ restent disponibles.

## 4. Limites restantes

- Les publications faites **avant** ce chantier n'ont pas de sources : pas de retour arrière vers elles (bouton grisé, explication), et « ce qui a changé » se limite aux adresses.
- Pas de purge des anciennes versions (chaque version garde une copie de l'annuaire) ; à prévoir avec la sauvegarde (chantier A).
- L'auteur d'une publication n'est pas enregistré (pas de comptes en mode poste) ; à ajouter quand les comptes administrateur (chantier A) existeront.
- « Pourquoi cette signature ? » s'appuie sur les règles **enregistrées** ; le « pour qui » de l'écran Règles, lui, suit le brouillon non enregistré.
- Le retour arrière ne touche ni aux réglages des postes (mode strict) ni à l'annuaire (décision 1).
- Pour l'orchestrateur : l'indicateur « modifications non publiées » de l'en-tête (chantier F) peut s'appuyer sur `WorkspaceStore.HasUnpublishedChanges()` (comparaison exacte avec les sources de la dernière publication) ; `.sr-only` est défini dans `view-rules.css` et gagnerait à passer dans `app.css` ; sur petit écran, `.grid-2` d'`app.css` gagnerait à utiliser `minmax(0, 1fr)` (corrigé localement dans mes trois écrans).

- **Git** : les quatre premiers commits de la branche portent une ligne d'attribution automatique (« Co-Authored-By ») qui nomme un modèle d'IA, contraire à la règle 8. L'historique n'a pas été réécrit (règle 8 aussi) ; le dernier commit ne la porte plus. À traiter par l'orchestrateur à la fusion (fusion par écrasement par exemple) s'il le juge utile.

## 5. Menaces (numéros provisoires, à renuméroter à la fusion si besoin)

- **T-44 — Injection de formules dans l'export tableur** : un nom de règle, de personne ou de modèle commençant par `=`, `+`, `-`, `@` ou tabulation serait exécuté par Excel. Parade : cellule préfixée d'une apostrophe, entourée de guillemets, retours à la ligne neutralisés (test `Export_qui_recoit_quoi_pour_excel_protege_contre_les_formules`).
- **T-45 — Retour arrière détourné** (republier volontairement ou par erreur un contenu périmé, ou des sources modifiées sur le disque) : action réservée à la console (locale ; authentifiée en mode serveur via le chantier A), en-tête anti-CSRF, confirmation explicite, nouvelle version tracée « Retour à la version X », historique conservé et retour inverse possible, brouillon remplacé sauvegardé. Les sources sur disque relèvent de la même frontière de confiance que `rules.json` / `templates.json`. L'anti-retour en arrière des postes (version strictement croissante) est préservé.
- **T-46 — Données personnelles dupliquées** : chaque publication conserve une copie de l'annuaire (`source/directory.json`) et, en cas de retour arrière, du brouillon remplacé. Mêmes droits que l'espace de travail ; pas de purge automatique (limite §4).
- **T-47 — Déni de service par entrées volumineuses** (`PUT /api/rules`, `POST /api/rules/coverage`) : limites strictes (500 règles, 200 exceptions, longueurs), corps limité à 5 Mo, calcul linéaire en règles × personnes ; identifiants de règle restreints à des caractères sûrs (pas d'injection dans l'interface ni dans les fichiers).
- **T-48 — Divulgation par les explications** : « Pourquoi » et « Pour qui » révèlent les groupes des personnes ; ces informations sont déjà visibles dans l'annuaire de la console, réservée aux administrateurs.

## 6. Tests

Exécutés en local (CI GitHub indisponible) : `dotnet restore --locked-mode` (aucun `packages.lock.json` modifié), `dotnet build -c Release -warnaserror` (0 avertissement), tous les projets de tests, `tools/console-e2e.sh`.

| Projet | Avant | Après |
|---|---|---|
| SigMgr.Rules.Tests | 24 | **32** (+8 : `RulesExplainerTests`, dont l'égalité explication = décision du moteur) |
| SigMgr.Publishing.Tests | 11 | **16** (+5 : `PublicationComparerTests`, paquet signé relu et vérifié) |
| SigMgr.Server.Tests | 45 | **54** (+9 : `RulesPublicationsTests`, dont un **agent réel contre la console** qui applique la version du retour arrière) |
| SigMgr.Gateway.Tests | 118 | 118 (inchangé, vert) |
| SigMgr.Rendering.Tests | 60 | 60 |
| SigMgr.Signature.Core.Tests | 56 | 56 |
| **Total** | **314** | **336** |

Navigateur : `tests/e2e/console-smoke.cjs` inchangé et vert ; nouveau `tests/e2e/regles-publications.cjs` (exception, « pour qui », ordre au clavier et à la souris, dupliquer, désactiver, enregistrement ; recherche, filtres, export, « pourquoi » ; publication, changements, postes par version, retour arrière annulé puis confirmé ; petit écran sans débordement ; aucune erreur dans la console du navigateur). Agent Windows : non modifié.

## 7. Paragraphe pour le CHANGELOG

```markdown
### Ajouté (2026-11-19) — lot 1, règles et publications
- Règles : ordre expliqué et modifiable par glisser-déposer, boutons ↑ ↓ ou clavier ; exceptions (personnes ou groupes exclus) modifiables ; dupliquer ; « pour qui cette règle s'applique » (qui la reçoit, qui est servi par une règle placée avant, qui est exclu), calculé avant même d'enregistrer ; validation stricte des règles reçues par le serveur.
- Qui reçoit quoi : recherche, filtres par signature et par règle, export pour Excel (protégé contre les formules), et « Pourquoi cette signature ? » qui détaille règle par règle la décision pour une personne.
- Publications : historique détaillé (ce qui a changé depuis la version précédente : modèles, règles, personnes, adresses), modifications non publiées, postes par version, et **retour arrière** : une ancienne version est republiée comme nouvelle version (numéro supérieur), sans réécrire l'historique ; les postes l'appliquent normalement. Format des paquets signés inchangé (T-44 à T-48).
```

## 8. Texte pour le guide du commanditaire

> **Choisir qui reçoit quelle signature (écran « Règles »)**
>
> Les règles sont lues **de haut en bas** : pour chaque personne, la première règle qui la concerne décide. Laissez « Tous les utilisateurs » tout en bas : c'est la signature par défaut.
>
> - Pour changer l'ordre, faites glisser la poignée ⠿ au début de la ligne, ou cliquez sur ↑ / ↓.
> - Sous le nom de chaque règle, « → 2 personnes » indique combien de personnes la reçoivent. Cliquez dessus (ou sur « Détails ») pour voir leurs noms.
> - Pour **exclure** quelqu'un d'une règle (par exemple une personne du groupe Ventes qui doit garder la signature normale) : « Détails », choisissez « Une personne » puis son nom, et cliquez sur « Ajouter l'exception ».
> - « Dupliquer » copie une règle juste en dessous ; décochez « Active » pour mettre une règle de côté sans la supprimer.
> - N'oubliez pas **« Enregistrer les règles »**, puis **« Publier »** en haut à droite.
>
> **Vérifier (écran « Qui reçoit quoi »)**
>
> Tapez un nom dans la case de recherche ou choisissez une signature dans la liste pour filtrer. Cliquez sur une personne : sous l'aperçu, **« Pourquoi cette signature ? »** explique en une phrase quelle règle s'applique et pourquoi. « Exporter (Excel) » enregistre la liste affichée dans un fichier qui s'ouvre avec Excel.
>
> **Publier et revenir en arrière (écran « Publications »)**
>
> - « Modifications non publiées » montre ce qui partira à la prochaine publication.
> - Chaque version indique **ce qui a changé** depuis la précédente, et « Postes par version » combien de PC l'ont déjà reçue.
> - En cas d'erreur, cliquez sur **« Revenir à cette version »** sous une version précédente, puis confirmez. Les signatures de cette version sont renvoyées sous un **nouveau numéro** (par exemple la version 3 reprend le contenu de la version 1) : les PC la reçoivent automatiquement, comme une publication normale. Rien n'est effacé : vous pouvez toujours revenir à la version d'avant de la même façon.

## 9. Questions ouvertes (pour le commanditaire, via l'orchestrateur)

1. Au retour arrière, faut-il aussi proposer de rétablir l'annuaire de l'époque ? (Choix actuel : non, voir décision 1.)
2. Combien de versions garder dans l'historique (purge automatique, par exemple 12 mois) ?
3. L'export « Qui reçoit quoi » en CSV suffit-il, ou un vrai fichier Excel (.xlsx) est-il attendu ?
