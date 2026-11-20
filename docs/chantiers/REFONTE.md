# Refonte « agir d'abord » — ergonomie de toute la console

Demande du commanditaire (2026-11-20) : « refonds directement l'ergonomie de toute la console ; carte blanche sur les mots,
le menu, l'ordre des écrans, les boutons, la mise en page et les interactions ; une refonte cohérente livrée en une fois ».

**Critère de réussite** : une personne du service communication qui découvre l'outil ajoute une bannière de Noël sous les
signatures Outlook, choisit les destinataires et les dates, vérifie le résultat et confirme l'envoi, **sans documentation
et sans connaître les mots « modèle », « affectation » ou « publication »**.

## 1. Ce qui change sur le fond (socle serveur, déjà fait — commit 757aa94 et suivants)

| Notion | Avant | Maintenant |
|---|---|---|
| Bannière | un « complément » était une signature à part : l'appliquer **remplaçait** la signature de l'organisation | **ajout** (`rule.layer = "Addition"`) empilé **sous** la signature de chacun (organisation ou personnelle), sans la remplacer ; plusieurs ajouts s'empilent |
| Garder sa propre signature | impossible à exprimer (seulement « aucune signature ») | `action = "KeepPersonal"` : la personne garde la signature écrite dans Outlook ; les bannières s'y ajoutent. « Aucune signature » (`NoSignature`) = comptes techniques : rien, pas même une bannière |
| Destinataires | une cible | une cible **plus** `alsoTargets` (plusieurs groupes ou personnes) et des exceptions |
| Brouillon | n'existait pas (tout enregistrement partait au prochain envoi) | `rule.draft = true` : gardé pour plus tard, **jamais** compté ni envoyé, même quand un collègue envoie les siens ; seul un envoi qui le **nomme** le marque prêt (`POST /api/publish { reviewToken, ready: [id] }`) |
| Auteur | inconnu | chaque modification enregistrée note qui (console partagée) et quand (`stamps`) |
| Écrasement entre collègues | `PUT /api/rules` réécrivait toute la liste | `PUT /api/rules/{id}` (une règle), `POST /api/rules/{id}/action`, `POST /api/ajouts` ; `PUT /api/rules?revision=` refusé (409) si la liste a changé |

### API utiles aux écrans

- `GET /api/rules` → `{ rules, issues, states: { id: draft|new|changed|sent }, stamps: { id: { by, byId, atUtc } }, revision }`
  (chargés dans `state.rules`, `state.ruleStates`, `state.ruleStamps`, `state.rulesRevision` par `loadAll()`).
- `PUT /api/rules/{id}` (une règle ; `id` = `nouvelle` pour créer) → `{ rule, state, revision }`.
- `POST /api/rules/{id}/action { action: arreter|reprendre|dates|dupliquer|supprimer|pret|brouillon, validFrom, validUntil, clearFrom, clearUntil }`.
- `POST /api/ajouts/bilan { rule, template, personId? }` → bilan chiffré d'une bannière : `reference`, `audience`,
  `recipients`, `excluded(People)`, `withoutSignature(People)`, `disabled`, `bases` (sous quelle signature), `stacked`,
  `stackedWith`, `postes`, `example { baseKind, baseName, baseHtml, additionHtml, otherAdditions, name }`, `templateIssues`.
