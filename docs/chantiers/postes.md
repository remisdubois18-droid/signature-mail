# Chantier B — Gestion des postes (étape L1.3) : rapport

Branche : `claude/lot1-postes` (partie de `claude/funny-dijkstra-gda1ga`). Date : 19/11/2026.

## 1. Ce qui est fait

### Écran « Postes (Outlook) » pour un parc de 5 à 500 PC
- **« Essayer dans votre Outlook » reste en haut de l'écran** (mode poste). Tant qu'il n'y a qu'un poste ou rien de publié, l'encadré est affiché en entier, comme avant ; dès que plusieurs postes sont connus, il reste au même endroit mais **replié** (« Essayer dans votre Outlook (ce PC) », un clic pour l'ouvrir ; il reste ouvert pendant les rafraîchissements).
- **Alertes en tête** (« À traiter (N postes) ») : une ligne par type d'alerte avec le nombre de postes ; un clic filtre le tableau sur ces postes.
- **Chiffres clés** : postes, sans alerte, avec une alerte, en mode strict, contrôle à l'envoi actif.
- **Tableau de tous les PC** : état (OK / Attention / Alerte, avec la première alerte en clair), poste — utilisateur (lien vers la fiche), comptes Outlook, version d'Outlook (« 2016 et + », détail au survol), état de la signature, version appliquée / dernière publiée (« À jour (3) », « 2 → 3 »), mode strict (oui / non et pourquoi : « groupe « Direction » »), contrôle à l'envoi (actif, en attente d'Outlook, indisponible, non demandé, inconnu), version de l'agent, dernier contact.
- **Recherche** (poste, utilisateur, adresse, personne associée ; plusieurs mots), **filtres** (avec une alerte, sans alerte, sans nouvelles, en retard, en erreur, contrôle indisponible, compte absent de l'annuaire, mode strict), **tri** sur chaque colonne (clic sur l'en-tête, `aria-sort`), alertes graves en premier par défaut. Au-delà de 200 lignes : bouton « Afficher les N postes ».
- **Export (Excel)** du tableau tel que filtré (CSV « ; », UTF-8 avec BOM, cellules neutralisées contre les formules).
- **Fiche d'un poste** (`#/agents/<identifiant>`, lien direct possible depuis le tableau de bord) : alertes, Outlook, signature, version, mode strict et sa raison, contrôle à l'envoi et sa raison, version de l'agent, dernier contact, première apparition, nombre de remises en place ; **comptes Outlook** avec le choix « Signature à utiliser » (déplacé ici depuis l'ancienne liste) ; **derniers comptes rendus** (10 au plus ; les comptes rendus identiques sont regroupés : « 12 passages depuis … ») ; **« Retirer de la liste »** avec confirmation.
- **Réglages des postes** (encadré repliable en bas) : délai d'alerte « poste sans nouvelles » (1 à 720 h, 24 h par défaut), **mode strict par défaut**, **exceptions par groupe** (groupe de l'annuaire → imposé / non imposé), explications en français simple.
- Rafraîchissement automatique toutes les 5 s sans perdre la recherche, le filtre, le tri ni une saisie en cours.
- Petit écran : pas de débordement horizontal (le tableau défile dans son cadre).

