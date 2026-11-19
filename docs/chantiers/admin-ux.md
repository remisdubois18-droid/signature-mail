# Chantier F — Refonte de l'administration (`admin-ux`) : rapport

Branche : `claude/lot1-admin-ux` (partie de `claude/funny-dijkstra-gda1ga`). État : **terminé** au sens de `LOT1.md`.

## Ce qui est fait

### Coque de la console (`index.html`, `app.js`, `core.js`, `app.css`)
- **Menu latéral par sections** (fond sombre, icône par entrée) : Tableau de bord ; *Signatures* : Modèles, Règles, Qui reçoit quoi ; *Personnes* : Annuaire ; *Diffusion* : Postes (Outlook), Publications ; *Administration* : Paramètres, Tester la passerelle (gardé, en entrée secondaire : c'est le lot 2).
- **En-tête** : fil d'Ariane (« Accueil › Signatures › Modèles › Signature classique »), **état de publication** sous forme de pastille (« Rien de publié », « Modifications non publiées », « Tout est publié » ; l'info-bulle donne la version et la date) et bouton **Publier** (mis en évidence quand il y a quelque chose à publier).
- **Bandeau jaune « Modifications non publiées »** sous l'en-tête, avec ce qui a changé (« vous avez modifié les règles ») et un bouton « Publier maintenant ». Désactivable dans les Paramètres ; masqué sur le tableau de bord (la carte de publication y joue ce rôle).
- **Publication avec confirmation** : une fenêtre résume ce qui a changé depuis la dernière version avant d'envoyer (désactivable). En cas d'erreur, une fenêtre liste les corrections nécessaires (au lieu d'un encadré ajouté en haut de la page).
- **Petit écran** (≤ 900 px) : menu replié derrière un bouton ☰, s'ouvre par-dessus le contenu (fond assombri, fermeture par Échap, ✕, clic à côté ou choix d'un écran ; le reste de la page est rendu inerte pendant ce temps). Sur téléphone (≤ 640 px), le fil d'Ariane se réduit au nom de l'écran, la pastille d'état à un point coloré. Aucun défilement horizontal de la page (vérifié par le test).
- Accessibilité : lien « Aller au contenu », vrais liens de navigation (`<a href>`, `aria-current`), contour de focus visible partout, titres d'onglet par écran (« Modèles — Exemple SA »), animations coupées si le système le demande (`prefers-reduced-motion`), contrastes AA (couleurs choisies et vérifiées : texte secondaire #535e70 sur blanc ≈ 6,4:1, accent #1d5fb0 ≈ 6,2:1, alertes ≥ 5:1).
- Écran d'accueil par défaut : le **tableau de bord** (`#/home`). Les anciens liens (`#/result`, etc.) fonctionnent toujours.

### Système de design (`app.css`) et composants (`core.js`, bloc `// --- chantier admin-ux ---`)
Toutes les classes historiques sont conservées et restylées (`.card`, `.pill`, `.row`, `.stack`, `.grid-2`, `.table-wrap`, `.page-head`, `button.primary`, `.tabs`, `.issues`, `.ok-box`, `.trial-*`…) : **les écrans des autres chantiers ont le nouveau style sans aucune modification**. Nouveaux composants, tous construits par le DOM (aucun `innerHTML`) :

| Fonction | Rôle |
|---|---|
| `confirmDialog({ title, message, details, confirmLabel, danger })` → `Promise<boolean>` | **remplace `window.confirm`** ; `danger: true` met le focus sur « Annuler » |
| `alertDialog({ title, message, details })`, `promptDialog({ title, label, value, validate })` → texte ou `null` | message important ; saisie (renommer…) avec erreur affichée |
| `sidePanel({ title, description, body, footer, onClose })` → `{ element, body, close }` | panneau latéral (fiche d'une personne, d'un poste…) |
| `notify(message, { kind })` ; `toast(message, isError)` inchangé | notifications empilées, fermables, pause au survol |
| `dataTable({ columns, rows, onRowClick, searchPlaceholder, toolbar, initialSort })` → élément avec `.setRows(rows)` | tableau avec **tri** (`aria-sort`), **recherche sans accents**, compteur, état vide |
| `pageHeader`, `card`, `stat`, `badge(text, kind)`, `button`, `linkButton`, `icon(name)`, `field({ label, control, help, optional })`, `switchInput(...)`, `emptyState`, `loading` | briques de mise en page et de formulaire |
| `relativeTime`, `frDateTime`, `partsText` | dates en français |
| `publishNow()` | publication (confirmation, erreurs, historique) depuis n'importe quel écran |
| `registerViewMeta(nom, { section, label, detail })` | libellé d'un nouvel écran dans le fil d'Ariane |
| `setLeaveGuard(fn)` | « Quitter sans enregistrer ? » quand un écran a des modifications non enregistrées |
| `registerSettingsSection({ id, title, description, order, icon, standalone, render })` | ajouter une section à l'écran Paramètres sans modifier `view-settings.js` |

