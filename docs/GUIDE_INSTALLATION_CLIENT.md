# Signature Manager — installation chez un client (offre « PC uniquement », lot 1)

À destination du **service informatique du client**. Durée : environ une heure pour la console et l'Active Directory, puis quelques minutes par vague de PC.

Ce que le client obtient : les signatures de tous les salariés gérées depuis une **console unique** (navigateur), installées et protégées dans **Outlook classique** sur chaque PC Windows par un petit **agent**, remplies avec les informations de l'**Active Directory** (ou d'un fichier Excel). Sans passerelle (lot 2) : les messages envoyés depuis un téléphone ou le webmail ne sont pas couverts.

> ⚠ Points encore à confirmer sur un environnement réel (phase pilote) : ils sont repérés 🟡 dans les rapports `docs/chantiers/*.md` (service Windows, certificat, chemins Windows de l'Active Directory, comportement d'Outlook). Le premier déploiement doit se faire sur quelques PC pilotes.

## 1. Prérequis

| Élément | Exigence |
|---|---|
| Machine de la console | Windows 10/11 ou Windows Server 2016 ou plus récent 🟡, **toujours allumée**, joignable par les PC des utilisateurs ; un compte administrateur de cette machine ; port **5443** libre (ou un autre). Aucune base de données ni IIS. |
| PC des utilisateurs | Windows avec **Outlook classique** (Office 2016, 2019, 2021, 2024 ou Microsoft 365 en version de bureau). Le « nouvel Outlook » et Outlook sur Mac ne sont pas pris en charge dans le lot 1. |
| Active Directory (facultatif) | Un compte de lecture (ou le compte de la machine de la console), LDAPS recommandé (port 636). |
| Fichiers | Le dossier `SignatureManager-win-x64` (contenu du zip livré). |

## 2. Installer la console (une fois)

1. **Copier** le dossier `SignatureManager-win-x64` sur la machine, par exemple dans `C:\Installation\SignatureManager`.
2. **Installer** : clic droit sur **« Installer la console (serveur).cmd »** → **Exécuter en tant qu'administrateur**. Ou, dans une invite de commandes administrateur (`start /wait` : l'invite attend la fin de l'installation, le programme n'ayant pas de fenêtre à lui ; même chose pour les autres commandes de SignatureManager.exe) :
   ```
   start /wait SignatureManager.exe --installer-service --port 5443 --nom signatures.client.local
   ```
   - `--nom` (facultatif, répétable) : nom DNS supplémentaire par lequel les utilisateurs joindront la console (ajouté au certificat).
   - `--certificat C:\chemin\console.pfx` (facultatif) : certificat de l'entreprise ; sinon un certificat est créé automatiquement.
   - La commande affiche l'**adresse** de la console, l'**empreinte du certificat** et le **code du premier compte** : notez-les.
   - Installé : programme dans `C:\Program Files\SignatureManager`, données dans `C:\ProgramData\SignatureManager` (réservées aux administrateurs et au service), service **« Signature Manager (console) »** (démarrage automatique, relance après panne, compte `NT SERVICE\SignatureManager`), règle de pare-feu entrante (réseaux de domaine et privés).
3. **Premier compte** : depuis un PC du réseau, ouvrez l'adresse affichée. Le navigateur avertit que le certificat n'est pas reconnu : vérifiez que l'empreinte (cadenas → certificat → empreinte SHA-256) est celle affichée à l'installation, puis continuez. Saisissez le **code du premier compte**, votre nom, un identifiant et un mot de passe d'au moins 12 caractères. (Code perdu : `C:\ProgramData\SignatureManager\code-premier-compte.txt`.)
4. **Faire reconnaître le certificat** (recommandé) : menu **Comptes et sécurité → Certificat de sécurité → Télécharger le certificat (.cer)**, puis déploiement par stratégie de groupe dans « Autorités de certification racines de confiance ». Ou certificat de l'autorité de l'entreprise : `SignatureManager.exe --importer-certificat console.pfx` (le service redémarre).
5. **Autres administrateurs** : **Comptes et sécurité → Administrateurs**. Après 5 mots de passe faux, un compte est bloqué 15 minutes (un autre administrateur peut le débloquer).
6. **Paramètres** : nom de l'organisation et **informations par défaut** (société, standard, site web, adresse), qui complètent les fiches incomplètes.

## 3. Brancher l'Active Directory (facultatif, 15 minutes)

