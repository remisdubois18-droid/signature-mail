# Chantier D — Annuaire et Active Directory (`annuaire-ad`, étape L1.4)

Branche : `claude/lot1-annuaire-ad` (partie de `claude/funny-dijkstra-gda1ga`, commit `f044177`). Rapport du 19/11/2026.

## 1. Résumé

L'écran **Annuaire** permet désormais de tenir l'annuaire entièrement depuis la console (ajout, modification,
désactivation, suppression), d'importer un fichier Excel/CSV **avec aperçu des changements avant validation**,
d'exporter l'annuaire, et de **synchroniser un Active Directory** (ou un autre annuaire LDAP) : réglages, test de
connexion, aperçu, synchronisation manuelle et automatique, historique. Les informations venues de l'Active Directory
sont en **lecture seule** dans la console. Le mot de passe du compte de lecture est chiffré et n'est jamais renvoyé.

Testé : 52 nouveaux tests .NET (annuaire simulé, API, **8 tests contre un vrai serveur OpenLDAP en conteneur** :
pagination, StartTLS, LDAPS, groupes imbriqués), un parcours navigateur (`tests/e2e/annuaire-ad.cjs`, avec
synchronisation OpenLDAP réelle), aucune régression (365 tests .NET verts, `console-smoke` vert).

## 2. Ce qui est fait

### Écran Annuaire (`view-directory.js/css`)
- En-tête : « Ajouter une personne », « Exporter (Excel) » ; trois onglets (adresse `#/directory`, `#/directory/import`, `#/directory/ad`).
- **Personnes** : recherche (nom, adresse, fonction, groupe, tout champ), filtres par type, état (active / désactivée),
  origine (console, fichier, Active Directory) et groupe ; tableau avec état et pastille « AD » ; actions Modifier,
  Activer / Désactiver, Supprimer (fenêtre de confirmation).
- **Fiche** (fenêtre `<dialog>` native, clavier et Échap gérés) : adresse, type (utilisateur, boîte partagée, compte
  technique), actif, groupes (suggestions), alias, les 14 champs de signature, champs personnalisés `ext.*`
  (utilisables dans les modèles par `{{ext.nom}}`). Pour une personne de l'AD, les données gérées sont grisées et
  marquées « AD », avec une explication ; le type et les champs non synchronisés restent modifiables.
- **Importer un fichier** : fichier exemple, export de l'annuaire actuel, choix « Ajouter et mettre à jour » (fusion :
  seules les colonnes présentes dans le fichier changent) ou « Remplacer l'annuaire » (les absents sont retirés, sauf
  les personnes de l'AD) ; **aperçu** (compteurs ajouts / modifications / désactivations / retraits / inchangées,
  détail « Fonction : A → B » par personne, lignes rejetées expliquées) ; rien n'est modifié avant « Valider ces
  changements » ; case de confirmation obligatoire si le changement est massif.
- **Active Directory** : état (activée, fréquence, mot de passe enregistré ou non, dernière synchronisation) ;
  réglages (type d'annuaire, serveur, port, protection LDAPS / StartTLS / sans TLS, identification par compte de
  lecture ou par le compte Windows du service, racine, unités d'organisation, groupe requis, comptes désactivés,
  fréquence) ; réglages avancés (correspondance champ → attribut LDAP pré-remplie selon le type d'annuaire, attributs
  de l'adresse, des alias et de l'identifiant, emplacement des groupes, filtre LDAP supplémentaire, empreinte du
  certificat) ; boutons **Tester la connexion**, **Enregistrer les réglages**, **Synchroniser maintenant** (aperçu puis
  validation) ; **historique** des 30 dernières synchronisations (date, déclenchement, résultat, ajouts, modifications,
  désactivations, message).

