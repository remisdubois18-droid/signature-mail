# Chantier UX 2 — parcours de la console pour le service communication

But : une personne du service communication sait **créer une signature, choisir qui la reçoit et vérifier sa diffusion**
sans comprendre l'agent Outlook. Demande du commanditaire du 2026-11-20 (sections 1 à 6), découpée en quatre chantiers
menés en parallèle puis fusionnés. Les captures « avant » sont dans le bloc-notes de la conversation principale.

## Socle commun (déjà fait, conversation principale — ne pas modifier sans le signaler)

`wwwroot/core.js` :
- **Adresse d'écran avec paramètres** : `#/vue[/détail][?clé=valeur]`. `parseRoute(hash)`, `routeParams()`,
  `routeHref(vue, détail, params)`. Chaque écran reçoit `render(main, detail, params)` (params = `URLSearchParams`).
- **Retour à la position précédente** : `contextLink({ href, text, className })` (lien qui retient l'écran courant),
  `goWithReturn(href)` (même chose pour un bouton), `rememberReturn(href)`. L'écran d'arrivée affiche automatiquement
  « Retour : … » dans l'en-tête ; le retour restaure les filtres (s'ils sont dans l'adresse) et le défilement.
  → Mettez dans l'adresse (`history.replaceState`) les filtres qui doivent être retrouvés au retour.
- **Saisie protégée** : `setLeaveGuard(() => message | null, { save: async () => ({ ok: true }) | ({ ok: false, message }) })`.
  Quitter l'écran propose « Enregistrer et continuer » ; **« Publier » enregistre d'abord la saisie** puis calcule la revue
  d'impact sur ce qui vient d'être enregistré. En cas d'échec, `save` laisse la saisie à l'écran, affiche l'erreur à côté du
  champ et renvoie `{ ok: false, message }` (message exploitable : quoi corriger, où).
- `choiceDialog({ title, message, choices: [{ value, label, kind }] })`, `alertDialog({ …, className: 'dialog-wide' })`.
- Classes CSS communes : `.error-box`, `.warning-box`, `.ok-box`, `.unavailable-box`, `.dialog-wide`, `.back-chip`.
- Menu : « Modèles de signature » (`#/templates`), « Affectations » (`#/rules`), « Qui reçoit quoi » (`#/result`),
  « Annuaire », « Publications », « Postes Outlook ». Une règle s'appelle désormais **une affectation** dans l'interface.
- **Publication** : `publishNow()` → enregistrement de la saisie, revue d'impact (`view-publish.js`,
  `GET /api/publications/review`, jeton `reviewToken` vérifié par `POST /api/publish`), suivi `#/publications/<version>`.

## Adresses partagées entre chantiers (contrat)

| Adresse | Écran | Chantier |
|---|---|---|
| `#/directory?personne=<id>` | Fiche de consultation d'une personne | A |
| `#/directory?groupe=<nom>` | Annuaire filtré sur un groupe | A |
| `#/templates` · `#/templates/<id>` | Catalogue · éditeur | B |
| `#/templates/nouveau?depart=<point de départ>&nom=<nom>` | Nouveau modèle (brouillon non enregistré) | B |
| `#/rules` · `#/rules?regle=<id>` | Affectations · formulaire de l'affectation ouvert | C |
| `#/rules?nouvelle=1&modele=<templateId>` | Nouvelle affectation, modèle présélectionné | C |
| `#/result/template:<id>` · `#/result/rule:<id>` · `#/result/template:none` | Qui reçoit quoi filtré (existant) | C |
| `#/agents?filtre=<Stale\|Outdated\|Refused\|…>` · `#/agents?adresse=<adresse>` · `#/agents/<id>` | Postes filtrés · fiche | principal |
| `#/publications/<version>` | Suivi d'une publication | principal |

Toujours utiliser `contextLink`/`goWithReturn` pour ces liens (retour possible).

