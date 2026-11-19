# Chantier A — Console partagée et sécurité (étape L1.2) : rapport

Branche : `claude/lot1-console-partagee` (partie de `claude/funny-dijkstra-gda1ga`). Date : 19/11/2026.

## 1. En bref

La console fonctionne désormais de deux façons :

| | Mode poste (inchangé) | Mode serveur (nouveau) |
|---|---|---|
| Lancement | double-clic sur `SignatureManager.exe` | service Windows installé une fois (`--installer-service`), ou `--serveur` dans une fenêtre |
| Écoute | `http://127.0.0.1:5080` (PC local seulement) | `https://<serveur>:5443` sur tout le réseau |
| Identifiant | aucun | comptes administrateur (connexion, blocage, déconnexion) |
| Données | `%LOCALAPPDATA%\SignatureManager\poste` | `%ProgramData%\SignatureManager` (droits restreints) |
| Agents | sans identifiant (même PC) | enrôlés par une clé, secret propre à chaque poste, certificat épinglé |
| Sauvegarde | — | automatique chaque jour (14 gardées), à la demande, restauration en une commande |

Le mode poste est **strictement inchangé** pour le commanditaire : même port, même absence d'identifiant, même jeton anti-CSRF `1`, aucun élément d'interface ajouté (vérifié par le parcours Chromium `tests/e2e/console-partagee.cjs`, partie 1, et par les 45 tests existants, tous verts sans modification). L'authentification des agents n'existe qu'en mode serveur : en mode poste, les points d'entrée des agents restent ouverts comme avant.

## 2. Ce qui est fait