### Serveur
| Point d'entrée | Rôle |
|---|---|
| `GET /api/directory` | inchangé (nouveaux champs : `source`, `externalId`, `managedFields`, `syncedAtUtc`) |
| `POST /api/directory/person` | inchangé (« Essayer dans mon Outlook ») |
| `POST /api/directory/people` | ajout (adresse et alias uniques, validation complète) |
| `PUT /api/directory/people/{id}` | modification ; données gérées par l'AD : refus explicite (409) si elles changent |
| `DELETE /api/directory/people/{id}` | suppression ; refusée (409) pour une personne de l'AD ou citée dans une règle (cible ou exception) |
| `GET /api/directory/export` | CSV UTF-8 avec BOM, « ; », réimportable tel quel, protégé contre l'injection de formules |
| `POST /api/directory/import` | ancien import direct conservé (remplacement), les personnes de l'AD sont désormais préservées |
| `POST /api/directory/import/preview?mode=merge\|replace` | aperçu d'un import, jeton de validation |
| `POST /api/directory/changes/apply` | `{token, confirm}` : applique un aperçu (fichier ou AD) |
| `GET /api/directory/ad` | réglages (sans mot de passe), `adPasswordSet`, historique, valeurs par défaut |
| `PUT /api/directory/ad` | `{settings, password?, clearPassword?}` : enregistre (validation stricte) |
| `POST /api/directory/ad/test` | test de connexion avec les réglages du formulaire |
| `POST /api/directory/ad/preview` | synchronisation manuelle : aperçu + jeton |

Code : `ServerApp.Directory.cs`, `Workspace/WorkspaceStore.Directory.cs`, `DirectoryImport/DirectoryValidation.cs`,
`DirectoryMerge.cs` (calcul des changements, fonctions pures), `DirectoryCsv.cs` (export),
`DirectoryImport/ActiveDirectory/` : `AdSettings.cs` (réglages + validation), `AdDirectoryReader.cs` (lecture,
groupes imbriqués, conversion), `LdapDirectoryClient.cs` (réseau, System.DirectoryServices.Protocols),
`AdSecretStore.cs` (mot de passe), `AdSyncService.cs` (test, aperçu, planification).