Les icônes sont des dessins originaux (traits simples) dans `index.html` (`<symbol id="i-…">`), sans bibliothèque. Police : celle du système (Segoe UI sous Windows), rien n'est chargé depuis Internet.

### Tableau de bord (`view-home.js/css`)
Carte de publication (état + bouton Publier), quatre chiffres clés cliquables (personnes, modèles, règles actives, postes à jour), **alertes** (erreurs empêchant de publier, points d'attention, collaborateurs sans signature, postes en erreur / non vus depuis 24 h / sans Outlook classique / pas encore à jour), **signatures temporaires** en cours et à venir (« Dans 3 jours », période, pour qui, quel modèle), état des postes (barre « à jour », 4 derniers postes), actions rapides, liste **« Premiers pas »** en 6 étapes cochées automatiquement (organisation renseignée, annuaire / modèles / règles différents des données d'exemple, première publication, un poste installé) — masquable.

### Paramètres (`view-settings.js/css`, `ServerApp.Settings.cs`, `WorkspaceStore.Settings.cs`)
- **Organisation** : nom (affiché dans la console, pas dans les signatures).
- **Informations par défaut** : société, téléphone (standard), site web, adresse, code postal, ville, pays, bureau — utilisés dans les signatures **quand la fiche d'une personne ne contient pas l'information** ; l'annuaire n'est pas modifié ; les comptes techniques ne sont pas complétés.
- **Date et heure** : fuseau horaire (liste de 21 fuseaux francophones et voisins, ou celui de l'ordinateur) ; il décide du jour de début et de fin des signatures temporaires.
- **Publication** : demander une confirmation avant de publier ; rappeler les modifications non publiées.
- **Administrateurs** : emplacement réservé, remplacé par le chantier A (voir plus bas).
- **À propos** : identifiant d'installation, clé de publication, dossier des données.
- Barre « Modifications non enregistrées » + Enregistrer / Annuler ; garde à la sortie de l'écran et à la fermeture de l'onglet.
- API : `GET /api/settings`, `PUT /api/settings` (validation stricte : longueurs bornées, aucun caractère de contrôle, champs et fuseaux connus uniquement, site web sans espace ni guillemet ni chevron).

### `/api/status` (ajouts compatibles)
`hasUnpublishedChanges` (`true` / `false` / `null` si inconnu), `unpublishedParts` (`templates`, `rules`, `directory`, `settings`), `lastPublishedAtUtc`, `stillDemo` (parties identiques aux données d'exemple), `organizationName`, `confirmBeforePublish`, `remindUnpublished`. Les champs existants sont inchangés.

## Décisions et pourquoi
- **Empreinte de configuration** pour « modifications non publiées » : à chaque publication, on retient une empreinte SHA-256 de `templates.json`, `rules.json`, `directory.json` et des réglages qui changent les signatures (informations par défaut, fuseau) dans `published-fingerprint.json`. Simple, rapide (pas de compilation à chaque appel) et précis par partie (« vous avez modifié les règles »). Les réglages sans effet sur les signatures (nom, options) ne déclenchent pas l'alerte ; les associations de comptes et le mode strict des postes non plus (ils s'appliquent sans publier). Publication faite avant cette fonction : état « inconnu » (pastille neutre) jusqu'à la prochaine publication.
- **Ajouts minimaux dans des fichiers partagés** : `WorkspaceStore.cs` — `BuildInput` applique les paramètres (informations par défaut, fuseau, « aujourd'hui » dans ce fuseau ; sans paramètre, comportement identique à avant) et `PublishAsync` appelle `RecordPublishedFingerprint(version)` (1 ligne) ; `ServerApp.cs` — `/api/status` et `MapSettingsApi`.
- **Je n'ai pas modifié les écrans des autres chantiers** (`view-templates/rules/directory/agents/publications/result/simulator`) pour éviter les conflits de fusion : ils sont restylés par les classes communes. Les deux `window.confirm` restants (suppression d'un modèle, import de l'annuaire) sont à remplacer par `confirmDialog` par les chantiers C et D (une ligne chacun, `await confirmDialog({ …, danger: true })`).
- `console-smoke.cjs` modifié **au minimum** (3 lignes) : l'accueil est maintenant le tableau de bord (`#/result` explicite) et le bouton Publier demande confirmation.
- `<dialog>` natif pour les fenêtres : focus piégé, Échap et retour du focus gérés par le navigateur (Edge/Chrome récents).

## Faits à confirmer 🟡
- 🟡 Fuseaux IANA (« Europe/Paris ») sous Windows : .NET 6+ les reconnaît sous Windows quand ICU est présent (Windows 10 1903 et plus, d'après la documentation .NET « Globalization and ICU »). Si un fuseau n'est pas reconnu, la console utilise celui de l'ordinateur (`TryFindSystemTimeZoneById`, pas d'erreur). À vérifier sur le PC du commanditaire.
- 🟡 Les champs de date (`<input type="date">`) affichent le format de la langue du navigateur (jj/mm/aaaa sur un Windows français ; mm/dd/yyyy dans les captures prises avec un Chromium anglais).

## Limites restantes
- Seuil « poste non vu » fixé à 24 h dans le tableau de bord (`STALE_HOURS`) : le chantier B le rendra réglable ; il suffira de lire son réglage.
- Le tableau de bord lit `/api/agents` tel qu'aujourd'hui ; s'il est enrichi par B (version d'agent, contrôle à l'envoi), les alertes pourront en tenir compte.
- Retour arrière (chantier E) : si E republie une ancienne version, il doit appeler `RecordPublishedFingerprint` avec l'empreinte de la configuration restaurée (ou laisser l'état « non publié », ce qui reste juste si la configuration actuelle diffère).
- Pas de thème sombre (non demandé ; les aperçus de signature sont sur fond blanc).

## Pour les autres chantiers (fusion)
- **A** : remplacer l'emplacement « Administrateurs » par `registerSettingsSection({ id: 'admins', order: 50, title: 'Administrateurs', standalone: true, render: async (box) => { … } })` (un emplacement réservé ne remplace jamais une vraie section, quel que soit l'ordre de chargement). Pastille du mode : si `/api/status` renvoie `mode` (« Console partagée »), elle s'affiche à la place de « Mode poste ». `api()` n'a reçu qu'une ligne (rafraîchissement de l'état après une modification).
- **B, C, D, E** : utiliser `dataTable`, `sidePanel`, `confirmDialog`, `promptDialog`, `badge`, `pageHeader` ; styles propres dans `view-<écran>.css`.