## Répartition des fichiers

| Chantier | Fichiers (seul à les modifier) |
|---|---|
| Principal | `core.js`, `app.js`, `app.css`, `index.html`, `view-home.*`, `view-agents.*`, `view-publications.*`, `view-publish.js`, `view-settings.*`, `ServerApp.Publications.cs`, `ServerApp.Review.cs`, `ServerApp.Agents.cs`, `WorkspaceStore.Review.cs`, `WorkspaceStore.Agents.cs` |
| A — Annuaire | `view-directory.*`, `ServerApp.Directory.cs`, `WorkspaceStore.Directory*.cs`, `DirectoryImport/**` |
| B — Modèles | `view-templates.*`, `ServerApp.Templates.cs`, `WorkspaceStore.Templates.cs`, `DemoData.cs` (points de départ) |
| C — Affectations | `view-rules.*`, `view-result.*`, `ServerApp.Rules.cs` |

Nouveaux fichiers : libres s'ils sont préfixés par le chantier (`ui-annuaire-*.js`, `ux-modeles-*.cjs`…). Un besoin dans un
fichier d'un autre chantier : le noter dans le rapport (la conversation principale l'intègre à la fusion). `app.js` : seule
l'inscription d'un nouvel écran est permise (conflit trivial). Styles propres à un écran : dans son `view-*.css`.

## Règles

- Interface **en français simple**, pas de jargon technique (« agent », « variante », « paquet », « règle » à éviter côté
  communication ; « poste », « signature », « affectation »). Formulations précises et vraies (ce que sait réellement la console).
- Réutiliser les fonctions métier existantes (`/api/rules/coverage`, `/api/rules/explain`, `/api/assignments`,
  `/api/templates/overview`, `/api/preview`, `/api/directory/import/preview`, `/api/directory/ad/preview`…) ; ajouter une
  API seulement si nécessaire, dans les fichiers du chantier, avec tests.
- Aucune donnée insérée par `innerHTML` ; aperçus de signature seulement par `previewFrame` (iframe sandbox).
- Clavier : tout est atteignable et utilisable au clavier, focus visible, fenêtres fermées par Échap. Tablette (820 px) :
  pas de débordement horizontal. Annuaire volumineux (3 000 personnes) : l'écran reste fluide (pagination ou affichage
  progressif, pas de 3 000 aperçus).
- **Décisions qui modifient les droits de publication ou les règles métier de diffusion** (qui reçoit quoi, priorité,
  périodes, verrouillage) : ne pas les prendre seul ; les lister explicitement dans le rapport.
- Tests : `dotnet test --solution SignatureManager.slnx` vert ; parcours Chromium `tests/e2e/*.cjs` verts
  (`tools/console-e2e.sh <captures> <fichier>`), ajouter un parcours `tests/e2e/ux-<chantier>.cjs` avec captures
  ordinateur (1440×900) et tablette (820×1180). Mettre à jour les parcours existants touchés par le chantier.
- Rapport `docs/chantiers/ux-<chantier>.md` : fait, décisions, points à valider (Outlook 2019, pilote), besoins hors périmètre.
- Commits dans la branche du chantier, messages en français, avec les lignes d'attribution habituelles. Pas de push.

## Bilan de la fusion (2026-11-20)

- Chantiers A (annuaire), B (modèles), C (affectations) fusionnés sans conflit ; remarques intégrées au socle : retour
  sur plusieurs niveaux et libellé de retour fourni par l'écran (A), adresse précédente lue dans l'événement de
  navigation (C), retour gardé quand l'écran d'arrivée réécrit son adresse (B et parcours complet), ordre des
  affectations comparé en relatif dans la revue (insérer une affectation ne « déplace » plus les autres).
- Parcours complet `tests/e2e/ux-parcours-complet.cjs` vert ; décisions à valider : `docs/QUESTIONS.md` (Q-UX-01 à 04).