### Synchronisation Active Directory — fonctionnement
- **Lecture seule** : uniquement des recherches LDAP ; aucune écriture n'est jamais envoyée à l'annuaire.
- Personnes : filtre `(&(objectCategory=person)(objectClass=user))` (AD) ou `(objectClass=inetOrgPerson)` (OpenLDAP),
  combiné au filtre supplémentaire ; une recherche par unité d'organisation choisie ; **pagination** (contrôle RFC 2696,
  pages de 500) ; lecture complète des attributs volumineux (`member;range=…` de l'AD).
- Groupes : lus une fois (`member`, et `uniqueMember` pour OpenLDAP), **imbrication aplatie en mémoire** (fonctionne
  pour l'AD comme pour OpenLDAP, cycles et profondeur > 32 sans effet) ; nom du groupe = `cn`.
- Adresse : `mail`, sinon l'adresse `SMTP:` de `proxyAddresses` ; alias : les `smtp:` (X500, SIP… ignorés).
- Comptes désactivés (`userAccountControl`, bit 0x2) : ignorés par défaut (ils deviennent « désactivés » dans la
  console), ou repris comme inactifs. **Boîtes partagées Exchange** (`msExchRecipientTypeDetails` = 4, comptes
  désactivés par construction) : reprises comme « Boîte partagée », actives.
- Rapprochement : par identifiant stable (`objectGUID` / `entryUUID`), sinon par adresse principale — une fiche saisie
  ou importée passe alors sous la gestion de l'AD (ses champs non synchronisés sont conservés).
- Une personne qui disparaît de l'AD (supprimée, désactivée, sortie du filtre) est **désactivée, jamais supprimée**.
- **Garde-fou** : si l'AD ne renvoie personne, ou si plus de max(3, 10 %) des personnes synchronisées seraient
  désactivées, l'application demande une confirmation explicite ; la synchronisation automatique ne l'applique pas et
  l'inscrit dans l'historique (« non appliquée », avec le message).
- Planification : vérification chaque minute (minuterie démarrée avec la console, arrêtée avec elle) ; synchronisation
  si l'intervalle choisi (1, 2, 4, 6, 12 ou 24 h) est écoulé depuis la dernière ; une seule à la fois.
- Aperçu périmé (30 min) ou annuaire modifié entre l'aperçu et la validation : refus, il faut relancer l'aperçu.

## 3. Décisions et pourquoi

1. **System.DirectoryServices.Protocols** (Microsoft, MIT) plutôt qu'une bibliothèque tierce : recommandé par LOT1.md,
   maintenu avec .NET, utilise la bibliothèque LDAP du système (wldap32.dll sous Windows, aucune DLL ajoutée au paquet).
   Licence vérifiée : expression MIT du nuspec 10.0.15 et `LICENSE.TXT` du dépôt `dotnet/dotnet` au commit nommé par le
   nuspec. Inscrite dans `docs/legal/third-party-registry.yaml` et `THIRD_PARTY_COMPONENTS.md`.
2. **Code dans `SigMgr.Server/DirectoryImport/`** (dossier existant) plutôt qu'un nouveau projet : pas de modification
   de `SignatureManager.slnx` (fichier partagé), tests dans `SigMgr.Server.Tests`. Facile à extraire plus tard.
3. **Groupes imbriqués résolus en mémoire** plutôt que par la règle `LDAP_MATCHING_RULE_IN_CHAIN` propre à l'AD :
   même code pour l'AD et OpenLDAP, testable avec un annuaire simulé, une seule recherche de groupes par synchronisation.
4. **Aperçu obligatoire + jeton** pour les imports et la synchronisation manuelle ; la synchronisation automatique
   s'applique seule sauf changement massif. L'administrateur voit toujours ce qui va changer.
5. **Désactiver plutôt que supprimer** les personnes sorties de l'AD : une erreur de filtre ne fait rien perdre (les
   champs saisis à la main sont conservés) ; réversible au passage suivant.
6. **Le mot de passe n'est jamais réutilisé pour un autre serveur** : changer serveur, port, protection ou compte sans
   ressaisir le mot de passe l'efface ; le test de connexion n'envoie le mot de passe enregistré qu'au même serveur
   (sinon un administrateur malveillant ou une page piégée pourrait le faire partir vers son propre serveur).
7. **Connexion sans TLS refusée hors Windows** (sauf vers la machine locale, pour les tests) : le mot de passe
   circulerait en clair. Sous Windows, « sans TLS » utilise Negotiate (Kerberos/NTLM) avec signature et chiffrement.
8. **StartTLS hors Windows** : la bibliothèque n'ouvre la connexion qu'à la première identification ; on fait d'abord
   une identification anonyme (aucun secret), puis StartTLS, puis l'identification réelle. `AutoBind` désactivé.
9. **Champs gérés = champs dont l'attribut est renseigné** dans la correspondance (+ adresse, alias, groupes, état) :
   vider un attribut rend le champ modifiable dans la console (ex. site web saisi à la main).
10. **Export protégé** : une cellule commençant par `=`, `@`, ou `+`/`-` suivi d'autre chose qu'un numéro de téléphone est
    préfixée d'une apostrophe (retirée à l'import) ; les numéros `+33 …` restent intacts.
11. **Écran autonome** : fenêtre `<dialog>` et confirmation écrites dans `view-directory.js` (aucune modification de
    `core.js` ni d'`app.css`) ; le chantier F pourra les remplacer par ses composants communs.

## 4. Faits 🟡 à confirmer (sur un vrai Active Directory)

Testé contre **OpenLDAP 2.6** (Ubuntu 24.04) uniquement. À vérifier sur un AD Windows Server :
- 🟡 Identification simple par **UPN** (`lecture@exemple.fr`) ou `EXEMPLE\lecture` acceptée par l'AD (MS-ADTS « simple
  authentication ») ; nom distinctif complet toujours accepté.