### Serveur (`src/server/SigMgr.Server`)
- **Modes et commandes** (`Program.cs`) : `--serveur`, `--service`, `--installer-service [--port N] [--nom X]… [--certificat F.pfx [--mot-de-passe-certificat P]] [--nouveau-certificat] [--donnees D]`, `--desinstaller-service [--supprimer-donnees]`, `--importer-certificat F.pfx`, `--restaurer F.zip`, `--aide`. Sans option : mode poste comme avant.
- **Service Windows** (`Security/WindowsService.cs`) : `ServiceBase` ; installation par `sc.exe` (démarrage automatique différé, relance automatique après panne ×3), compte virtuel `NT SERVICE\SignatureManager` (moindre privilège), programme copié dans `%ProgramFiles%\SignatureManager`, données dans `%ProgramData%\SignatureManager` avec droits `icacls` (Système et Administrateurs : contrôle total ; service : modification ; héritage coupé), règle de pare-feu (`netsh advfirewall`, profils domaine et privé). Désinstallation propre (données gardées sauf `--supprimer-donnees`). Journal du service : `service.log`.
- **HTTPS** (`Security/ConsoleCertificate.cs`) : certificat auto-signé créé au premier démarrage (RSA 3072, SHA-256, 10 ans, noms : machine, FQDN, `localhost`, noms `--nom`, adresses IP de la machine ; EKU « authentification serveur ») ou certificat `.pfx` importé (vérifié : clé privée présente, non expiré). Conservé chiffré par **DPAPI portée machine** (`Security/SecretProtector.cs`). Empreinte SHA-256 affichée (format des navigateurs `AB:CD:…`), certificat public téléchargeable (`/certificat.cer`) pour le diffuser par stratégie de groupe.
- **Comptes administrateur** (`WorkspaceStore.Auth.cs`, `ServerApp.Auth.cs`, `Security/PasswordHasher.cs`, `Security/SessionManager.cs`) :
  - premier compte créé au premier lancement avec un **code d'installation** (affiché à l'installation, écrit dans `code-premier-compte.txt`, supprimé ensuite) ;
  - mots de passe : PBKDF2-HMAC-SHA256, **600 000 itérations**, sel 16 octets, comparaison en temps constant, 12 caractères minimum (pas l'identifiant, pas trop répétitif) ; identifiant inconnu = même temps de calcul ;
  - **blocage 15 minutes après 5 échecs** (même avec le bon mot de passe ensuite), déblocage par un autre administrateur ; limitation par adresse IP (20 échecs / 15 min) et au plus 4 calculs de mot de passe simultanés (protection du processeur) ;
  - session : jeton aléatoire 256 bits dans le cookie `__Host-SigMgrSession` (`HttpOnly`, `Secure`, `SameSite=Strict`, `Path=/`), seule son empreinte est gardée en mémoire, expiration après 60 min d'inactivité et 12 h au plus ;
  - **jeton anti-CSRF propre à la session** exigé dans `X-SigMgr-Csrf` pour toute modification, en plus du contrôle de l'origine ;
  - déconnexion, changement de son mot de passe (ferme ses autres sessions), ajout / suppression d'administrateurs (pas soi-même, jamais le dernier), réinitialisation du mot de passe d'un autre (ferme ses sessions) ;
  - **journal de sécurité** (`securite/journal.jsonl`) : connexions, refus, blocages, comptes, enrôlements, sauvegardes.
- **Protection réseau** (`Security/NetworkSecurity.cs`) : en-tête Host limité aux noms et adresses de la machine, aux noms déclarés et aux noms du certificat importé ; même CSP stricte que le mode poste (+ `Cross-Origin-Opener-Policy`, `Cross-Origin-Resource-Policy`) ; toute l'API exige une session sauf `/api/session`, `/api/session/login`, `/api/session/setup`, `/api/agent/enroll`.
- **Agents sur le réseau** : clé d'enrôlement (24 caractères lisibles, 120 bits, DPAPI machine, régénérable sans gêner les postes déjà enrôlés) ; `POST /api/agent/enroll` renvoie un **secret propre au poste** (256 bits), seule son empreinte SHA-256 est conservée (`securite/postes-enroles.json`) ; les points d'entrée `/api/agent/*` exigent `Authorization: Bearer <poste>.<secret>` ; un poste ne peut pas se présenter ni rendre compte au nom d'un autre (filtre sur `checkin` et `report`) ; révocation : `WorkspaceStore.RevokeAgentAsync`.
- **Sauvegardes** (`Security/Backups.cs`) : ZIP cohérent de tout l'espace de travail (pris sous le verrou du stockage), automatique au démarrage puis toutes les 24 h, rotation (14 par défaut, `BackupsKept` dans `serveur.json`), sauvegarde à la demande, téléchargement ; restauration `--restaurer` : archive vérifiée (chemins dangereux, taille, `workspace.json`), service arrêté, anciennes données **mises de côté** (`donnees-avant-restauration-…`, jamais effacées), service relancé.
- **Clé de publication** : en mode serveur, DPAPI portée machine (le service n'a pas de session utilisateur stable) ; mode poste inchangé (portée utilisateur).

### Agent (`src/agent`)
- `SignatureManagerAgent.exe --installer --console https://… --cle … --empreinte …` : enregistre l'adresse et l'empreinte, s'enrôle **tout de suite** auprès de la console (installation annulée si la clé est refusée ou si le certificat ne correspond pas ; poursuivie si la console est simplement injoignable — enrôlement automatique plus tard).
- `HttpAgentServer` : certificat accepté s'il est reconnu par Windows **ou** s'il correspond à l'empreinte ; secret du poste chiffré par DPAPI (portée utilisateur) dans `identifiants.protege` ; clé d'enrôlement oubliée dès le secret reçu ; messages clairs dans le journal de l'agent (poste refusé, certificat inattendu).
- Mode poste : aucun identifiant envoyé, comportement inchangé (y compris `--installer --console http://127.0.0.1:…` du test Windows).

### Console web
- `view-login.js/css` : écran « Créer le premier compte administrateur » (code d'installation), écran « Connexion », reconnexion si la session expire ; en-tête « Console partagée », nom de l'administrateur, « Se déconnecter », menu « Administration ».
- `view-admins.js/css` : écran **Administration** — « Installer l'agent sur les postes » (commande prête à copier, adresse modifiable, « Changer la clé »), « Administrateurs », « Mon mot de passe », « Certificat de sécurité (HTTPS) », « Sauvegardes » (+ marche à suivre pour restaurer), « Journal de sécurité ». Chaque carte est une fonction exportée (`enrollmentCard`, `adminsCard`, `myPasswordCard`, `certificateCard`, `backupsCard`, `journalCard`) pour être reprise dans l'écran Paramètres du chantier F. Confirmations sans `window.confirm` (bouton à double clic).
- `core.js` (bloc `// --- chantier console-partagee ---` + 2 lignes dans `api()`) : `session()`, jeton anti-CSRF de la session, écran de connexion sur 401 ; `loadAll()` tolère une réponse refusée (évite une erreur JavaScript quand la session expire).
- `app.js` : enregistrement de l'écran `admins`, connexion avant le premier affichage. `index.html` : 2 feuilles de style.

### Paquet Windows, CI
- `deploy/windows/Installer la console (serveur).cmd` (vérifie les droits d'administrateur, lance `--installer-service`). `tools/package-windows.sh` : licence du nouveau composant. Paquet construit ici sans pollution des fichiers de verrouillage.
- `.github/workflows/ci.yml`, job « smoke-windows » : nouvelle étape — installation du service, compte virtuel, pare-feu, HTTPS, API fermée sans connexion, premier compte, publication, clé DPAPI, **agent installé avec la commande de la console et vu par elle**, sauvegarde puis **restauration**, désinstallation complète. (Ne tourne pas tant que la CI est suspendue.)

## 3. Décisions et pourquoi

1. **`ServiceBase` (paquet `System.ServiceProcess.ServiceController` 10.0.15, MIT, Microsoft)** plutôt que `Microsoft.Extensions.Hosting.WindowsServices` (qui tire une dizaine de paquets) ou des appels Win32 écrits à la main (non testables ici). Une seule dépendance, documentée, licence lue au commit indiqué par le nuspec ; inscrite au registre.
2. **Compte virtuel `NT SERVICE\SignatureManager`** plutôt que `LocalSystem` : moindre privilège. Les secrets sont en DPAPI **machine** pour ne pas dépendre du profil de ce compte.
3. **Code d'installation pour le premier compte** : sans lui, n'importe qui sur le réseau pourrait créer le premier compte entre l'installation et la première connexion.
4. **Sessions en mémoire** : rien de rejouable sur disque ; un redémarrage du service déconnecte tout le monde (acceptable).
5. **Un seul rôle « administrateur »** : suffisant pour le lot 1 ; rôles (Communication / DSI / Lecture) à prévoir plus tard.
6. **Épinglage « ou »** : l'agent accepte un certificat reconnu par Windows **ou** l'empreinte donnée. Ainsi, un client qui importe plus tard un certificat de son autorité d'entreprise ne doit pas réinstaller tous les postes. Le contenu des signatures reste protégé indépendamment par la signature des paquets (clé épinglée au premier contact, inchangé).
7. **Pas de HSTS** : avec un certificat auto-signé non encore diffusé, HSTS empêcherait les navigateurs d'afficher le bouton « Continuer ». À réexaminer quand le certificat est diffusé ou importé.
8. **Pas de redirection HTTP → HTTPS** : un seul port, HTTPS uniquement (moins de surface).
9. **Durée du certificat auto-signé : 10 ans** : un renouvellement change l'empreinte et oblige à réinstaller les postes qui en dépendent ; on évite cette corvée (voir T-50).
10. **Adresse proposée aux postes** : si l'administrateur ouvre la console par `localhost`/`127.0.0.1`, la commande propose le nom de la machine (joignable par les PC) ; sinon l'adresse utilisée dans le navigateur. Modifiable dans l'écran.

## 4. Fichiers modifiés hors de mon périmètre (ajouts minimaux)

| Fichier | Changement |
|---|---|
| `Workspace/WorkspaceStore.cs`, `Workspace/KeyStore.cs` | paramètre facultatif `machineScopeKeys` (DPAPI machine en mode serveur) |
| `ServerApp.Agents.cs` | `.RequireSameAgent<…>(…)` sur `checkin` et `report` (2 lignes) |
| `core.js`, `app.js`, `index.html` | voir § 2 (session, écran Administration, 2 feuilles de style) |
| `tools/console-e2e.sh` | exporte `SIGMGR_SERVER_DLL` (mon parcours lance sa propre console en mode serveur) |
| `.github/workflows/ci.yml`, `tools/package-windows.sh`, `Directory.Packages.props`, registre et `THIRD_PARTY_COMPONENTS.md` | voir § 2 et § 3 |
| `packages.lock.json` (serveur, agent, cœur de l'agent, tests serveur) | dépendances voulues uniquement (ServiceController ; ProtectedData pour l'agent) |

**Pour l'orchestrateur / les autres chantiers** :
- **B (Postes)** : le bouton « retirer un poste » doit aussi appeler `WorkspaceStore.RevokeAgentAsync(agentId)` (sinon le poste retiré revient au prochain contact). La clé `agentId` des postes enrôlés est la même que celle de `agents.json`.
- **F (Administration)** : la section « Administrateurs » de Paramètres peut reprendre les fonctions exportées de `view-admins.js` ; le badge « Mode poste » de `index.html` est remplacé à l'exécution par « Console partagée » (classe `badge-server`) ; le menu « Administration » est ajouté à l'exécution par `view-login.js` (à intégrer dans le nouveau menu latéral, section Paramètres). `/api/session` indique `mode` (`poste` / `serveur`) si la coque en a besoin.
- Hors de mon écran, le menu latéral actuel déborde sur téléphone (coque, chantier F).

## 5. Faits à confirmer 🟡 (Windows réel, non testable ici)

- 🟡 Création du service avec `sc.exe create … obj= "NT SERVICE\SignatureManager"` sans mot de passe, et passage des guillemets du `binPath` via `ProcessStartInfo.ArgumentList` (règles d'analyse de ligne de commande standard). Couvert par la nouvelle étape CI, non exécutée.
- 🟡 `icacls /grant:r "NT SERVICE\SignatureManager:(OI)(CI)M"` avec `/inheritance:r` : droits propagés aux sous-dossiers existants lors d'une réinstallation.
- 🟡 Chargement du `.pfx` avec `X509KeyStorageFlags.MachineKeySet` par le compte virtuel et utilisation par Kestrel/Schannel (clé temporaire dans le magasin machine).
- 🟡 Démarrage du service dans le délai du gestionnaire de services (création du certificat RSA 3072 au premier démarrage, ~1 s ici).
- 🟡 Extraction des bibliothèques natives de l'exécutable autonome (`IncludeNativeLibrariesForSelfExtract`) dans le dossier temporaire du compte virtuel.
- 🟡 Copie de la commande dans le presse-papiers (`navigator.clipboard`) : demande un contexte sûr ; avec un certificat non reconnu, certains navigateurs peuvent la refuser → repli : la commande est sélectionnée, Ctrl+C.
- 🟡 Comportement du navigateur Edge/Chrome face au certificat auto-signé (avertissement puis « Continuer ») ; installation du `.cer` par GPO dans « Autorités de certification racines de confiance ».

## 6. Limites restantes

- **Restauration sur une autre machine** : la clé de publication et les secrets sont en DPAPI machine. Sur un nouveau serveur, la clé d'enrôlement est régénérée automatiquement, mais **la clé de publication est illisible** : la publication et le premier contact des agents échouent tant qu'on ne supprime pas `donnees\keys` (une nouvelle clé est alors créée) — et les postes, qui ont épinglé l'ancienne clé, refuseront les nouvelles publications jusqu'à réinstallation de l'agent. Solution prévue : export de la clé de publication protégé par un mot de passe choisi par l'administrateur (question Q-A3).
- Restauration **sur la même machine** : complète. Le certificat HTTPS n'est pas dans la sauvegarde (il reste dans `certificat\`).
- Pas de rôles (tous les administrateurs ont tous les droits) ; pas d'authentification Windows (Kerberos) ni OIDC — prévus en P2.2.
- Pas d'écran « retirer un poste » (chantier B) ; la révocation existe côté stockage.
- Renouvellement du certificat auto-signé (dans 10 ans) ou nouveau certificat non reconnu par Windows : réinstaller l'agent sur les postes avec la nouvelle empreinte.
- Une seule instance de console (pas de haute disponibilité) ; stockage en fichiers JSON (PostgreSQL plus tard, ADR-003).
- Le journal de sécurité est local et non chaîné (pas d'audit infalsifiable, P2.7).
- La CI ne tourne pas : l'étape Windows ajoutée n'a jamais été exécutée.

## 7. Nouvelles menaces (à reporter dans `THREAT_MODEL.md`)

| ID | Menace (STRIDE) | Mesures | Risque résiduel |
|---|---|---|---|
| T-44 | **Usurpation** : création du premier compte par un tiers du réseau avant l'administrateur | Code d'installation à usage unique (60 bits), visible seulement à l'installation et dans un dossier réservé aux administrateurs ; limitation des essais par IP ; 409 dès qu'un compte existe | Faible |
| T-45 | **Usurpation** : devinette de mot de passe administrateur | PBKDF2-SHA256 600 000 itérations ; 12 caractères min. ; blocage 15 min après 5 échecs ; 20 échecs/IP/15 min ; journal | Faible ; blocage volontaire d'un compte par un tiers possible (**déni de service ciblé**, déblocage par un autre administrateur) |
| T-46 | **Déni de service** : saturation du processeur par des essais de mot de passe | 4 calculs simultanés max., limitation par IP, réponse 503 si saturé | Moyen depuis de nombreuses IP (réseau interne) |
| T-47 | **Vol de session / CSRF** : cookie volé ou requête forgée depuis un autre site | Cookie `__Host-`, `HttpOnly`, `Secure`, `SameSite=Strict` ; jeton anti-CSRF par session ; contrôle d'origine ; CSP stricte ; expiration 60 min / 12 h ; sessions fermées au changement de mot de passe | Faible |
| T-48 | **Usurpation d'un poste** / enrôlement non autorisé (clé d'enrôlement divulguée, par ex. dans un script GPO lisible) | La clé ne donne que le droit d'enrôler un poste (lire les publications, rendre compte) ; clé régénérable ; secret par poste, seule son empreinte est stockée ; un poste ne peut parler au nom d'un autre ; révocation ; journal des enrôlements | Moyen : qui détient la clé peut lire les signatures publiées (données de l'annuaire déjà visibles dans les e-mails) et créer de faux postes dans la liste |
| T-49 | **Interception** (homme du milieu) entre l'agent et la console | HTTPS ; empreinte épinglée ou certificat reconnu par Windows ; installation refusée si l'empreinte ne correspond pas ; paquets signés (clé épinglée) : un intercepteur ne peut pas injecter de signature | Faible ; avec un certificat d'entreprise, une autorité compromise permettrait de lire le trafic (pas d'injecter) |
| T-50 | **Divulgation / falsification** : vol du certificat ou des secrets sur le serveur | DPAPI machine ; dossier restreint (Système, Administrateurs, service) ; compte virtuel sans droits | Un administrateur local du serveur peut tout lire (par nature) |
| T-51 | **Divulgation** : vol d'une sauvegarde | Fichiers ZIP dans le dossier restreint ; mots de passe hachés, secrets des postes hachés, clés en DPAPI ; téléchargement réservé aux administrateurs et journalisé | Une sauvegarde copiée ailleurs contient l'annuaire en clair (données personnelles, RGPD) : à stocker de façon protégée (consigne dans l'écran) |
| T-52 | **Falsification** : restauration d'une archive piégée (chemins `../`, archive géante) | Vérification de chaque chemin, taille totale ≤ 4 Go, ≤ 200 000 fichiers, extraction dans un dossier à part, anciennes données conservées ; commande réservée aux administrateurs | Faible |
| T-53 | **DNS rebinding / hôte forgé** contre la console sur le réseau | Liste des noms et adresses acceptés (machine, déclarés, certificat) ; 400 sinon | Faible |

## 8. Tests

- `tests/SigMgr.Server.Tests` : **77 tests** (45 existants inchangés et verts + **32 nouveaux**) :
  - `ServerModeTests` (8) : API fermée sans connexion, console et certificat publics, hôte étranger refusé, premier compte (code, règles, cookie, empreinte PBKDF2 sur disque, 409), blocage après 5 échecs puis déblocage, jeton anti-CSRF de session et origine, gestion des administrateurs et mots de passe (fermeture des sessions), sauvegarde téléchargée puis restaurée, **mode poste inchangé** ;
  - `AgentEnrollmentTests` (4) : points d'entrée des agents fermés sans secret, **agent réel enrôlé en HTTPS** (certificat épinglé) qui installe la signature, poste usurpé refusé, nouvelle clé sans gêner le poste, révocation avec message clair, certificat inattendu, clé refusée ;
  - `SecurityUnitTests` (20) : hachage, règle de mot de passe, expiration des sessions, limitation par IP, certificat créé et importé, archives dangereuses refusées, noms de serveur, codes, arguments.
- Autres projets : Gateway 118, Publishing 11, Rendering 60, Rules 24, Signature.Core 56 — **tous verts** (total 346).
- `tools/console-e2e.sh` : `console-smoke.cjs` OK ; **`console-partagee.cjs` OK** (mode poste inchangé ; mode serveur : premier compte avec mauvais puis bon code, publication, écran Administration et commande, changement de clé, ajout d'administrateur, sauvegarde, déconnexion, blocage, déblocage, session expirée, affichage téléphone, 0 erreur JavaScript). Captures : `console-partagee-*.png`.
- `dotnet restore --locked-mode` OK, `dotnet build -c Release -warnaserror` OK, paquet Windows construit ici (fichiers de verrouillage intacts).
- Agent Windows : compilation `-warnaserror` OK ; étape CI Windows ajoutée (non exécutée, CI suspendue).

## 9. Paragraphe pour le CHANGELOG

> **Console partagée (lot 1, étape L1.2).** La console peut désormais être installée une fois sur un serveur ou un PC Windows toujours allumé et utilisée par toute l'équipe depuis le réseau : service Windows (`SignatureManager.exe --installer-service`, ou « Installer la console (serveur).cmd »), HTTPS avec certificat créé à l'installation ou importé, comptes administrateur (premier compte protégé par un code d'installation, mots de passe PBKDF2-SHA256 600 000 itérations, blocage après 5 essais, sessions sécurisées, jeton anti-CSRF par session, journal de sécurité), écran **Administration**, enrôlement des agents par une clé avec une commande prête à copier (secret propre à chaque poste, certificat épinglé), sauvegarde quotidienne automatique avec rotation, sauvegarde à la demande et restauration en une commande. Le mode poste (double-clic, sans identifiant) est inchangé. Nouvelle dépendance : `System.ServiceProcess.ServiceController` 10.0.15 (MIT, Microsoft). 32 nouveaux tests serveur, parcours Chromium `console-partagee.cjs`, étape Windows en CI.

## 10. Texte pour le guide du commanditaire (français simple)

> ### Partager la console avec toute l'équipe (nouveau)
>
> Jusqu'ici, la console s'ouvrait sur **votre** PC (double-clic sur `SignatureManager.exe`). **Rien ne change pour cet essai** : le double-clic marche toujours, sans mot de passe.
>
> Chez un client, la console sera installée **une seule fois** sur un ordinateur toujours allumé (un serveur, en général), par son service informatique. Ensuite :
> - chaque personne chargée des signatures l'ouvre dans son navigateur, à une adresse du type `https://serveur:5443`, avec **son identifiant et son mot de passe** ;
> - tous les PC de l'entreprise reçoivent leur signature de cette console : l'agent y est installé avec **une commande prête à copier**, affichée dans l'écran **Administration** ;
> - une **sauvegarde** est faite automatiquement chaque jour.
>
> Ce que vous verrez dans cette console partagée : un écran de connexion, votre nom en haut à droite avec « Se déconnecter », et un menu **Administration** (installer l'agent sur les postes, ajouter ou retirer des administrateurs, changer votre mot de passe, certificat de sécurité, sauvegardes, journal des connexions).
>
> Bon à savoir : la première fois, le navigateur peut afficher « La connexion n'est pas privée » : c'est normal tant que le service informatique n'a pas fait reconnaître le certificat de la console par les PC ; il vérifie l'**empreinte** affichée dans l'écran Administration, puis clique sur « Continuer ». Après 5 mots de passe faux, un compte est bloqué 15 minutes (un autre administrateur peut le débloquer).

## 11. Guide d'installation de la console chez un client

*(À destination du service informatique du client. À reprendre dans le guide client L1.5.)*

**Prérequis** : un serveur ou PC Windows 10/11 ou Windows Server 2016 ou plus récent 🟡 (versions à confirmer en pilote), toujours allumé, joignable par les PC des utilisateurs ; un compte administrateur de cette machine ; le port **5443** (ou un autre) libre. Aucune base de données ni IIS à installer.

1. **Copier** le dossier `SignatureManager-win-x64` (contenu du zip) sur le serveur, par exemple dans `C:\Installation\SignatureManager`.
2. **Installer** : clic droit sur **« Installer la console (serveur).cmd »** → **Exécuter en tant qu'administrateur**. Ou, dans une invite de commandes administrateur :
   ```
   SignatureManager.exe --installer-service --port 5443 --nom signatures.client.local
   ```
   - `--nom` (facultatif, répétable) : nom DNS supplémentaire (alias) par lequel les utilisateurs joindront la console ; il est ajouté au certificat.
   - Certificat de l'entreprise (facultatif) : `--certificat C:\chemin\console.pfx` (le mot de passe du fichier est demandé à l'écran ; ou `--mot-de-passe-certificat …`). Sans cette option, un certificat est créé automatiquement.
   - La commande affiche : l'**adresse** de la console, l'**empreinte du certificat**, le **code du premier compte**. Notez-les.
   - Ce qui est installé : programme dans `C:\Program Files\SignatureManager`, données dans `C:\ProgramData\SignatureManager` (accès réservé aux administrateurs et au service), service **« Signature Manager (console) »** (démarrage automatique, relance automatique après une panne, compte `NT SERVICE\SignatureManager`), règle de pare-feu entrante pour le port (réseaux de domaine et privés).
3. **Premier compte** : depuis un PC du réseau, ouvrez l'adresse affichée. Le navigateur avertit que le certificat n'est pas reconnu : vérifiez que l'empreinte (cadenas → certificat → empreinte SHA-256) est celle affichée à l'installation, puis continuez. Saisissez le **code du premier compte**, votre nom, un identifiant et un mot de passe d'au moins 12 caractères. (Code perdu : il est dans `C:\ProgramData\SignatureManager\code-premier-compte.txt`.)
4. **Faire reconnaître le certificat** (recommandé, pour supprimer l'avertissement) : écran **Administration → Certificat de sécurité → Télécharger le certificat (.cer)**, puis le déployer par stratégie de groupe dans « Autorités de certification racines de confiance » des PC. Ou installer un certificat de l'autorité de l'entreprise : `SignatureManager.exe --importer-certificat console.pfx` (le service redémarre).
5. **Ajouter les autres administrateurs** : écran **Administration → Administrateurs**.
6. **Installer l'agent sur les PC** : écran **Administration → Installer l'agent sur les postes**. Vérifiez l'adresse proposée (celle que les PC utiliseront), copiez la commande :
   ```
   SignatureManagerAgent.exe --installer --console https://serveur:5443 --cle XXXX-XXXX-XXXX-XXXX-XXXX-XXXX --empreinte AB:CD:…
   ```
   Elle s'exécute **dans la session de l'utilisateur**, sans droits d'administrateur, depuis un dossier contenant `SignatureManagerAgent.exe` (par exemple un partage réseau en lecture). Pour tout le parc : script d'ouverture de session par stratégie de groupe. L'agent s'enregistre, puis démarre seul à chaque ouverture de session. Les postes apparaissent dans l'écran **Postes**. La clé peut être changée à tout moment (« Changer la clé ») : les postes déjà installés ne sont pas touchés.
7. **Sauvegardes** : automatiques chaque jour dans `C:\ProgramData\SignatureManager\sauvegardes` (14 conservées). Copiez-les régulièrement ailleurs (elles contiennent l'annuaire : à protéger). Sauvegarde immédiate ou téléchargement : écran **Administration → Sauvegardes**.
8. **Restaurer** (invite de commandes administrateur) :
   ```
   "C:\Program Files\SignatureManager\SignatureManager.exe" --restaurer "C:\ProgramData\SignatureManager\sauvegardes\sauvegarde-AAAAMMJJ-HHMMSS.zip"
   ```
   Le service s'arrête, les données actuelles sont mises de côté (`donnees-avant-restauration-…`), la sauvegarde est remise en place, le service redémarre. ⚠ Uniquement sur **le même serveur** pour l'instant (voir limites).
9. **Mise à jour** : relancer l'étape 2 avec la nouvelle version (le service est arrêté, le programme remplacé ; données, certificat et comptes conservés).
10. **Désinstaller** : `SignatureManager.exe --desinstaller-service` (données conservées) ; ajouter `--supprimer-donnees` pour tout effacer.

**Dépannage** : journal du service `C:\ProgramData\SignatureManager\service.log` ; « Nom de serveur non autorisé » → utiliser l'adresse affichée à l'installation ou réinstaller avec `--nom <ce nom>` ; agent « non autorisé » → relancer la commande d'installation affichée dans la console ; journal de l'agent : `%LOCALAPPDATA%\SignatureManager\agent\agent.log`.

## 12. Questions ouvertes (pour le commanditaire ou le pilote)

- **Q-A1** : faut-il des rôles distincts dès le lot 1 (par exemple « Communication » qui modifie les modèles sans gérer les comptes ni les postes) ?
- **Q-A2** : les clients voudront-ils se connecter avec leur compte Windows (authentification intégrée / Kerberos) plutôt qu'avec un mot de passe propre à la console ?
- **Q-A3** : faut-il permettre la restauration sur un **autre** serveur (panne matérielle) ? Cela demande d'exporter la clé de publication protégée par un mot de passe choisi par l'administrateur.
- **Q-A4** : port par défaut 5443 acceptable, ou préférer 443 (souvent déjà pris par IIS sur les serveurs) ?
- **Q-A5** : durée de conservation des sauvegardes (14 jours par défaut) et du journal de sécurité adaptée aux exigences des clients (RGPD) ?

## 13. Remarque sur l'historique Git

Le premier commit de cette branche (`0361dff`) porte par erreur une ligne d'attribution contenant un nom de modèle d'IA, contrairement à la règle 8 de LOT1.md. L'historique ne pouvant pas être réécrit (règle 8 également), elle est signalée ici ; les commits suivants n'en contiennent pas. L'orchestrateur peut l'écarter lors d'une fusion par écrasement s'il le juge utile.