### Alertes calculées par la console (pour chaque poste)
| Type (`kind`) | Gravité | Quand |
|---|---|---|
| `Stale` | alerte | aucun contact depuis le délai réglé (24 h par défaut) |
| `SendCheck` | alerte | mode strict attendu et l'agent signale le contrôle à l'envoi **indisponible** |
| `Error` | alerte | un compte en erreur (l'agent signale désormais une installation impossible) |
| `Outdated` | attention | version appliquée < dernière publiée, **15 min** après la publication (pas d'alerte pendant la diffusion normale), poste non silencieux, Outlook et compte présents |
| `UnknownAccount` | attention | compte Outlook absent de l'annuaire et non associé (pas de signature) |
| `NoOutlook` | attention | Outlook classique introuvable |
| `NoAccount` | attention | Outlook sans compte de messagerie |

### Compte rendu de l'agent enrichi (ajouts compatibles)
- `AgentCheckIn.AgentVersion`, `AgentReport.AgentVersion`, `AgentReport.StrictMode` (mode strict appliqué), `AgentReport.SendCheck` = `{ state, detail }` avec `state` ∈ `Active`, `Waiting`, `Unavailable`, `Inactive` (`AgentSendCheckState`). Ce sont des propriétés `init` en plus des records positionnels : **une console plus ancienne les ignore, un agent plus ancien ne les envoie pas** (testé : JSON d'un ancien agent accepté, champs `null`, aucune alerte inventée).
- Version de l'agent : `AgentVersionInfo.Current` (version du produit, `0.1.0`, sans l'empreinte de compilation).
- `AgentRunner.SendCheckProbe` (`Func<bool, AgentSendCheck>`) : l'hôte Windows y branche le contrôle à l'envoi ; appelé à chaque cycle **avant** le compte rendu, il active / retire le contrôle et rend son état. `OutlookSendGuard.Status` traduit chaque situation (Outlook fermé → « en attente », refus COM / événement introuvable / Outlook non enregistré → « indisponible »). Sans mode strict ou sans signature officielle en place : « non demandé » avec la raison.
- Une **erreur d'installation** (dossier des signatures inaccessible…) n'arrête plus seulement le cycle : chaque compte est signalé `Error` avec la raison, la console lève l'alerte, nouvel essai au passage suivant.

### Mode strict par groupe
- Réglages : `hideOtherSignatures` (défaut) + `groups: [{ group, strict }]` + `staleHours`.
- Calcul pour chaque poste d'après les **personnes de ses comptes** (adresse du compte ou personne associée, alias compris) et leurs groupes : un groupe **imposé** l'emporte ; sinon un groupe **non imposé** ; sinon le réglage par défaut. En cas de conflit sur un même poste, **le plus sûr gagne** (imposé). Le résultat est envoyé à l'agent dans `AgentConfiguration.HideOtherSignatures` (champ existant : aucun changement côté agent).
- `PUT /api/agents/settings` ne modifie que les champs fournis (la case « Mode strict » de l'essai continue d'envoyer `{ hideOtherSignatures }` seul sans effacer les groupes).

### API (console)
- `GET /api/agents` : `latestVersion`, `latestPublishedAtUtc`, `serverTimeUtc`, `agents[]` (enregistrement + `strictExpected`, `strictReason`, `persons`, `alerts`, `health` ; **sans historique** pour rester léger), `mappings`, `settings`, `summary` (`total`, `ok`, `withAlerts`, `errors`, `strict`, `sendCheckActive`, `byKind`). Champs existants inchangés (essai, test Windows, chantier E).
- `GET /api/agents/{id}` : fiche avec `history`. `DELETE /api/agents/{id}` : retrait (anti-CSRF). Identifiant validé (32 caractères hexadécimaux), sinon 404.
- `PUT /api/agents/settings` : validation stricte (délai 1–720, 200 groupes au plus, nom non vide ≤ 200 caractères, pas de doublon) → 400 avec message en français.

### Tenue pour un parc
- Postes gardés **en mémoire** (liste remplacée à chaque modification, jamais modifiée en place : lecture sans verrou) ; un changement réel est écrit tout de suite ; un simple « dernier contact » au plus **une fois par minute** (500 postes × 2 requêtes / min sans réécrire le fichier à chaque fois).
- Mesure locale, 500 postes simulés : 1 000 requêtes d'agents en 4,2 s (séquentielles, chacune avec écriture) ; `GET /api/agents` 37 ms (360 Ko) ; affichage de l'écran 0,2 s ; recherche 33 ms.

## 2. Décisions et pourquoi
- **Alertes calculées côté serveur** (pas dans le navigateur) : une seule définition, réutilisable par le tableau de bord (chantier F) et les publications (chantier E) via `GET /api/agents` (`summary`, `alerts`, `health`).
- **Délai de grâce de 15 min** avant « version en retard » : juste après une publication, tous les postes seraient sinon signalés pendant la minute de diffusion.
- **« Imposé l'emporte »** en cas de conflit de groupes : le mode strict est la protection ; un poste partagé par une personne de la direction reste protégé.
- **Retrait d'un poste = retrait de la liste seulement** : la console ne pilote pas la désinstallation à distance (pas de nouvelle commande vers les PC, pas de surface d'attaque). Un poste retiré qui contacte de nouveau la console réapparaît ; c'est expliqué dans la confirmation.
- **Historique regroupé** (10 lignes) : un agent rend compte chaque minute ; on garde les changements, pas 1 440 lignes identiques par jour.
- **Essai replié plutôt que déplacé** pour un parc : il reste à la même place (en haut) ; en mode poste réel (un PC), il est toujours affiché en entier.
- `window.confirm` pour le retrait, en attendant la fenêtre de confirmation commune du chantier F (à remplacer à la fusion).

## 3. Faits à confirmer 🟡
- 🟡 Version de registre d'Outlook : « 16.0 » est partagée par Office 2016, 2019, 2021, 2024 et Microsoft 365 (d'où « 2016 et + ») ; « 15.0 » = 2013, « 14.0 » = 2010, « 12.0 » = 2007. Correspondance largement documentée par Microsoft (chemins `HKCU\Software\Microsoft\Office\<version>`), non revérifiée ici sur une page précise.
- 🟡 États du contrôle à l'envoi sur un vrai Outlook 2019 (actif / en attente / indisponible) : la logique de `OutlookSendGuard` n'a pas changé, seul son état est transmis ; compilé ici, **non exécuté sur Windows** dans ce chantier (le test Windows de la CI a été complété mais la CI ne tourne pas).
- 🟡 Groupes imbriqués : le mode strict par groupe lit les groupes de la fiche (`DirectoryRecord.Groups`). Si le chantier D (Active Directory) y range les groupes imbriqués aplatis, ils sont pris en compte ; sinon seuls les groupes directs comptent.

