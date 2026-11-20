# Refonte R3 — Personnes et services, Envois aux PC, PC équipés (rapport)

Conception commune : `docs/chantiers/REFONTE.md`. Branche du chantier, à partir de `fbd1d96`. Public : le service
communication (et, pour les PC, le technicien). Vocabulaire appliqué partout à l'écran : « personnes », « PC équipés »,
« envoi du 20 novembre à 10 h 42 (n° 12) », « Envoyer aux PC » (action) / « Envois aux PC » (écran) ; plus de
« modèle », « affectation », « publication », « version publiée », « annuaire », « poste ».

## Parcours visé

« Retrouver la signature d'une personne et expliquer pourquoi son poste signale encore l'ancienne version » : la
recherche (nom, adresse ou **service**) ouvre la fiche ; sous le titre, une ligne dit « Son PC n'a pas encore confirmé
l'envoi n° 2 » ; la carte **Sur son PC** dit « Dernier envoi aux PC : envoi du 20 novembre à 17 h 35 (n° 2) »,
puis « PC-CONSERV-07 a encore l'envoi n° 1 : il ne s'est pas manifesté depuis hier à 15 h 10. Éteint ? — Ce qu'il faut
faire : allumer ce PC et ouvrir Outlook ». Les personnes ciblées (prévu) et les PC qui ont confirmé (constaté) sont
toujours comptés à part.

## Avant / après par écran