- 🟡 Sous-codes de l'erreur 49 dans le message du serveur (`data 52e`, `533`, `532`, `773`, `775`, `701`) : messages
  français associés.
- 🟡 Lecture par tranches de `member;range=0-1499` puis `member;range=1500-*` (groupes de plus de 1 500 membres) :
  implémentée d'après la documentation, **non testable avec OpenLDAP** (qui renvoie tout d'un coup).
- 🟡 Pagination avec la limite AD par défaut (MaxPageSize 1 000 ; pages de 500 demandées).
- 🟡 Un attribut demandé mais absent du schéma (`msExchRecipientTypeDetails` sans Exchange) est ignoré sans erreur.
- 🟡 Boîte partagée Exchange : `msExchRecipientTypeDetails` = 4 ; salles (16) et équipements (32) restent des comptes
  désactivés ignorés.
- 🟡 Sous Windows : StartTLS avant l'identification (pas d'identification anonyme nécessaire), Negotiate avec
  signature et chiffrement (`Signing`/`Sealing`) quand « sans TLS » est choisi, identification par le compte Windows du
  service (`AuthType.Negotiate` sans identifiants), empreinte de certificat (`VerifyServerCertificate`). **Aucun de ces
  chemins Windows n'a pu être exécuté ici** (environnement Linux) : compilés seulement.
- 🟡 Validation du certificat LDAPS par Windows (magasin de la machine) quand aucune empreinte n'est fournie.
- 🟡 DPAPI « utilisateur courant » pour le mot de passe : en mode serveur (service Windows du chantier A), c'est le
  compte du service qui chiffre et déchiffre — à vérifier une fois le service en place.
- 🟡 L'appartenance par **groupe principal** (`primaryGroupID`, en général « Utilisateurs du domaine ») n'apparaît
  pas dans `member` : ce groupe n'est donc pas repris (choix assumé, documenté dans l'aide).

## 5. Limites restantes

- **Fichier `.xlsx` non lu** : Excel doit enregistrer en CSV (comme avant). Lire le format Excel natif demanderait une
  dépendance supplémentaire.
- Un seul annuaire AD (pas de forêt multi-domaines, pas de catalogue global, pas de résolution des membres d'un autre
  domaine — « foreign security principals »).
- Groupes : nom = `cn` (deux groupes de même nom dans deux unités sont confondus).
- L'écran « Essayer dans mon Outlook » (`POST /api/directory/person`, mode poste) peut encore modifier une fiche venue
  de l'AD ; la synchronisation suivante remet les valeurs de l'AD.
- Les jetons d'aperçu sont gardés en mémoire (perdus au redémarrage de la console : il suffit de relancer l'aperçu).
- Groupes contenant une virgule ou un point-virgule : à l'import CSV ils sont coupés (séparateurs de liste).
- Plafonds : 50 000 personnes, 20 000 groupes, 300 groupes et 50 alias par personne, 256 caractères par champ.
- Pas encore de job CI pour l'OpenLDAP de test (les 8 tests s'ignorent sans `SIGMGR_LDAP_TEST`) ; proposition : une
  étape `tools/ldap-test-server.sh start` dans le job Linux quand la CI sera rétablie.
- Synchronisation des **photos** (`thumbnailPhoto`) non faite.

## 6. Menaces nouvelles (numéros proposés, à renuméroter par l'orchestrateur)

