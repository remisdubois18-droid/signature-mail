# Lot 1 — offre « PC uniquement » : chantiers parallèles

Décision du commanditaire (19/11/2026) : livrer en deux lots. **Lot 1** = Outlook classique sous Windows, **sans passerelle** : agent + gestion des postes + espace signatures + annuaire (saisie console / Excel **et Active Directory**). **Lot 2** = passerelle (déjà très avancée, **ne pas y toucher** pendant le lot 1, sauf correction indispensable signalée).

Le lot 1 est découpé en **six chantiers menés en parallèle**, chacun dans sa propre conversation et sur sa propre branche. Une conversation « orchestratrice » (branche `claude/funny-dijkstra-gda1ga`) fusionne les chantiers, harmonise, écrit le guide client (étape L1.5), produit le paquet Windows et le transmet au commanditaire.

## À lire avant de commencer

`README.md`, `STATUS.md`, `ROADMAP.md` (encadré « Lot 1 »), `docs/GUIDE_DEMO_WINDOWS.md` (ce que voit le commanditaire), `docs/adr/` (surtout ADR-010, 014, 015, 016), `THREAT_MODEL.md`, `CLEANROOM_REGISTER.md`, `THIRD_PARTY_COMPONENTS.md`, `docs/cleanroom/CLEANROOM_SPEC_agent-outlook-classique.md`.

Le commanditaire n'est **pas technicien** : il parle français, teste seulement sur son PC Windows (Outlook 2019, menu « Fichier ») et n'a ni laboratoire ni serveur. Tout ce qu'il voit doit être en **français simple**, sans jargon. Ne lui posez pas de questions : notez les questions ouvertes dans votre rapport (voir plus bas).

## Règles communes (obligatoires)