1. **Compte de lecture** : dans « Utilisateurs et ordinateurs Active Directory », créer par exemple `lecture-signatures`, membre seulement de « Utilisateurs du domaine », mot de passe long et unique (noter sa date d'expiration éventuelle). *Variante sans mot de passe* : console installée comme service sur une machine du domaine → choisir « Compte Windows du service ».
2. **Vérifier LDAPS** depuis la machine de la console (PowerShell) : `Test-NetConnection dc1.exemple.fr -Port 636` doit répondre `TcpTestSucceeded : True`. Sinon : ouvrir le port 636, ou utiliser StartTLS (389), ou « Sans TLS » (sous Windows, l'échange reste chiffré par Kerberos). Certificat du contrôleur non reconnu par Windows : copier son empreinte SHA-256 dans « Empreinte du certificat ».
3. **Annuaire → onglet Active Directory** : serveur (`dc1.exemple.fr`), port 636, LDAPS ; compte `lecture-signatures@exemple.fr` et mot de passe (chiffré, jamais réaffiché) ; racine `DC=exemple,DC=fr` ; unités d'organisation des salariés (une par ligne) ; facultatif : « Seulement les membres du groupe » (groupes imbriqués compris) ; laisser cochée « Ignorer les comptes désactivés ».
4. **« Tester la connexion »** : nombre de personnes trouvées et trois exemples ; les messages d'erreur indiquent la cause.
5. **« Enregistrer les réglages »**, **« Synchroniser maintenant »**, vérifier l'aperçu, **« Valider ces changements »**.
6. Vérifier l'onglet **Personnes** (pastille « AD »), ajuster les **Règles** (noms de groupes), **Publier**.
7. **Synchronisation automatique** (par exemple toutes les 4 heures). Un changement massif (beaucoup de désactivations) n'est jamais appliqué seul : il apparaît « non appliqué » dans l'historique, à valider à la main. Une personne sortie de l'AD est **désactivée**, jamais supprimée.
8. Correspondance des champs (réglages avancés) : `displayName`, `givenName`, `sn`, `title`, `department`, `company`, `telephoneNumber`, `mobile`, `physicalDeliveryOfficeName`, `streetAddress`, `postalCode`, `l`, `co`, `wWWHomePage`, `mail`, alias `proxyAddresses`, identifiant `objectGUID`. Vider un attribut pour saisir ce champ dans la console à la place.

Sans Active Directory : **Annuaire → Importer un fichier** (Excel enregistré en CSV, aperçu avant validation) ou saisie à la main.

## 4. Préparer les signatures

1. **Modèles** : créer ou adapter les signatures (logo, colonnes, bannière, réseaux sociaux, lignes conditionnelles). L'aperçu montre la signature exacte par personne, en largeur ordinateur ou téléphone.
2. **Règles** : qui reçoit quelle signature (tous, un groupe, une personne, exceptions, périodes pour les campagnes). « Qui reçoit quoi » et « Pourquoi cette signature ? » permettent de vérifier.
3. **Publier** : la fenêtre de confirmation résume les changements. Chaque publication est signée numériquement ; **Publications** garde l'historique et permet de **revenir à une version précédente** (republiée sous un nouveau numéro).

## 5. Installer l'agent sur les PC

1. **Comptes et sécurité → Installer l'agent sur les postes** : vérifier l'adresse proposée (celle que les PC utiliseront) et copier la commande :
   ```
   SignatureManagerAgent.exe --installer --console https://serveur:5443 --cle XXXX-XXXX-XXXX-XXXX-XXXX-XXXX --empreinte AB:CD:…
   ```
2. Elle s'exécute **dans la session de l'utilisateur**, **sans droits d'administrateur**, depuis un dossier contenant `SignatureManagerAgent.exe` (par exemple un partage réseau en lecture seule). Pour tout le parc : **script d'ouverture de session** par stratégie de groupe. L'agent est copié dans `%LOCALAPPDATA%\Programs\SignatureManager`, démarre seul à chaque ouverture de session (sans fenêtre) et redémarre dans les 5 minutes s'il est arrêté 🟡 (tâche planifiée de l'utilisateur, si la stratégie de l'entreprise l'autorise).
3. Commencer par **quelques PC pilotes** ; vérifier dans **Postes** qu'ils apparaissent, sans alerte, à la dernière version, et qu'un nouveau message dans Outlook contient la signature.
4. **Mode strict** (Postes → Réglages des postes, par défaut ou par groupe) : les autres signatures sont retirées de la liste d'Outlook (mises de côté, jamais effacées) et la signature est **remise au moment de l'envoi** si elle a été effacée. À activer d'abord sur le groupe pilote.
5. La clé d'enrôlement est **limitée dans le temps** (14 jours par défaut, de 1 à 90 jours au choix) : créez-en une pour chaque vague d'installation (« Changer la clé »), puis laissez-la expirer. Une clé expirée ou changée ne permet plus d'équiper de PC ; les postes déjà installés ne sont pas touchés, même si leur script d'ouverture de session contient encore l'ancienne clé. **Retirer un poste** de la liste lui retire aussi son autorisation (il faudra le réinstaller).
6. **Comptes vérifiés par Windows** (réglage « Automatique » par défaut, dans Postes → Réglages des postes : actif dès que la console tourne sous Windows et qu'une synchronisation Active Directory a rapporté les comptes Windows ; après la mise à jour, lancer une synchronisation puis mettre à jour les agents) : chaque PC prouve à la console, avec le compte Windows de la session (Kerberos, sans mot de passe à saisir), qui l'utilise. Il ne reçoit que les signatures de cette personne, des boîtes qu'elle utilise par délégation dans Exchange (accès complet avec ajout automatique, « envoyer de la part de ») et des boîtes partagées ; « Mes coordonnées » n'ouvre que sa fiche. Un compte qu'Outlook annonce sans preuve est signalé « non vérifié » dans Postes et ne reçoit rien. Conditions :
   - PC membres du domaine, ouverture de session avec un compte du domaine ;
   - commande d'installation de l'agent avec le **nom DNS** de la console (`https://serveur.exemple.fr:5443`), jamais son adresse IP : avec une adresse IP, Windows se rabat sur NTLM, refusé par la console ;
   - si les PC joignent la console par un **autre nom que celui de la machine** (`--nom signatures.exemple.fr`, alias DNS), déclarer ce nom pour Kerberos, une fois, en administrateur du domaine : `setspn -S HTTP/signatures.exemple.fr NOM-DE-LA-MACHINE` ;
   - une session prouvée vaut 30 jours (PC partagé : chacun des utilisateurs récents reçoit sa signature).
   Sans Active Directory (personnes importées d'un fichier ou saisies), ou console hors de Windows, choisir « Déclarés par Outlook » : les comptes annoncés par Outlook sont servis sans preuve.
7. Désinstaller l'agent d'un PC : `SignatureManagerAgent.exe --desinstaller` dans la session de l'utilisateur (ou « Retirer la signature Outlook.cmd ») : arrêt, retrait du démarrage automatique et de la signature, réglages et signatures d'origine rétablis.

## 6. Exploitation

| Sujet | Où / comment |
|---|---|
| Suivi du parc | **Postes** : alertes en tête (PC sans nouvelles depuis N heures, version en retard, compte absent de l'annuaire, contrôle à l'envoi indisponible), fiche de chaque PC, export Excel. |
| Sauvegardes | Automatiques chaque jour dans `C:\ProgramData\SignatureManager\sauvegardes` (14 conservées) ; sauvegarde immédiate ou téléchargement dans **Comptes et sécurité → Sauvegardes**. Les copier ailleurs régulièrement : elles contiennent l'annuaire (données personnelles, à protéger). |
| Restaurer | Invite de commandes administrateur : `"C:\Program Files\SignatureManager\SignatureManager.exe" --restaurer "<chemin de la sauvegarde .zip>"`. ⚠ Sur **la même machine** uniquement pour l'instant (la clé de publication est liée à la machine). |
| Mise à jour | Relancer l'installation (§ 2, étape 2) avec la nouvelle version : données, certificat et comptes conservés. |
| Désinstaller la console | `SignatureManager.exe --desinstaller-service` (données conservées) ; `--supprimer-donnees` pour tout effacer. |
| Journaux | Console : `C:\ProgramData\SignatureManager\service.log` ; agent : `%LOCALAPPDATA%\SignatureManager\agent\agent.log` ; diagnostic d'un PC : « Diagnostic agent.cmd » (aucun mot de passe ni contenu de message). |

## 7. Dépannage

| Symptôme | Cause probable / action |
|---|---|
| « Nom de serveur non autorisé » dans le navigateur | Utiliser l'adresse affichée à l'installation, ou réinstaller avec `--nom <ce nom>`. |
| Agent « non autorisé » | Relancer sur le PC la commande d'installation affichée dans la console (clé à jour). |
| Poste qui « refuse les publications de la console » | La console a été réinstallée sans restaurer sa sauvegarde (nouvelle clé de signature) : par sécurité, les postes gardent la signature précédente. Restaurer la sauvegarde de la console (§ 6), ou relancer sur chaque PC la commande d'installation de l'agent. |
| Poste « sans nouvelles » | PC éteint ou agent arrêté : vérifier l'ouverture de session, relancer « Installer l'agent ». |
| « Compte non vérifié par Windows » | Le PC n'a pas prouvé de session Windows de la personne de ce compte : PC hors du domaine, console appelée par son adresse IP (NTLM refusé), nom de la console sans `setspn` (§ 5.6), agent d'une version antérieure, ou compte d'un collègue ouvert dans Outlook sans délégation dans Exchange. |
| « Compte absent de l'annuaire » | Ouvrir la fiche du PC et associer le compte à une personne, ou ajouter la personne dans l'Annuaire. |
| « Contrôle à l'envoi indisponible » | Outlook lancé « en tant qu'administrateur », ou version d'Outlook particulière : lancer « Diagnostic agent » et transmettre le fichier au support. |
| Test Active Directory en échec | Lire le message (mot de passe, serveur injoignable, emplacement introuvable, certificat) ; voir § 3. |