- `POST /api/ajouts { rule, template }` (règle d'ajout + bannière en une fois ; `rule.draft` = gardé pour plus tard) ;
  `GET /api/ajouts/{id}` → `{ rule, template, state, stamp, sharedWith }`.
- `GET /api/travaux` → `{ today, drafts: [ligne], campaigns: [ligne], hasUnpublishedChanges }` ;
  ligne = `{ rule, state: brouillon|prete|programmee|active, kind: banniere|image|signature, templateName, audience, stamp }`.
- `GET /api/publications/review?pret=id1,id2` → bilan d'envoi (+ `ready`, `drafts`, `stamps`, `currentUserId`).
- `GET /api/rules/explain?address=` → + `additions` (bannières et leur sort), `personal`.
- `GET /api/status` → + `pendingCount`, `drafts`.

## 2. Vocabulaire (à employer partout, à l'oral comme à l'écran)

| Ne plus écrire | Écrire |
|---|---|
| modèle, modèle de signature | **signature** (de l'organisation) ; **bannière** pour un ajout sous la signature |
| complément | **ajout sous la signature de chacun** / bannière |
| affectation, règle | **destinataires** ; une ligne = **une phrase** (« Le groupe Ventes reçoit la signature « Commerciale » ») |
| publication, publier, version N | **envoi aux PC** ; bouton **« Envoyer aux PC »** ; écran **« Envois aux PC »** ; « l'envoi du 20 novembre à 10 h 42 » (n° en second) |
| bénéficiaires | **personnes** (« 248 personnes ») |
| annuaire | **Personnes et services** |
| postes Outlook | **PC équipés** (un « PC ») |
| paramètres | **Réglages** |
| priorité | **ordre** (« la première de la liste qui concerne une personne décide ») |
| verrouillage imposé / remplie seulement | « **modifiable par la personne** : oui / non » |
| exception | « **sauf** … » / exceptions |
| brouillon | **brouillon** (« gardé pour plus tard : rien n'est envoyé ») |
| campagne | campagne = bannière ou signature **avec des dates** |

États d'une règle (`ui-commun.js` : `ruleState`, `stateBadge`) : **Brouillon**, **Prête à envoyer**, **Programmée**,
**Active**, **Terminée**, **Arrêtée**.

## 3. Menu et adresses

Menu : **Accueil** · **Signatures et bannières** · **Destinataires et périodes** · **Personnes et services** ·
**Envois aux PC** — puis, plus discrets : **PC équipés** · **Réglages** (· Comptes et sécurité en console partagée).
En-tête : pastille « 3 changements prêts » / « Tout est envoyé » (cliquable) + bouton **« Envoyer aux PC »**.

| Adresse | Écran | Responsable |
|---|---|---|
| `#/home` | Accueil : « Que souhaitez-vous faire ? », recherche d'une personne, « En cours », « Dernier envoi » | principal |
| `#/banniere`, `#/banniere/<id>` | Assistant « Ajouter une bannière » (création, reprise d'un brouillon, modification) | principal |
| `#/image`, `#/image/<id>` | Assistant « Retirer ou remplacer une image » | principal |
| `#/campagne/<id>` | Fiche d'une campagne (bannière ou signature à dates) : résumé, avant / pendant / après, Reprendre, Dupliquer, Prolonger, Arrêter | **R2** |
| `#/templates`, `#/templates/<id>` | Signatures et bannières (catalogue, création, éditeur) | **R1** |
| `#/rules` (+ `?regle=<id>`, `?nouvelle=1&modele=<id>` formulaire prérempli), `#/result` | Destinataires et périodes ; « Signature de chacun » (tableau) | **R2** |
| `#/directory` (+ `?personne=`) | Personnes et services | **R3** |
| `#/publications(/<n>)` | Envois aux PC (prêt à envoyer, historique, suivi) | **R3** |
| `#/agents(/<id>)` | PC équipés | **R3** |
| `#/settings`, `#/admins`, `#/simulator` | Réglages, comptes, outil passerelle | principal |

## 4. Principes d'écran

1. **L'action suivante ressort** : un seul bouton bleu par écran, celui qu'on attend à cette étape. Le menu « ⋯ » est
   réservé aux opérations secondaires.
2. **Des phrases, pas des champs** : chaque décision se lit comme une phrase (`ruleSentence`), chaque période aussi
   (`periodSentence` : « du lundi 1er décembre au mercredi 31 décembre 2026 inclus »).
3. **Les nombres viennent des données réelles** (API) ; jamais « 248 » codé en dur.
4. **Aperçu toujours visible** pendant une modification ; quand la console ne connaît pas la signature personnelle réelle,
   l'aperçu dit « **Exemple de signature personnelle** » (`personalExampleHtml`, `bannerPreview`).
5. **Personnes ciblées ≠ PC confirmés** : « 248 personnes » (prévu) n'est jamais présenté comme « 248 PC ont reçu ».
6. **Enregistrer n'envoie jamais** : l'envoi est une décision explicite (« Envoyer aux PC » / « Confirmer l'envoi aux
   PC »). Après une action, dire où retrouver le travail (« Brouillon enregistré : il est dans l'accueil, rubrique En
   cours ») ou comment suivre l'envoi.
7. **Reprendre sans perte** : `setLeaveGuard(fn, { save })` sur tout écran de saisie ; un échec d'enregistrement garde la
   saisie et dit comment réessayer.
8. **Tablette (820 px)** : une colonne, aperçu repliable ou en onglet, saisie conservée en passant de l'édition à
   l'aperçu ; aucun défilement horizontal. Clavier : tout est atteignable, focus visible.
9. **Aucune fonction retirée**, données et droits inchangés : au pire, un clic de plus (second niveau, « ⋯ », « Plus
   d'options »).

## 5. Briques communes (`wwwroot/ui-commun.js`, principal — à réutiliser, ne pas recopier)

`WORDS`, `dayText`, `longDayText`, `periodText`, `periodSentence`, `addDays`, `personByKey`, `templateName`, `templateOf`,
`isBanner`, `ruleLabel`, `targetsOf`, `audienceText`, `ruleSentence`, `ruleState`, `STATES`, `stateBadge`, `stampText`,
`audiencePicker` (tout le personnel / groupes / personnes + exceptions), `searchPicker`, `periodPicker` (dates incluses),
`personalExampleHtml`, `bannerPreview`. `core.js` : `publishNow({ ready, highlight, title })` ouvre le bilan d'envoi.
Besoin d'une brique commune nouvelle : la noter dans le rapport (le principal l'ajoute à la fusion).

## 6. Chantiers

| Chantier | Fichiers (seul à les modifier) | Parcours à garder ou réécrire |
|---|---|---|
| Principal | `core.js`, `app.js`, `index.html`, `app.css`, `ui-commun.js`, `view-home.*`, `view-publish.js`, `view-banniere.*`, `view-settings.*`, `view-login.*`, `view-admins.*`, `view-simulator.*`, serveur C# | `admin-ux`, `console-smoke`, `console-partagee`, `ux-parcours-complet`, nouveaux `refonte-*.cjs` |
| R1 Signatures et bannières | `view-templates.*`, `ui-modeles-*.js` | `ux-modeles`, `editeur`, `ux-complement` |
| R2 Destinataires et périodes | `view-rules.*`, `view-result.*`, `ui-affectations-*.js`, `view-campagne.*` (nouveau) | `ux-affectations`, `regles-publications` (partie destinataires) |
| R3 Personnes, envois, PC | `view-directory.*`, `ui-annuaire-*.js`, `view-publications.*`, `view-agents.*` | `ux-annuaire`, `annuaire-ad`, `postes`, `regles-publications` (partie envois) |

Une modification serveur nécessaire à un chantier : la décrire dans le rapport (le principal la fait), sauf petite
addition d'un champ en lecture dans un fichier `ServerApp.<Domaine>.cs` du chantier, à signaler.

Conventions : JavaScript natif, `h()` (jamais `innerHTML` avec des données), aperçus par `previewFrame`, CSP
`script-src 'self'`, français simple ; ports et dossiers propres à chaque chantier ; `tools/console-e2e.sh` choisit des
ports libres (`E2E_PORT`). Commits en français dans la branche du chantier, terminés par les deux lignes d'attribution
habituelles ; pas de push. Rapport `docs/chantiers/refonte-<chantier>.md` : avant / après par écran, sélecteurs changés,
besoins hors périmètre, captures (bloc-notes, dossier du chantier).

Inscription d'un écran nouveau (ex. `view-campagne.js`) : le chantier exporte `renderCampagne(main, detail, params)` et
le note dans son rapport ; le principal l'ajoute dans `app.js` et `index.html` à la fusion (dans la copie du chantier,
l'ajouter localement pour tester est permis — ces deux lignes seront reprises telles quelles).

## 7. Fusion et bilan (2026-11-20)

- Fusionnés : socle serveur et coque (principal), R1 Signatures et bannières, R2 Destinataires et périodes (dont la
  fiche de campagne `#/campagne/<id>`), R3 Personnes et services, Envois aux PC, PC équipés.
- Suites traitées à la fusion : `GET /api/templates` donne `placement`, `removeImages`, `assets` ; « Choisir les
  destinataires » d'une bannière ouvre l'assistant (`#/banniere?modele=`) en gardant une mise en page faite dans
  l'éditeur ; `DELETE /api/ajouts/{id}` ; renommer une bannière renomme sa règle ; `/api/rules/summary` avec bannières ;
  nouvelle ligne de signature placée avant « tout le personnel » ; messages serveur, alertes des PC et export en mots
  simples ; accords et virgules des phrases ; styles des briques communes dans `ui-commun.css` (préfixe `uc-`) ;
  conteneur propre à chaque écran (un écran quitté ne réécrit plus le suivant) ; zone d'actions stable dans l'assistant.
- Parcours demandés, automatisés : 1. Noël préparé, navigateur fermé, repris le lendemain depuis l'accueil, date
  modifiée, envoi confirmé, sans doublon (`refonte-parcours.cjs`) ; 2. ancien logo remplacé, texte et autres images
  conservés (`refonte-parcours.cjs` et, jusqu'au poste, `ComplementSignatureTests`) ; 3. signature d'une personne et PC
  en retard expliqué, correction ciblée (`refonte-personne.cjs`) ; 4. deux comptes : l'envoi d'Alice part avec le
  changement de Bruno (signalé), le brouillon de Bruno reste intact (`refonte-parcours.cjs`, `BrouillonsEnvoiTests`).
- Limites connues : l'heure de confirmation d'un envoi par un PC est déduite de ses 10 derniers comptes rendus ;
  `PUT /api/rules/{id}` n'a pas de contrôle « modifiée entre-temps » ligne par ligne (l'écran relit la ligne avant
  d'enregistrer) ; « Remplacer une image » ajoute la nouvelle image sous la signature (pas à l'emplacement exact de
  l'ancienne).
- À vérifier sur un vrai poste Outlook 2019 : rendu d'une bannière empilée sous la signature de l'organisation et sous une
  signature personnelle ; retrait d'un logo réellement recopié et réenregistré par Outlook ; bannière remise par le
  contrôle à l'envoi en mode strict ; début et fin d'une campagne appliqués par un PC resté éteint.