## Menaces (`T-xx`, à reporter dans THREAT_MODEL.md)
- **T-F1 — Injection par les informations par défaut** dans les signatures : valeurs passées par le même moteur de rendu (échappement) que les champs de l'annuaire ; validation serveur (longueur ≤ 200, aucun caractère de contrôle ; site web sans espace, guillemet ni chevron). Testé.
- **T-F2 — Modification des paramètres par un site tiers** (CSRF) : `PUT /api/settings` passe par la même protection (en-tête `X-SigMgr-Csrf`, origine locale) ; testé (403 sans en-tête).
- **T-F3 — Décalage volontaire du fuseau** pour avancer ou retarder une signature temporaire : réservé à l'administrateur, liste fermée de fuseaux, visible dans « Modifications non publiées ».
- **T-F4 — Stockage du navigateur** : seul un drapeau « premiers pas masqués » est conservé (`localStorage`, aucune donnée personnelle ; tout accès est protégé et facultatif).
- Aucune nouvelle dépendance ; CSP inchangée (le test navigateur importe `core.js` dynamiquement, autorisé par `script-src 'self'`).

## Tests (tous verts en local)
- `dotnet restore --locked-mode` : OK, aucun `packages.lock.json` modifié. `dotnet build -c Release -warnaserror` : 0 avertissement.
- Tests unitaires : Gateway 118, Publishing 11, Rendering 60, Rules 24, **Server 54 (dont 9 nouveaux** : `SettingsApiTests` — valeurs par défaut, enregistrement, 6 cas de refus, anti-CSRF, informations par défaut dans les signatures sans toucher l'annuaire, indicateur « non publié » par partie), Signature.Core 56.
- Navigateur (`tools/console-e2e.sh`) : `console-smoke` OK, **nouveau `admin-ux.cjs`** OK — tableau de bord, fil d'Ariane et titre, paramètres (libellés de tous les champs, garde « quitter sans enregistrer », enregistrement, effet sur la signature), confirmation de publication (annuler / publier), bandeau après modification, composants (`dataTable` tri et recherche, `promptDialog`, `confirmDialog` danger, `sidePanel`, `notify`), option de confirmation désactivée, « premiers pas » 3/6, téléphone (menu, Échap, navigation, pas de défilement horizontal), aucune erreur dans la console du navigateur.

### Captures (produites par `admin-ux.cjs` dans le dossier des captures)
- `admin-tableau-de-bord.png` : accueil neuf — carte orange « Rien n'est encore publié », 4 chiffres clés, alertes « tout fonctionne », signatures temporaires vides, premiers pas 0/6, postes « Essayer dans mon Outlook ».
- `admin-parametres.png` : sommaire à gauche, sections en cartes, champs « (facultatif) » avec exemples, interrupteurs, barre « Modifications non enregistrées ».
- `admin-confirmation-publication.png` : fenêtre « Publier la version 1 ? » sur fond assombri.
- `admin-modifications-non-publiees.png` : pastille orange dans l'en-tête, carte « Modifications non publiées — vous avez modifié les règles », premiers pas 3/6.
- `admin-telephone-accueil.png`, `admin-telephone-menu.png`, `admin-telephone-parametres.png` : affichage sur téléphone (390 px), menu ouvert par-dessus.
- Vérifié aussi à l'œil : éditeur de modèles, règles, qui reçoit quoi, postes, publications, passerelle — mêmes fonctions, nouveau style, pas de débordement.

## Questions ouvertes (pour le commanditaire, via l'orchestrateur)
1. Souhaitez-vous que le nom de l'organisation apparaisse aussi quelque part dans les signatures (il ne l'est pas : on utilise le champ « Société ») ?
2. Le fuseau par défaut doit-il être « France métropolitaine » plutôt que celui de l'ordinateur ?
3. Faut-il garder « Tester la passerelle » dans le menu pendant le lot 1 (il est en entrée secondaire) ?