| N° | Menace | Composant | Contre-mesures | Risque résiduel |
|---|---|---|---|---|
| T-60 | **I** Vol du mot de passe du compte de lecture AD (fichier, sauvegarde, réponse de l'API, journal) | Console | DPAPI (Windows) ou fichier 600 ; jamais dans `ad-settings.json`, jamais renvoyé (`adPasswordSet` seulement), jamais journalisé ; champ `type=password` vidé après enregistrement (testé) ; compte de lecture sans droit d'écriture recommandé | Faible ; hors Windows le fichier n'est protégé que par les droits (démonstration) |
| T-61 | **I/S** Détournement du mot de passe vers un serveur LDAP piégé (changement de serveur dans les réglages ou dans le test de connexion) | Console | Mot de passe effacé si serveur / port / protection / compte changent sans ressaisie ; test : mot de passe enregistré envoyé seulement au même serveur et compte (testé) ; anti-CSRF | Faible |
| T-62 | **I** Interception de l'identification LDAP sur le réseau | Console ↔ AD | LDAPS par défaut ; StartTLS avec identification anonyme d'abord hors Windows ; « sans TLS » : Negotiate signé et chiffré sous Windows, refusé ailleurs (sauf machine locale) ; validation du certificat par le système, empreinte facultative | Faible (🟡 chemins Windows non exécutés ici) |
| T-63 | **T/D** Synchronisation qui désactive massivement les personnes (filtre erroné, AD vide, compte sans droits) ⇒ plus de signatures | Console | Aperçu avant validation ; confirmation explicite si AD vide ou > max(3, 10 %) désactivations ; la synchronisation automatique n'applique pas et l'écrit dans l'historique ; désactivation jamais suppression (testé contre OpenLDAP) | Faible |
| T-64 | **T** Données d'annuaire hostiles (valeurs géantes, caractères de contrôle, HTML) injectées dans les signatures ou la console | Console | Valeurs nettoyées (une ligne, sans caractère de contrôle, 256 caractères au plus) ; affichage par `textContent` uniquement ; rendu des signatures déjà échappé (chantier C) ; plafonds de volume | Faible |
| T-65 | **T** Injection de formules dans l'export CSV ouvert dans Excel | Console | Préfixe `'` pour `=`, `@`, `+`/`-` hors numéros de téléphone ; retiré à l'import (testé) | Faible |
| T-66 | **I/D** Utilisation du bouton « Tester la connexion » pour sonder le réseau interne (serveur et port quelconques) | Console | Réservé à l'administrateur (anti-CSRF, authentification du chantier A en mode serveur) ; messages d'erreur génériques en français (aucun texte du serveur distant renvoyé) ; délai 5 à 300 s | Faible |
| T-67 | **T** Écrasement de modifications concurrentes (aperçu validé après un changement de l'annuaire) | Console | Empreinte de l'annuaire au moment de l'aperçu vérifiée à la validation ; jeton à usage unique, 30 min (testé) | Faible |

## 7. Tests

- `tests/SigMgr.Server.Tests/DirectoryTests.cs` — **34** : validation des fiches, conflits d'adresses, export et
  aller-retour CSV, neutralisation des formules, fusion / remplacement / confirmation, AD simulé
  (`FakeLdapDirectory.cs`) : groupes imbriqués avec cycle, alias `proxyAddresses`, comptes désactivés, boîte partagée
  Exchange, filtre par groupe et par unité, rapprochement par `objectGUID` après changement d'adresse, garde-fou,
  vol d'alias, réglages valides / invalides, intervalle, mot de passe (fichier 600, jamais dans les JSON, effacé si le
  serveur change), messages d'erreur LDAP.
- `tests/SigMgr.Server.Tests/DirectoryApiTests.cs` — **10** : CRUD complet, contrôle d'usage par les règles,
  anti-CSRF, import avec aperçu et jeton à usage unique, aperçu périmé, export réimportable, mot de passe jamais
  renvoyé, test de connexion (mot de passe seulement pour le même serveur), synchronisation simulée + lecture seule +
  publication, erreur de connexion sans secret.
- `tests/SigMgr.Server.Tests/LdapIntegrationTests.cs` — **8** contre **OpenLDAP réel** (`tools/ldap-test-server.sh`,
  `lab/openldap/`, données fictives exemple.fr, 627 personnes) : lecture et groupes imbriqués avec cycle, pagination
  (620 > 500), filtre par groupe + filtre supplémentaire, mauvais mot de passe, emplacement inexistant, serveur
  injoignable, **StartTLS et LDAPS**, synchronisation complète par le magasin puis garde-fou.
  Lancement : `tools/ldap-test-server.sh start` puis
  `SIGMGR_LDAP_TEST=127.0.0.1:3389 LDAPTLS_CACERT=artifacts/ldap-test/serveur.crt dotnet test --project tests/SigMgr.Server.Tests`.
  Sans ces variables, ces tests sont ignorés (« skipped »).
- `tests/e2e/annuaire-ad.cjs` (Chromium) : recherche et filtres, ajout (erreur puis succès, champ personnalisé),
  modification, désactivation, suppression avec annulation puis confirmation, import avec aperçu et validation, réglages
  AD (refus, serveur injoignable, mot de passe jamais renvoyé), petit écran ; avec `SIGMGR_LDAP_TEST` : test de
  connexion, synchronisation OpenLDAP réelle, fiche AD en lecture seule. Captures : `annuaire-*.png`.
- Résultats locaux (19/11) : restore `--locked-mode` OK ; build Release `-warnaserror` 0 avertissement ; Gateway 118,
  Publishing 11, Rendering 60, Rules 24, **Server 97** (dont 52 nouveaux, LDAP compris), Signature.Core 56 — tous
  verts ; `tools/console-e2e.sh` : `annuaire-ad` OK (avec OpenLDAP), `console-smoke` OK.

## 8. Fichiers touchés

- À moi : `ServerApp.Directory.cs`, `Workspace/WorkspaceStore.Directory.cs` (nouveau), `DirectoryImport/*` (nouveaux
  sauf `CsvDirectoryImporter.cs` : `Source = File`, colonnes présentes, apostrophe d'export retirée),
  `wwwroot/view-directory.js/css`, `tests/SigMgr.Server.Tests/{DirectoryTests,DirectoryApiTests,LdapIntegrationTests,FakeLdapDirectory}.cs`,
  `tests/e2e/annuaire-ad.cjs`, `lab/openldap/*`, `tools/ldap-test-server.sh`, ce rapport.
- Partagés (ajouts minimaux) : `Workspace/Models.cs` (`DirectoryRecord` : `Source`, `ExternalId`, `ManagedFields`,
  `SyncedAtUtc` ; enum `DirectorySource`), `Directory.Packages.props` + `SigMgr.Server.csproj` + `packages.lock.json`
  (Server et Server.Tests : dépendance voulue, aucune pollution ILLink), `docs/legal/third-party-registry.yaml`,
  `THIRD_PARTY_COMPONENTS.md`.
- **Non touchés** : `core.js`, `app.css`, `index.html`, `ServerApp.cs`, `WorkspaceStore.cs`, `SignatureManager.slnx`.
  La planification démarre depuis `MapDirectoryApi` (durée de vie de l'application), sans toucher `ServerApp.Build`.

Notes pour la fusion : les fichiers JSON existants restent lisibles (nouveaux champs facultatifs). Le chantier E peut
utiliser `source`/`enabled` pour « pourquoi cette personne reçoit cette signature » ; le chantier B (mode strict par
groupe) profite des groupes imbriqués de l'AD sans rien changer. Le chantier A doit couvrir les nouvelles routes
`/api/directory/*` par l'authentification administrateur, et inclure `secrets/` dans la sauvegarde (fichier chiffré).

## 9. Paragraphe pour le CHANGELOG

```markdown
### Ajouté (2026-11-19) — lot 1, chantier D : annuaire et Active Directory
- Console, écran **Annuaire** : recherche et filtres (type, état, origine, groupe), **ajout, modification,
  désactivation et suppression** d'une personne (tous les champs, groupes, alias, type, champs personnalisés `ext.*`) ;
  suppression refusée si la personne est citée dans une règle.
- **Import Excel/CSV avec aperçu** : « ajouter et mettre à jour » (seules les colonnes du fichier changent) ou
  « remplacer » ; détail des changements par personne, validation explicite, confirmation si changement massif ;
  **export** CSV réimportable, protégé contre les formules.
- **Synchronisation Active Directory / LDAP** (`System.DirectoryServices.Protocols`, MIT) : LDAPS, StartTLS ou
  Kerberos signé ; compte de lecture (mot de passe chiffré DPAPI, jamais renvoyé ni réutilisé pour un autre serveur)
  ou compte Windows du service ; unités d'organisation, groupe requis (imbrication comprise), filtre ; correspondance
  des attributs ; alias `proxyAddresses` ; comptes désactivés ; boîtes partagées Exchange ; bouton « Tester la
  connexion » ; aperçu puis validation ; synchronisation automatique (1 à 24 h) avec garde-fou contre les
  désactivations massives ; historique ; champs de l'AD en lecture seule. Personne sortie de l'AD : désactivée, jamais
  supprimée (T-60 à T-67).
- Tests : 52 tests (annuaire simulé, API) dont 8 contre un **OpenLDAP réel en conteneur**
  (`tools/ldap-test-server.sh`), parcours navigateur `tests/e2e/annuaire-ad.cjs`.
```

## 10. Texte pour le guide du commanditaire (français simple)

> ### L'annuaire : qui reçoit quelle signature
>
> Les signatures sont remplies avec les informations de l'**Annuaire** (menu de gauche) : nom, fonction, service,
> téléphones, groupes. Trois façons de le remplir :
>
> **1. À la main.** Cliquez sur **« Ajouter une personne »**, remplissez l'adresse e-mail et les informations, puis
> **« Ajouter »**. Pour corriger quelqu'un, cliquez sur son nom. **« Désactiver »** retire sa signature sans effacer
> sa fiche ; **« Supprimer »** l'efface (une fenêtre vous demande de confirmer).
>
> **2. Avec un fichier Excel.** Onglet **« Importer un fichier »** : téléchargez le fichier exemple, remplissez-le dans
> Excel, enregistrez-le en « CSV » puis choisissez-le. Cliquez sur **« Voir les changements »** : la console vous
> montre qui sera ajouté ou modifié, **sans rien changer**. Si tout est juste, cliquez sur **« Valider ces
> changements »**. Le bouton **« Exporter (Excel) »** donne l'annuaire actuel dans un fichier que vous pouvez modifier
> et réimporter.
>
> **3. Depuis l'Active Directory de l'entreprise** (onglet **« Active Directory »**). Votre informaticien remplit les
> réglages une seule fois et clique sur **« Tester la connexion »** : la console indique combien de personnes elle
> trouve. Ensuite **« Synchroniser maintenant »** montre les changements avant de les appliquer. La console peut aussi
> se synchroniser toute seule (par exemple toutes les 4 heures). Les informations venues de l'Active Directory
> portent la mention **« AD »** : on les modifie dans l'Active Directory, pas dans la console. Une personne qui quitte
> l'entreprise est **désactivée** (plus de signature), jamais effacée.
>
> Après un changement dans l'annuaire, cliquez sur **« Publier »** pour envoyer les nouvelles signatures aux postes.
>
> *Sur votre PC de démonstration, il n'y a pas d'Active Directory : l'onglet est visible mais le test de connexion
> indiquera que le serveur est injoignable. C'est normal.*

## 11. Procédure : brancher la console sur l'Active Directory d'un client

À faire par l'informaticien du client (15 minutes environ), sur la machine où la console est installée.

1. **Créer un compte de lecture** dans « Utilisateurs et ordinateurs Active Directory » : par exemple
   `lecture-signatures`, membre seulement de « Utilisateurs du domaine » (aucun droit d'administration : la lecture
   des attributs utiles est ouverte aux utilisateurs authentifiés par défaut 🟡), mot de passe long et unique. Si le
   compte est soumis à l'expiration du mot de passe, noter la date : la synchronisation échouera à l'expiration
   (message « mot de passe expiré »).
   *Variante sans mot de passe* : si la console tourne comme service Windows sur une machine du domaine, choisir
   « Compte Windows du service » ; le compte de la machine lit l'annuaire.
2. **Vérifier LDAPS** : le contrôleur de domaine doit avoir un certificat (autorité de certification de l'entreprise
   ou certificat acheté). Depuis la machine de la console, dans PowerShell :
   `Test-NetConnection dc1.exemple.fr -Port 636` doit répondre `TcpTestSucceeded : True`. Sinon : ouvrir le port 636
   vers le contrôleur de domaine, ou utiliser StartTLS (port 389, certificat aussi nécessaire), ou « Sans TLS » (sous
   Windows, l'échange reste chiffré par Kerberos).
   Si le certificat n'est pas reconnu par Windows, copier son empreinte SHA-256 dans « Empreinte du certificat ».
3. **Remplir l'onglet Annuaire → Active Directory** :
   - Serveur : nom du contrôleur de domaine (`dc1.exemple.fr`) ; port 636 ; protection LDAPS ;
   - Compte de lecture : `lecture-signatures@exemple.fr` ; mot de passe ;
   - Racine : `DC=exemple,DC=fr` (domaine `exemple.fr`) ;
   - Unités d'organisation : celles qui contiennent les salariés (une par ligne), par exemple
     `OU=Personnel,DC=exemple,DC=fr` ; laisser vide pour tout le domaine ;
   - Facultatif : « Seulement les membres du groupe » (ex. un groupe `Signatures` contenant les services concernés,
     groupes imbriqués compris) ;
   - Laisser cochée « Ignorer les comptes désactivés » (les boîtes partagées Exchange sont quand même reprises).
4. **« Tester la connexion »** : la console affiche le nombre de personnes et trois exemples. Corriger si besoin (les
   messages indiquent la cause : mot de passe, serveur injoignable, emplacement introuvable…).
5. **« Enregistrer les réglages »**, puis **« Synchroniser maintenant »** : vérifier l'aperçu (les personnes déjà
   saisies avec la même adresse sont reprises par l'AD), puis **« Valider ces changements »**.
6. Vérifier dans l'onglet **Personnes** (pastille « AD »), ajuster les **Règles** si les noms de groupes ont changé,
   puis **Publier**.
7. Choisir une **synchronisation automatique** (par exemple toutes les 4 heures) et enregistrer. Consulter
   l'**historique** de temps en temps : « non appliquée » signale un changement massif à valider à la main.
8. Correspondance des champs (réglages avancés) : par défaut `displayName`, `givenName`, `sn`, `title`, `department`,
   `company`, `telephoneNumber`, `mobile`, `physicalDeliveryOfficeName`, `streetAddress`, `postalCode`, `l`, `co`,
   `wWWHomePage`, adresse `mail`, alias `proxyAddresses`, identifiant `objectGUID`. Vider un attribut pour saisir ce
   champ dans la console à la place.

## 12. Questions ouvertes pour le commanditaire

- Faut-il lire directement les fichiers **`.xlsx`** (nouvelle dépendance) ou le CSV suffit-il ?
- Les clients ont-ils des AD **multi-domaines** ou des groupes d'autres domaines à prendre en compte ?
- Faut-il synchroniser la **photo** des personnes (`thumbnailPhoto`) pour les signatures ?
- Faut-il proposer **Microsoft Entra ID** (Microsoft 365) et Google Workspace dès le lot 1, ou au lot 2 (ADR-013) ?
- Le seuil de confirmation (3 personnes ou 10 % désactivées) convient-il ?