## 4. Questions ouvertes (pour le commanditaire, plus tard)
- Délai d'alerte par défaut : 24 h convient-il, ou préférez-vous 72 h (pas d'alerte le lundi pour les PC éteints le week-end) ?
- Faut-il un envoi d'alerte (e-mail) au service informatique, ou l'écran suffit-il pour le lot 1 ?
- Retrait automatique des postes non vus depuis longtemps (par exemple 90 jours) : souhaité ?

## 5. Limites restantes
- Pas de désinstallation de l'agent à distance (choix volontaire, voir § 2) ; pas d'envoi d'alerte par e-mail.
- Pas d'historique au-delà des 10 derniers comptes rendus différents ; pas d'audit de qui a modifié les réglages (arrivera avec les comptes administrateur du chantier A).
- Un simple « dernier contact » peut être perdu (≤ 1 min) si la console s'arrête brutalement ; les changements d'état, eux, sont écrits tout de suite.
- `GET /api/agents` renvoie tout le parc (≈ 360 Ko pour 500 postes) toutes les 5 s quand l'écran est ouvert : acceptable sur un réseau local ; pagination côté serveur à envisager au-delà de 2 000 postes.
- Détection du mode poste pour l'encadré d'essai : il est toujours affiché (replié pour un parc). Si le chantier A expose le mode dans `/api/status`, l'orchestrateur peut le masquer en mode serveur.