1. **Langue** : interface, messages, documentation, commentaires et messages de commit en français.
2. **Clean-room et licences** : aucun code repris d'outils de signature existants ; Set-OutlookSignatures (EUPL + DLL propriétaire) **interdit**. Éviter les nouvelles dépendances ; toute dépendance ajoutée : licence vérifiée à la source (fichier LICENSE de la version exacte), entrée dans `docs/legal/third-party-registry.yaml` et `THIRD_PARTY_COMPONENTS.md`, versions centralisées (`Directory.Packages.props`). **N'inventez aucune API** : tout fait sur Windows, Outlook, LDAP/Active Directory vient d'une documentation publique ; un fait non vérifié est marqué 🟡 dans votre rapport.
3. **Sécurité** : aucun secret en clair (DPAPI sous Windows, fichier aux droits restreints ailleurs) ; CSP stricte (pas de script en ligne, pas de bloc `<style>` dans les aperçus), aucune donnée insérée par `innerHTML` ; en-tête anti-CSRF pour toute modification ; validation stricte des entrées côté serveur. Toute nouvelle surface d'attaque : nouvelles menaces `T-xx` dans votre rapport (l'orchestrateur les reporte dans `THREAT_MODEL.md`).
4. **Le « mode poste » doit continuer de marcher** : double-clic sur `SignatureManager.exe` sur un PC, sans identifiant, données de démonstration, parcours « Postes (Outlook) → Installer dans mon Outlook », agent en double-clic ou installé. C'est ce que teste le commanditaire.
5. **Tests, en local avant chaque envoi** (la CI GitHub ne tourne pas pour l'instant — facturation du compte) :
   - `dotnet restore SignatureManager.slnx --locked-mode` (ne modifiez les `packages.lock.json` que pour une dépendance voulue ; jamais de pollution « ILLink » due à une publication) ;
   - `dotnet build SignatureManager.slnx -c Release -warnaserror` ;
   - `dotnet test --project tests/<Projet>` pour chaque projet de tests ;
   - `tools/console-e2e.sh <dossier-captures>` : chaque `tests/e2e/*.cjs` tourne contre une console neuve. **Ajoutez votre propre fichier** `tests/e2e/<chantier>.cjs` (même usage : `node fichier.cjs <url> <dossier-captures>`) ; ne modifiez `console-smoke.cjs` que si votre changement le casse, au minimum.
   - Un changement de l'agent Windows se vérifie par compilation (`dotnet build src/agent/SigMgr.Agent -c Release -warnaserror`) et par la logique testée dans `tests/SigMgr.Server.Tests` (Outlook simulé) ; le test Windows de la CI (`.github/workflows/ci.yml`, job « smoke-windows ») est à tenir à jour.
6. **Fichiers** : chaque chantier a ses fichiers (tableau ci-dessous). Fichiers partagés : modifications **minimales et additives** ; dans `core.js`, ajoutez vos fonctions à la fin dans un bloc commenté `// --- chantier <nom> ---`. Le code serveur d'un domaine va dans `ServerApp.<Domaine>.cs` et `WorkspaceStore.<Domaine>.cs` (classes partielles) ; évitez `Models.cs` et `WorkspaceStore.cs` (ajouts minimaux s'il le faut). Les styles d'un écran vont dans `view-<écran>.css` ; `app.css` (système de design) appartient au chantier F.
7. **Ne modifiez pas** `CHANGELOG.md`, `STATUS.md`, `ROADMAP.md`, `TODO.md`, `THREAT_MODEL.md` (l'orchestrateur consolide). Écrivez à la place votre rapport **`docs/chantiers/<chantier>.md`** : ce qui est fait, décisions et pourquoi, faits 🟡 à confirmer, limites restantes, menaces `T-xx`, nombre de tests, un paragraphe prêt pour le CHANGELOG, et le texte à ajouter au guide du commanditaire (français simple).
8. **Git** : travaillez sur **votre** branche (`claude/lot1-<chantier>`), partie de `claude/funny-dijkstra-gda1ga` ; commits fréquents et clairs ; jamais de réécriture d'historique ni de fusion d'autres branches ; poussez régulièrement. Aucun identifiant de modèle d'IA dans le dépôt (code, commits, docs).
9. **Terminé** = périmètre fait, tests unitaires et navigateur ajoutés et verts, aucune régression, rapport écrit et poussé.

## Répartition des fichiers

| Chantier | Fichiers principaux (à vous) | Partagés (ajouts minimaux) |
|---|---|---|
| A — Console partagée et sécurité | `Security/*`, `Program.cs` (serveur), `ServerApp.cs` (Build), `ServerApp.Auth.cs`, `WorkspaceStore.Auth.cs`, `view-login.js/css`, `view-admins.js/css`, agent : `HttpAgentServer.cs`, `AgentLayout`/`AgentInstallation.cs`, `src/agent/SigMgr.Agent/Installation.cs` | `core.js` (`api()` : session), `ServerApp.Agents.cs` (protection des points d'entrée seulement) |
| B — Gestion des postes | `view-agents.js/css`, `ServerApp.Agents.cs`, `WorkspaceStore.Agents.cs`, `AgentProtocol.cs`, `AgentRunner.cs` (compte rendu) | `AgentState.cs` |
| C — Éditeur et modèles | `view-templates.js/css`, `ServerApp.Templates.cs`, `src/server/SigMgr.Rendering/*` | `WorkspaceStore.cs` (modèles) |
| D — Annuaire et Active Directory | `view-directory.js/css`, `ServerApp.Directory.cs`, `WorkspaceStore.Directory.cs`, nouveau code de synchronisation (`src/server/SigMgr.Directory/` ou `DirectoryImport/`) | `Models.cs` (`DirectoryRecord` : champs additifs) |
| E — Règles et publications | `view-rules.js/css`, `view-publications.js/css`, `view-result.js/css`, `ServerApp.Rules.cs`, `ServerApp.Publications.cs`, `src/server/SigMgr.Rules/*`, `src/server/SigMgr.Publishing/*`, `WorkspaceStore.Publications.cs` | `WorkspaceStore.cs` (publication) |
| F — Refonte de l'administration | `index.html`, `app.css`, `core.js`, `app.js`, `view-home.js/css`, `view-settings.js/css`, `ServerApp.Settings.cs`, `WorkspaceStore.Settings.cs` | `ServerApp.cs` (`/api/status`) |

## Les six chantiers

### A — Console partagée et sécurité (`console-partagee`, étape L1.2)

Aujourd'hui la console n'écoute que `127.0.0.1` sans identifiant (mode poste). Il faut un **mode serveur** pour un client : la console installée **une fois** sur un PC ou un serveur Windows toujours allumé, joignable par tous les PC du réseau.
- `SignatureManager.exe` installable comme **service Windows** (installation/désinstallation par commande, droits administrateur requis ; démarrage automatique ; données dans `%ProgramData%\SignatureManager`), port configurable, écoute réseau.
- **HTTPS** : certificat créé à l'installation (auto-signé, clé protégée DPAPI machine) ou importé ; empreinte affichée dans la console.
- **Comptes administrateur** : création du premier compte au premier lancement, page de connexion, session par cookie (`HttpOnly`, `Secure`, `SameSite=Strict`), mots de passe hachés (PBKDF2-SHA256, ≥ 600 000 itérations), verrouillage après échecs, déconnexion, changement de mot de passe, gestion des administrateurs. Le mode poste reste sans identifiant (local uniquement).
- **Agents sur le réseau** : clé d'enrôlement affichée dans la console avec la **commande d'installation prête à copier** (`SignatureManagerAgent.exe --installer --console https://… --cle … --empreinte …`) ; l'agent épingle le certificat de la console, reçoit un secret propre au poste au premier contact ; les points d'entrée des agents l'exigent (hors mode poste).
- **Sauvegarde** : automatique quotidienne (rotation), téléchargement manuel, restauration documentée.
- En-tête Host, anti-CSRF et CSP adaptés à un accès réseau. Guide d'installation de la console chez un client (dans votre rapport).

### B — Gestion des postes (`postes`, étape L1.3)

- Écran **Postes** pour un parc : tableau de tous les PC (poste, utilisateur, version d'Outlook, comptes, état de la signature, version appliquée / dernière publiée, mode strict, contrôle à l'envoi actif, version de l'agent, dernier contact), recherche, tri, filtres.
- **Alertes** : poste non vu depuis N heures (réglable), version en retard, erreurs, contrôle à l'envoi indisponible ; fiche détaillée d'un poste (derniers comptes rendus) ; retirer un poste de la liste.
- Compte rendu de l'agent enrichi (version de l'agent, contrôle à l'envoi actif ou non, raison) : ajouts **compatibles** au protocole (`AgentProtocol.cs`).
- **Mode strict par groupe** (et réglage par défaut) : calculé pour chaque poste d'après les groupes des personnes de ses comptes ; envoyé dans la configuration de l'agent.
- Garder l'encadré « Essayer dans votre Outlook » (mode poste), à une place qui reste évidente.

### C — Éditeur et modèles (`editeur`, étape L1.4)

- Éditeur : **colonnes** modifiables (ajout/retrait, largeurs, blocs dans les colonnes), **affichage conditionnel** modifiable (« afficher si le champ … est rempli / vaut … »), réordonner les blocs (glisser-déposer + clavier), dupliquer un bloc, bloc **bannière** (image + lien, pour les campagnes), réseaux sociaux (liens avec libellés ; images seulement si ajoutées par l'utilisateur).
- Liste des modèles : **dupliquer, renommer**, supprimer avec contrôle d'usage, aperçu miniature, « utilisé par N règles / N personnes ».
- Aperçu : par personne, largeur ordinateur / téléphone, version texte.
- Messages de validation clairs ; aucune régression du mode expert et des images.

### D — Annuaire et Active Directory (`annuaire-ad`, étape L1.4)

- Écran **Annuaire** : recherche, **ajout / modification / suppression** d'une personne (tous les champs), groupes, type (utilisateur, boîte partagée, service), activer/désactiver, import Excel/CSV existant avec **aperçu des changements** avant validation, export.
- **Synchronisation Active Directory** (LDAP/LDAPS) : réglages (serveur, port, base, compte de lecture — mot de passe protégé), correspondance des attributs (nom affiché, fonction, service, société, téléphones, e-mail, alias, groupes y compris imbriqués, comptes désactivés), filtre (unité d'organisation, groupe), **bouton « Tester la connexion »**, synchronisation manuelle et planifiée, **aperçu avant application**, rapport (ajoutés, modifiés, désactivés), champs gérés par AD en lecture seule dans la console.
- Bibliothèque : de préférence `System.DirectoryServices.Protocols` (Microsoft, licence à vérifier) ; tests unitaires avec un annuaire simulé, et test d'intégration avec un vrai serveur LDAP (par exemple OpenLDAP en conteneur) s'il est disponible dans l'environnement, sinon documenté 🟡.

### E — Règles et publications (`regles-publications`, étape L1.4)

- Règles : **exceptions** (personnes / groupes exclus) modifiables, ordre de priorité expliqué et modifiable (glisser + clavier), activer/désactiver, dupliquer, périodes (déjà là), « **pour qui cette règle s'applique** » et « **pourquoi cette personne reçoit cette signature** ».
- Publications : historique détaillé (date, nombre d'adresses, **ce qui a changé** par rapport à la précédente : modèles, règles, personnes), **retour arrière** (republier une version précédente comme nouvelle version), répartition des postes par version (lecture de `/api/agents`).
- « Qui reçoit quoi » : recherche, filtres par modèle / règle, export.

### F — Refonte de l'administration (`admin-ux`)

Le commanditaire demande d'**améliorer beaucoup la partie administration**.
- **Coque de l'application** : menu latéral par sections (Tableau de bord ; Signatures : Modèles, Règles, Qui reçoit quoi ; Personnes : Annuaire ; Postes ; Publications ; Paramètres), en-tête avec l'état de publication (« modifications non publiées » + bouton Publier), fil d'Ariane, affichage correct sur petit écran.
- **Tableau de bord** (nouvel écran d'accueil, `view-home.js`) : chiffres clés, modifications non publiées, état des postes, alertes, signatures temporaires à venir, actions rapides, liste « premiers pas ».
- **Système de design** (`app.css` + composants dans `core.js`) : boutons, formulaires, tableaux (tri, recherche), cartes, badges, **fenêtres de confirmation** (remplacer `window.confirm`), panneaux latéraux, états vides, chargements, notifications ; accessibilité (contraste AA, clavier, libellés) ; vocabulaire français homogène. API des composants **additive** : les autres chantiers continuent de fonctionner.
- **Paramètres** (`view-settings.js`) : nom de l'organisation, informations par défaut, fuseau, options de publication ; une section « Administrateurs » sera branchée par le chantier A.
- `/api/status` : indicateur « modifications non publiées » (configuration actuelle différente de la dernière publication).
- Ne réécrivez pas le fonctionnement interne des autres écrans ; restylez-les par les classes communes. L'orchestrateur harmonisera à la fusion.

## Fusion

Ordre prévu : F (coque) → A → B → C, D, E. L'orchestrateur résout les conflits, relance tous les tests, écrit le guide client (L1.5), met à jour les documents de suivi et livre le paquet Windows.