### Personnes et services — liste (`#/directory`)
| Avant | Après |
|---|---|
| Titre « Annuaire » ; recherche « nom, adresse, service, groupe » | Titre **Personnes et services** ; recherche « une personne : nom, adresse e-mail ou service » |
| Un service se cherchait comme du texte | **Service et groupes proposés** sous la recherche (« Tout un service ? Service Conservatoire · 45 personnes ») : un clic affiche le service entier (filtre `service=` dans l'adresse) |
| — | **Entrée ouvre la fiche** quand une seule personne correspond (le compteur l'indique : « 1 personne — Entrée pour ouvrir sa fiche ») |
| Colonne « Signature prévue » : nom du modèle | Nom de la signature **+ bannière « … »** ajoutée dessous ; « Signature personnelle » ; raison d'« Aucune » en mots (« ligne « Comptes techniques » ») |
| Filtres : type, état, origine, groupe, signature | + **Service** (en tête du panneau) ; mêmes valeurs d'adresse qu'avant (`type`, `etat`, `origine`, `groupe`, `signature`) |
| Menu « Plus » : Importer, Active Directory, Exporter | Inchangé (libellé « Synchroniser avec l'Active Directory ») |

### Personnes et services — fiche (`#/directory?personne=<id>`)
| Avant | Après |
|---|---|
| Identité (fonction, service, téléphones, groupes) à gauche | **Coordonnées utilisées** : celles qui entrent réellement dans sa signature (lues dans la signature et ses bannières : `{{telephone}}`, `{{jobTitle\|Collaborateur}}`…), chacune avec sa source : la fiche (**Corriger** → champ ciblé du formulaire), **information par défaut de l'organisation** (lien Réglages, « Remplacer pour cette personne »), texte prévu par la signature quand le champ est vide, « vide : n'apparaît pas dans sa signature » (**Ajouter**), ou **AD — vient de l'annuaire de l'organisation : à corriger là-bas** (attribut en info-bulle, pas de lien) |
| « Sa signature aujourd'hui » : aperçu | **Signature prévue** (« aujourd'hui, telle qu'elle partira au prochain envoi aux PC ») : aperçu avec la bannière en place ; signature personnelle → **Exemple de signature personnelle** (nom et fonction de la personne, `personalExampleHtml`) + bannières, légende sous l'aperçu |
| Explication avec « affectation … prioritaire sur » | **Pourquoi :** « Camille Martin reçoit la signature « Conservatoire » parce que Camille fait partie du groupe Conservatoire. » puis l'ordre : « Dans Destinataires et périodes, la ligne « Conservatoire » est la première qui concerne Camille : elle passe avant « Tous les utilisateurs ». » Cas : tout le personnel, adresse nommée, garde sa signature, aucune signature, désactivée, aucune ligne ; « Sauf : … (exception) » |
| — | **Bannières** : « La bannière « Semaine de la mobilité » est ajoutée dessous (à partir du 20 novembre). », « La bannière « Noël » s'ajoutera dessous du 1er au 31 décembre inclus. », terminées, exclues par une exception |
| « Diffusion » : une ligne + détails prévu / publié / postes | Ligne d'état **sous le titre** (« Son PC n'a pas encore confirmé l'envoi n° 2 » + « Voir « Sur son PC » ») ; carte **Sur son PC** : dernier envoi nommé par sa date, une phrase par PC (confirmé à telle heure / sans nouvelles depuis … éteint ? / récupération en cours / signale une erreur) et **Ce qu'il faut faire** ; « Sa signature a changé depuis le dernier envoi : elle partira au prochain envoi aux PC » avec un bouton « Envoyer aux PC » ; **Détails techniques** (ouverts d'office en cas d'écart) : tuiles *Prévu par la console* / *Dernier envoi (n° 2)* / *Son PC* (« Envoi n° 2 confirmé par 0 PC sur 1 ») et tableau des PC |
| Lecture des postes en échec : « Suivi indisponible » | Inchangé (jamais « aucun PC ») ; la signature et les coordonnées restent lisibles |

### Personnes et services — formulaire
- **Adresse directe vers un champ** : `#/directory?personne=<id>&modifier=1&champ=telephone` — section « Plus
  d'informations » dépliée si besoin, champ centré, mis en évidence, curseur dedans (texte sélectionné). `champ` accepte
  les clés de la fiche (`telephone`, `jobTitle`, `city`, `ext.matricule`…) et des mots courants (`tel`, `fonction`,
  `service`, `ville`, `adresse`, `groupes`, `alias`…).
- Champs tenus par l'Active Directory : « Vient de l'annuaire de l'organisation : à corriger là-bas (attribut « title ») ».
- Saisie protégée (`setLeaveGuard(fn, { save })`) et échec d'enregistrement (saisie conservée, erreur à côté du champ) :
  inchangés. Messages : « Modifications enregistrées. Elles partiront au prochain envoi aux PC ».

### Import et Active Directory (second niveau, inchangés sur le fond)
Mots seulement : « Remplacer toute la liste », « retirée de la liste des personnes », « Personnes mises à jour. Les
signatures changeront au prochain envoi aux PC », titre **Synchronisation avec l'Active Directory**, « Type de serveur »,
« Racine (base de recherche) ». Aperçu des changements, validation et historique de synchronisation conservés.

### Envois aux PC — liste (`#/publications`)
| Avant | Après |
|---|---|
| Titre « Publications » ; une phrase « Modifié depuis la version 2 : les personnes » + « Vérifier les changements » | **Prêt à envoyer** : chaque changement lisible (phrase de la ligne de destinataires `ruleSentence`, « Bannière « Noël » », « Fiche de Camille Rousseau modifiée (téléphone) »), étiquette Ajout / Modification / Suppression, **auteur et heure** (`stampText`), lien « Voir » ; impact « Au prochain envoi : 3 personnes changent de signature » (personnes distinctes ; adresses si la liste est tronquée) ; bouton **Envoyer aux PC** (`publishNow()`) |
| Brouillons invisibles | **Gardés pour plus tard — ne partiront pas** : brouillons avec auteur et lien **Reprendre** (`#/banniere/<id>` ou `#/rules?regle=<id>`) |
| « Version 2 publiée … signalée par 3 postes sur 5 » | **Dernier envoi** : « Envoi du 20 novembre à 17 h 35 (n° 2) — Prévu pour 79 personnes · 2 PC ont confirmé · 2 en attente · 1 en erreur (sur 5 PC équipés) », chaque nombre ouvre la liste correspondante du suivi |
| Historique « Version N » | **Historique des envois** : « Envoi du 20 novembre à 17 h 35 (n° 2) » ; « Ce qui a changé depuis l'envoi n° 1 » (Signatures et bannières, Destinataires et périodes, Personnes) ; menu ⋯ : « Revenir à cet envoi… », « Télécharger le kit passerelle » |

### Envois aux PC — suivi d'un envoi (`#/publications/<n>[?liste=confirmes|attente|erreur]`)
- Titre « Envoi du 20 novembre à 17 h 35 (n° 2) », « Envoyé aux PC aujourd'hui à 17 h 35 » + En place / Remplacé.
- Deux blocs côte à côte : **Personnes ciblées (prévu)** « 79 personnes — reçoivent une signature · 79 adresses e-mail »
  et **PC qui ont confirmé (constaté)** « 2 sur 5 PC équipés », avec la phrase « ces deux nombres ne se comparent pas ».
- **Confirmation par les PC** : jauge, puis trois listes ouvrables (**En erreur**, **En attente**, **Ont confirmé**),
  chaque PC cliquable vers sa fiche et chaque personne vers sa fiche, avec la raison (« a encore l'envoi n° 1 : il ne
  s'est pas manifesté depuis hier à 15 h 10. Éteint ? », « a confirmé l'envoi n° 2 aujourd'hui à 17 h 32 ») et « À
  faire ». Erreur et attente ouvertes d'office ; `?liste=` ouvre et amène à la liste demandée. Mise à jour toutes les 20 s.
- Envoi ancien : bouton **Revenir à cet envoi…** dans l'en-tête.

### Envois aux PC — retour à un envoi précédent
Fenêtre « Revenir à l'envoi du … (n° 1) ? » : **Ce qui va se passer** (repart comme nouvel envoi n° 3, avec les
personnes d'aujourd'hui, l'envoi n° 2 reste dans l'historique, les brouillons restent gardés), changements prêts
remplacés ou envoyés en même temps, **Conséquences pour les signatures** (compteurs et listes), personnes arrivées depuis,
signatures et bannières créées depuis ; bouton « Revenir à l'envoi n° 1 et envoyer aux PC ».

### PC équipés (`#/agents`, `#/agents/<id>`)
- Vocabulaire « PC » et « envoi » : synthèse « 5 PC équipés · 3 sur 5 ont confirmé le dernier envoi (n° 2) », alertes
  (« 1 PC sans nouvelles depuis plus de 24 h », « 1 PC en retard sur le dernier envoi »…), colonnes PC / Compte Outlook
  (+ nom de la personne) / **Envoi reçu** (« À jour (n° 2) », « n° 1 → n° 2 »), messages d'alerte réécrits côté console.
- Filtres repris de l'adresse **inchangés** : `#/agents?filtre=all|alerts|ok|Stale|Outdated|Refused|Error|SendCheck|UnknownAccount|NoOutlook|NoAccount|strict`, `?adresse=`, `?q=`.
- Tablette (820 px) : tableau sans défilement horizontal.
- Fiche d'un PC : titre = nom du PC, « Session Windows : … · PC de Camille Martin » ; **verdict** en tête du diagnostic
  (« L'écart vient du PC, qui a encore l'envoi n° 1 : … » + **Ce qu'il faut faire**), puis par compte : prévu par la
  console / dernier envoi / ce PC ; comptes Outlook, détails techniques, comptes rendus, retrait inchangés (mots).
- Export : fichier `pc-equipes.csv`, en-têtes « PC », « Envoi appliqué (n°) », « Dernier envoi (n°) »…

## Ce qui a été déplacé
- L'identité de la fiche devient « Coordonnées utilisées » (les champs utilisés d'abord) ; société, adresse, alias,
  type, origine restent dans « Plus d'informations ».
- La ligne d'état de la diffusion monte sous le titre de la fiche ; les tuiles et le tableau des PC passent dans
  « Détails techniques ».
- « Vérifier les changements » (Publications) devient le bouton « Envoyer aux PC » de « Prêt à envoyer ».
- « Revenir à cette version » : toujours dans le menu ⋯ de l'historique, et aussi en tête du suivi d'un envoi ancien.
- Aucune fonction retirée.

## Fichiers
- Modifiés : `view-directory.js/.css`, `view-publications.js/.css`, `view-agents.js/.css`.
- **Nouveau** : `wwwroot/ui-annuaire-suivi.js` (briques des trois écrans) : `envoiName(n, at)` (« envoi du 20 novembre
  à 10 h 42 (n° 12) »), `envoiHref`, `readFleet`, `readSuivi`, `pcState(agent, n, ctx)` (confirmé / en attente :
  éteint, sans nouvelles, récupération, retard / en erreur, avec « ce qu'il faut faire »), `confirmationFromHistory`,
  `alertText` (alertes en mots « PC »), `pcPeople`, `pcPeopleLinks`, `pcsFor`. Chargé par import : rien à ajouter
  dans `index.html` ni `app.js`.
- **Serveur (petite addition en lecture, signalée)** : `GET /api/publications/{n}/suivi` dans
  `ServerApp.Publications.cs` → `{ version, persons, personsWithSignature, addresses, addressesWithSignature,
  confirmations: { agentId: { atUtc, atMost } } }` (personnes ciblées par le paquet de l'envoi ; heure de confirmation
  de chaque PC d'après ses comptes rendus, « au plus tard » si son historique de 10 comptes rendus est tronqué). Test
  `tests/SigMgr.Server.Tests/EnvoiSuiviTests.cs`.

## Sélecteurs et textes changés (parcours d'autres chantiers, non modifiés)
Identifiants conservés : `#publication-summary`, `#publication-fleet`, `#publication-<n>`, `.row-menu`, kit passerelle,
`#publication-last`, `#pending-changes`, `#agent-diagnostic`, `.diag-conclusion`, `#agent-alerts`, `#dir-diag`,
`#dir-postes .dir-postes-table`, `#dir-explain`, `#dir-diffusion(-line|-toggle)`, `#dir-edit`, `#dir-person-actions`,
`#dir-search`, `#dir-filters`, `#dir-actions`, `#dir-menu-*`, `#fleet-*`, `#trial-*`, `#strict-mode`.

| Parcours | Ligne | Avant | À écrire |
|---|---|---|---|
| `ux-parcours-complet.cjs` | 111 | `#publication-summary >> text=Version 2 publiée` | `#publication-summary >> text=Envoyé aux PC` (et `h1` contient `(n° 2)`) |
| | 112 / 117 | `#publication-fleet >> text=Version 2 signalée par 0 poste sur 2 connus` / `1 poste` | `#publication-fleet >> text=0 PC sur 2 a confirmé cet envoi` / `1 PC sur 2 a confirmé cet envoi` |
| | 118 / 122 | `#publication-fleet a:has-text("PC-CONSERV-07")` | inchangé (liste « En attente » ouverte d'office) |
| | 125 | `L'écart vient du poste`, `version 1 appliquée` | `L'écart vient du PC`, `l'envoi n° 1` |
| | 131 | `Version publiée n° 2`, `Version 2 signalée par 0 sur 1` | `Dernier envoi (n° 2)`, `Envoi n° 2 confirmé par 0 PC sur 1` |
| `console-smoke.cjs` | 172 | `#publication-summary >> text=Version 1 publiée` | `#publication-summary >> text=Envoyé aux PC` |
| `admin-ux.cjs` | 78 / 164 | `… text=Version 1 publiée` / `Version 2 publiée` | `… text=Envoyé aux PC` (l'adresse `#/publications/1` reste vérifiée) |
| `ux-complement.cjs` (R1) | 88 | `#publication-summary >> text=Version 1 publiée` | `#publication-summary >> text=Envoyé aux PC` |

Dans mes parcours : `#pending-review` (« Vérifier les changements ») → `#pending-send` (« Envoyer aux PC ») ; nouveaux
`#pending-items`, `#pending-impact`, `#pending-drafts`, `#suivi-personnes`, `#suivi-pc`, `#suivi-confirmes`,
`#suivi-attente`, `#suivi-erreur`, `#followup-restore`, `#dir-suggest`, `#dir-coordonnees .dir-coord[data-field]`,
`a.dir-fix`, `#dir-pc`, `#dir-banners`, `.dir-see-pc`, `.dir-field-target`, `#agent-verdict`.

## Besoins hors périmètre
1. **Bogue serveur (R2 ou principal)** : `POST /api/rules/summary` répond **500** (`KeyNotFoundException`,
   `ServerApp.Affectations.cs:54`) dès qu'un brouillon existe : `RulesExplainer.Coverage` ignore les brouillons, le
   dictionnaire n'a pas leur index. L'écran Destinataires et périodes ne se charge plus avec un brouillon. Mon parcours
   `regles-publications.cjs` supprime son brouillon après l'avoir vérifié pour ne pas en dépendre.
2. **Fiche d'une personne** (`PersonDetailsFor`, `ServerApp.DirectoryPeople.cs`) : `addresses[].planned` ne nomme pas
   les bannières ni « signature personnelle » (il manque `names.AddVariants(draft.Variants)`) ; la console s'appuie sur
   `explanation.additions` et `explanation.status`. À corriger côté serveur pour la cohérence.
3. **Messages du serveur à l'ancien vocabulaire**, réécrits par la console : `AgentAlert.Message` (« poste »,
   « publications », « annuaire »), résumé des comptes rendus (« compte inconnu de l'annuaire », « (règle) »),
   `PublicationDetail` (« publication »), `PlannedSignature.Reason` (« affectation « … » »), `summary` de
   `/api/rules/explain`. À reformuler dans le serveur (le principal) ; la console continuera de fonctionner.
4. **`core.js`** : `lastContactText` dit « poste » (j'utilise ma propre phrase) ; `viewMeta.publications.detail` donne
   « Envoi n° 2 » dans le fil d'Ariane (pourrait utiliser `envoiName`).
5. **Briques communes à envisager** (`ui-commun.js`) : `envoiName` (accueil, bilan d'envoi) ; option `title` dans
   `bannerPreview` (exemple de signature personnelle avec la fonction de la personne — je compose l'aperçu moi-même).
6. **`GET /api/templates`** ne renvoie pas `placement` : `isBanner(templateOf(id))` ne peut pas reconnaître une
   bannière depuis `state.templates` ; je la reconnais par les lignes `layer = "Addition"`.
7. **Adresses d'autres chantiers utilisées** : bannière d'une fiche → `#/campagne/<id>` (R2) ; brouillon de bannière →
   `#/banniere/<id>` (principal). Non inscrites dans ma copie : à vérifier à la fusion.
8. **Accueil (principal)** : « Version 2 signalée par 1 poste sur 2 connus » (`#home-last`) ; peut reprendre
   `readFleet`, `pcState`, `envoiName` et lier `#/publications/<n>?liste=attente|erreur`.
9. **Heure exacte de confirmation** : le serveur ne garde pas l'heure à laquelle un PC a appliqué un envoi ; je la déduis
   de ses 10 derniers comptes rendus (« au plus tard » sinon). Un champ `AppliedSinceUtc` sur `AgentRecord`
   (`WorkspaceStore.Agents.cs`) la rendrait exacte.

## Tests
- `dotnet test --solution SignatureManager.slnx` : 531 tests (530 + `EnvoiSuiviTests`), verts : 523 réussis, 8 ignorés
  (intégration LDAP, sans serveur de test, comme avant). Un test de durée
  (`FuzzTests.Deux_mille_messages_malformes_sans_blocage`, budget 2 s) a échoué une fois pendant une compilation
  parallèle, puis passé seul et dans la suite complète : sans rapport avec ce chantier.
- `E2E_PORT=5850 tools/console-e2e.sh <captures> tests/e2e/ux-annuaire.cjs tests/e2e/annuaire-ad.cjs tests/e2e/postes.cjs tests/e2e/regles-publications.cjs` : 4/4.
  Ajouts : recherche par service et Entrée qui ouvre la fiche ; fiche (signature prévue avec bannière, pourquoi et
  ordre, coordonnées utilisées, « Sur son PC » avec l'envoi nommé et ce qu'il faut faire, heure de confirmation d'un PC à
  jour, tuiles prévu / envoyé / PC) ; « Corriger » qui ouvre le téléphone ; adresse directe `&champ=ville` (section
  dépliée) ; coordonnées lisibles pendant une panne ; Prêt à envoyer (phrase, impact en personnes, brouillon à part et
  lien de reprise, ancien vocabulaire absent) ; suivi d'un envoi (personnes et PC à part, trois listes, PC et personne
  cliquables, `?liste=erreur`) ; retour à un envoi (ce qui va se passer, brouillon gardé) ; PC équipés (vocabulaire,
  `?filtre=Error`, verdict d'un PC, tablette sans défilement).
- La partie « destinataires » de `regles-publications.cjs` (R2) n'est pas modifiée. `annuaire-ad.cjs` vérifie aussi,
  avec l'OpenLDAP de test (`SIGMGR_LDAP_TEST`), qu'un champ tenu par l'AD est signalé sans « Corriger » (Docker absent
  ici : partie non exécutée ; affichage vérifié sur une fiche marquée AD, captures ci-dessous).

## Captures
Bloc-notes : `/tmp/claude-0/-home-user-signature-mail/fc1fe5fc-a557-5607-a5ee-1ba80136d26c/scratchpad/r3/captures/`
(Playwright, `locale: 'fr-FR'`, Europe/Paris ; `avant-*` sur `fbd1d96`, `apres-*` sur la branche ; `large` = 1440×900,
`tablette` = 820×1180 ; données fictives « Ville de Montval » : deux envois, bannière en place, bannière de Noël
programmée, brouillon, cinq PC dont un silencieux depuis la veille, un en erreur, un en attente).
Écrans : `personnes-liste`, `personnes-recherche-service`, `personnes-fiche-pc-silencieux`, `personnes-fiche-a-envoyer`,
`personnes-fiche-signature-personnelle`, `personnes-fiche-active-directory`, `personnes-formulaire-champ(-ad)`,
`personnes-import`, `personnes-active-directory`, `envois-liste`, `envois-suivi`, `envois-suivi-liste-erreur`,
`envois-suivi-ancien`, `envois-retour-bilan`, `pc-liste`, `pc-fiche`. Captures des parcours :
`/tmp/claude-0/-home-user-signature-mail/fc1fe5fc-a557-5607-a5ee-1ba80136d26c/scratchpad/r3/e2e/`.