## 6. Menaces (à reporter dans `THREAT_MODEL.md`, numéros à attribuer à partir de T-44)
- **T-B1 — Faux comptes rendus d'agent** : n'importe quel programme pouvant joindre la console peut se présenter comme un poste (ou usurper un identifiant connu) et faire croire que tout va bien (« contrôle à l'envoi actif »), masquer une alerte ou en créer. *Atténuation* : mode poste limité à 127.0.0.1 ; en mode serveur, secret propre à chaque poste exigé sur `/api/agent/*` (**chantier A**) ; l'état affiché n'est qu'indicatif, la signature elle-même reste protégée par les paquets signés. *Risque résiduel* : un poste légitime compromis peut mentir sur son propre état.
- **T-B2 — Saturation du parc** : présentations en masse avec des identifiants aléatoires jusqu'à la limite de 5 000 postes ⇒ nouveaux postes légitimes refusés ; écritures disque répétées. *Atténuation* : limite de postes, 50 comptes, champs coupés (320 / 40 caractères), historique borné (10), « dernier contact » écrit au plus une fois par minute ; secret par poste (A). *Résiduel* : à compléter par une limitation de débit en mode serveur.
- **T-B3 — Injection de formule dans l'export Excel** : un nom de poste ou d'utilisateur fourni par l'agent commençant par `=`, `+`, `-`, `@` serait exécuté par le tableur. *Atténuation* : apostrophe ajoutée devant ces cellules, guillemets échappés (testé avec un poste « =CMD-PC »).
- **T-B4 — Contenu fourni par l'agent affiché dans la console** (nom de poste, comptes, messages, raison du contrôle) : *atténuation* : affichage par `textContent` uniquement (aucun `innerHTML`), états normalisés (statut inconnu → « Erreur », état de contrôle hors liste ignoré), longueurs bornées.
- **T-B5 — Mode strict désactivé par un changement d'annuaire** : une personne déplacée dans un groupe « non imposé » (saisie ou synchronisation AD) perd le mode strict sans action visible. *Atténuation* : « imposé » l'emporte en cas de conflit ; la raison est affichée pour chaque poste (« groupe « … » ») ; *résiduel* : pas d'audit des réglages avant le chantier A.
- **T-B6 — Inventaire du parc exposé** : `/api/agents` révèle noms de PC, identifiants Windows et adresses. *Atténuation* : mode poste local ; en mode serveur, réservé aux administrateurs connectés (chantier A, protection des points d'entrée) ; retrait d'un poste protégé par l'en-tête anti-CSRF (testé).

## 7. Tests
- `tests/SigMgr.Server.Tests` : **53** tests (45 → 53), dont le nouveau fichier `AgentFleetTests.cs` (8 tests, vrai serveur + vrai `AgentRunner`, Outlook simulé) : compte rendu enrichi (version, mode strict, contrôle à l'envoi actif / indisponible / inconnu), mode strict par groupe (imposé, exception, compte associé, conflit, réglages partiels), réglages invalides (5 cas + anti-CSRF), alertes (non vu 25 h / délai réglé à 72 h, version en retard après le délai de grâce, compte inconnu, Outlook absent, résumé), fiche + historique regroupé et borné + retrait (404, anti-CSRF, retour au contact suivant), erreur d'installation signalée puis résolue, agent ancien et valeurs hors liste, écriture immédiate des changements.
- Autres projets inchangés et verts : Gateway 118, Publishing 11, Rendering 60, Rules 24, Signature.Core 56. **Total : 322 tests, 0 échec.**
- Navigateur : nouveau `tests/e2e/postes.cjs` (essai visible sans poste, 5 postes simulés, réglages et mode strict du groupe « Direction » reçus par l'agent, alertes en tête, essai au-dessus du parc, filtre depuis une alerte, recherche, tri, export neutralisé, fiche + historique + association, agent ancien, retrait avec confirmation, poste introuvable, petit écran sans débordement, 0 erreur JavaScript) ; `console-smoke.cjs` inchangé et vert.
- `dotnet restore --locked-mode` sans modification des `packages.lock.json`, `dotnet build -c Release -warnaserror` : 0 avertissement (agent Windows compris).
- CI Windows (`smoke-windows`) : vérification ajoutée (version de l'agent remontée, contrôle à l'envoi « non demandé », poste sans alerte, fiche avec historique) — **non exécutée** (CI arrêtée).

## 8. Fichiers modifiés (pour la fusion)
- À moi : `view-agents.js`, `view-agents.css`, `ServerApp.Agents.cs` (bloc des routes `/agent/*` inchangé ; routes `/agents*` remplacées / ajoutées), `WorkspaceStore.Agents.cs`, `AgentProtocol.cs`, `AgentRunner.cs`.
- Hors tableau, changements minimaux : `src/agent/SigMgr.Agent/OutlookSendGuard.cs` (propriété `Status`), `src/agent/SigMgr.Agent/Program.cs` (7 lignes : `SendCheckProbe` branché sur le contrôle à l'envoi, aussi quand l'agent est recréé), `.github/workflows/ci.yml` (4 lignes du test Windows).
- Nouveaux : `tests/SigMgr.Server.Tests/AgentFleetTests.cs`, `tests/e2e/postes.cjs`, ce rapport.
- Non touchés : `AgentState.cs`, `HttpAgentServer.cs`, `core.js`, `app.css`, `Models.cs`, `WorkspaceStore.cs`.
- Pour F : `GET /api/agents` → `summary` (chiffres et `byKind`) et `agents[].alerts` pour le tableau de bord ; fiche directe `#/agents/<id>` ; remplacer `window.confirm` du retrait par la fenêtre commune ; la classe `.pill.error` est définie dans `view-agents.css` (à remonter dans `app.css` si utile ailleurs).
- Pour A : protéger aussi `GET/DELETE /api/agents/{id}` et `PUT /api/agents/settings` (session administrateur) ; ne rien changer aux nouveaux champs du protocole (propriétés `init`, compatibles dans les deux sens).

## 9. Paragraphe pour le CHANGELOG

### Ajouté (2026-11-19) — lot 1, étape 3 : gestion des postes
- Console, écran **Postes (Outlook)** pour un parc : **alertes en tête** (poste sans nouvelles depuis N heures — réglable, version en retard, erreur, compte absent de l'annuaire, Outlook absent, contrôle à l'envoi indisponible), chiffres clés, **tableau de tous les PC** (utilisateur, comptes, version d'Outlook, état de la signature, version appliquée / publiée, mode strict et sa raison, contrôle à l'envoi, version de l'agent, dernier contact) avec **recherche, filtres, tri** et **export Excel** ; **fiche d'un poste** (comptes et associations, derniers comptes rendus) ; **retirer un poste** de la liste. L'encadré « Essayer dans votre Outlook » reste en haut (replié quand plusieurs postes sont connus).
- **Mode strict par groupe** : réglage par défaut et exceptions par groupe de l'annuaire (imposé / non imposé ; « imposé » l'emporte), calculé pour chaque poste d'après les personnes de ses comptes et envoyé à l'agent.
- Agent : compte rendu enrichi (version de l'agent, mode strict appliqué, état du contrôle à l'envoi et sa raison) — ajouts compatibles avec les anciennes versions ; une erreur d'installation est signalée à la console.
- Console : postes gardés en mémoire, « dernier contact » écrit au plus une fois par minute (parc de 500 postes) (T-B1 à T-B6).

## 10. Texte pour le guide du commanditaire (français simple)

**Suivre les PC équipés (écran « Postes (Outlook) »)**

Chaque PC où l'agent est installé apparaît dans l'écran **Postes (Outlook)**. Il donne de ses nouvelles à la console environ une fois par minute.

- **En haut, « À traiter »** : la liste de ce qui demande votre attention, par exemple « 2 postes sans nouvelles depuis plus de 24 h » ou « 1 poste avec un compte absent de l'annuaire ». Cliquez sur une ligne : le tableau n'affiche plus que les postes concernés. Si tout va bien, un bandeau vert l'indique.
- **Le tableau** montre tous les PC. Tapez un nom de PC, d'utilisateur ou une adresse dans la zone de recherche ; cliquez sur un titre de colonne pour trier. Le bouton **Exporter (Excel)** enregistre le tableau dans un fichier que vous pouvez ouvrir avec Excel.
- **Cliquez sur le nom d'un PC** pour ouvrir sa fiche : ses comptes Outlook (vous pouvez y choisir la signature à utiliser pour un compte qui n'est pas dans l'annuaire), ses derniers comptes rendus, et le bouton **Retirer de la liste** (PC remplacé ou rendu ; rien n'est modifié sur le PC).
- **Réglages des postes** (en bas de l'écran) :
  - le délai après lequel un PC silencieux est signalé (24 h par défaut ; 72 h évite les alertes du lundi pour les PC éteints le week-end) ;
  - le **mode strict** pour tous les postes, et des **exceptions par groupe** : par exemple « Direction : mode strict imposé ». Le mode strict d'un PC suit les groupes des personnes de ses comptes Outlook. Cliquez sur **Enregistrer les réglages** : chaque PC les reçoit en moins d'une minute.

Que faire quand une alerte apparaît ?
- *Sans nouvelles* : le PC est peut-être éteint ; sinon, vérifiez que l'agent est installé (« Installer l'agent ») sur ce PC.
- *Compte absent de l'annuaire* : ouvrez la fiche du PC et choisissez la personne dont la signature doit être utilisée, ou ajoutez cette personne dans l'Annuaire.
- *En retard* : le PC n'a pas encore reçu la dernière publication ; il la reçoit normalement en une minute. Si l'alerte reste, redémarrez le PC.
- *Contrôle à l'envoi indisponible* : Outlook refuse la connexion de l'agent ; vérifiez qu'Outlook n'est pas lancé « en tant qu'administrateur », puis lancez « Diagnostic agent » sur ce PC et envoyez le résultat au support.

**Sur votre propre PC (essai)** : l'encadré **« Essayer dans votre Outlook »** reste tout en haut de l'écran. Quand plusieurs PC sont connus, il est replié : cliquez sur son titre pour l'ouvrir.