## Paragraphe pour le CHANGELOG
**Administration repensée.** La console s'ouvre sur un **tableau de bord** (état de publication, chiffres clés, alertes, signatures temporaires à venir, état des postes, actions rapides, « premiers pas »). Nouveau **menu latéral par sections**, fil d'Ariane, **indicateur « modifications non publiées »** dans l'en-tête et bandeau de rappel, **confirmation avant publication** avec le résumé des changements. Nouvel écran **Paramètres** : nom de l'organisation, **informations par défaut** des signatures (société, standard, site web, adresse…), fuseau horaire, options de publication. Système de design commun (fenêtres de confirmation, panneau latéral, notifications, tableaux triables avec recherche, états vides), accessible au clavier, contrastes AA, affichage adapté au téléphone. API : `/api/settings`, champs ajoutés à `/api/status`.

## Texte pour le guide du commanditaire
> **Se repérer dans la console**
>
> À l'ouverture, vous arrivez sur le **tableau de bord**. En haut, une carte vous dit si tout est publié. Dessous : le nombre de personnes, de modèles, de règles et de postes à jour, puis les **alertes** (ce qui demande votre attention) et la liste **« Premiers pas »**, qui se coche toute seule au fur et à mesure.
>
> Le **menu à gauche** regroupe les écrans : *Signatures* (Modèles, Règles, Qui reçoit quoi), *Personnes* (Annuaire), *Diffusion* (Postes, Publications) et *Administration* (Paramètres). Sur un petit écran, le menu s'ouvre avec le bouton ☰ en haut à gauche.
>
> **Publier** : tant que vous modifiez des modèles, des règles ou l'annuaire, rien ne change dans Outlook. En haut à droite, la pastille passe à l'orange (« Modifications non publiées ») et un bandeau jaune vous le rappelle. Cliquez sur **Publier** : une fenêtre résume ce qui a changé ; confirmez avec « Publier ». Les PC reçoivent la nouvelle version en moins d'une minute, et la pastille redevient verte (« Tout est publié »).
>
> **Paramètres** : indiquez le nom de votre organisation, puis les **informations par défaut** (société, numéro du standard, site web, adresse). Elles complètent automatiquement la signature des personnes dont la fiche est incomplète — par exemple, quelqu'un sans téléphone affichera le standard. Cliquez sur **Enregistrer**, puis sur **Publier** pour que les postes en profitent.
