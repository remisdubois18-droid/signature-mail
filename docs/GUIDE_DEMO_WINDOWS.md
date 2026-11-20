# Signature Manager — essayer la console sur un PC Windows

Version de démonstration locale (« mode poste »). La console ne touche **ni à votre messagerie, ni à Outlook** : tout reste sur votre PC et aucun message n'est envoyé. Seule l'étape 8, facultative, installe une signature dans votre Outlook (elle se retire en un double-clic).

## En bref : deux programmes, rien à installer

Le fichier téléchargé contient deux programmes. On les lance d'un double-clic, sans installation :

| Programme | À quoi il sert |
|---|---|
| **SignatureManager.exe** | La **console** : le site (dans votre navigateur) où l'on crée les signatures, choisit qui reçoit quoi, et essaie la passerelle. |
| **SignatureManagerAgent.exe** | Le **petit programme** qui pose la signature dans **votre Outlook** et la remet si on la modifie. Il n'y a rien à régler dedans : tout se fait depuis la console. |

Vous n'avez **jamais à taper votre adresse e-mail** : l'agent la lit dans votre Outlook.

> **Nouveau dans cette version (20 novembre) — parcours repensés pour le service communication :**
> - un **tableau de bord** qui répond à trois questions : qu'est-ce qui attend d'être publié, la dernière diffusion s'est-elle bien passée, qu'est-ce qui demande mon intervention (étape 1) ;
> - un **catalogue de modèles** qui dit qui reçoit chaque signature, une **création guidée** (points de départ) et un **éditeur** en deux volets avec aperçu toujours visible et « Annuler / Rétablir » (étape 2) ;
> - un **annuaire** avec une **fiche de consultation** par personne : sa signature, pourquoi elle la reçoit, ses postes Outlook (étape 3) ;
> - des **affectations** lisibles comme des phrases, un formulaire guidé qui explique qui recevra la signature et qui non, et la vérification d'une campagne à trois dates (étape 4) ;
> - **Publier** montre d'abord le bilan (qui change de signature, qui la perd), puis le **suivi** de la publication sur les postes (étape 7).

## 1. Récupérer le fichier

Le plus simple : utilisez le fichier **SignatureManager-win-x64.zip** que je vous envoie directement, puis **extrayez-le** (clic droit → « Extraire tout… »). Autre possibilité, quand les vérifications automatiques de GitHub tournent :

1. Ouvrez la page **Actions** du dépôt GitHub : <https://github.com/remisdubois18-droid/signature-mail/actions>.
2. Cliquez sur la dernière exécution **CI** marquée d'une coche verte.
3. En bas de la page, section **Artifacts**, téléchargez **SignatureManager-win-x64**.
4. Ouvrez le fichier `.zip` téléchargé et **extrayez-le** : clic droit → « Extraire tout… ».

## 2. Lancer

1. Double-cliquez sur **SignatureManager.exe**.
2. Windows peut afficher « Windows a protégé votre ordinateur », car le programme n'est pas encore signé numériquement. Cliquez sur **Informations complémentaires**, puis sur **Exécuter quand même**.
3. Une fenêtre noire s'ouvre et votre navigateur affiche la console. Si le navigateur ne s'ouvre pas, copiez l'adresse affichée dans la fenêtre noire, par exemple `http://127.0.0.1:5080`.
4. Pour arrêter, fermez la fenêtre noire.

La console n'est accessible que depuis votre PC : elle n'écoute que l'adresse locale `127.0.0.1`.

L'outil démarre avec une société fictive, « Exemple SA » : 7 personnes, 3 modèles de signature et 4 règles.

## 3. Parcours de test conseillé (45 minutes)

Chaque étape indique ce que vous devez voir. Si ce n'est pas le cas, faites une capture d'écran. Les étapes sont indépendantes : **pour voir tout de suite votre signature dans Outlook, allez directement à l'étape 8.**

> **Vous aviez déjà essayé une version précédente ?** Le programme reprend vos anciennes données. Pour retrouver exactement les résultats décrits ci-dessous, fermez la fenêtre noire, supprimez le dossier `%LOCALAPPDATA%\SignatureManager\poste` (collez ce chemin dans la barre d'adresse de l'Explorateur), puis relancez.

**Étape 1 — Se repérer : le tableau de bord**
- Trois cases répondent aux trois questions du jour : **À publier** (ce que vous avez modifié et pas encore envoyé aux PC), **Dernière diffusion** (la dernière version et combien de PC l'ont reçue) et **À traiter** (les points qui demandent une action ; chaque nombre ouvre la liste). S'il n'y a rien, une phrase le dit.
- En haut à droite, la pastille (« Modifications non publiées », « Tout est publié ») se clique : elle ouvre le bilan avant publication.
- Le **menu à gauche** : Tableau de bord, Modèles de signature, Affectations, Qui reçoit quoi, Annuaire, Publications, Postes Outlook, Paramètres.
- Chaque écran a un titre court ; les explications sont repliées dans **« ? Comment ça marche ? »**, et les actions secondaires dans le menu **⋯** (ou « Plus »). Rien n'a été retiré : au pire, c'est un clic de plus.
- Quand un lien vous emmène vers un autre écran (par exemple « 3 bénéficiaires »), un bouton **« Retour : … »** apparaît en haut à gauche : il vous ramène exactement où vous étiez.

**Étape 2 — Créer une signature** (menu **Modèles de signature**)
1. Chaque carte montre la signature et **qui la reçoit** (« Reçu par 79 personnes » : cliquez pour voir les noms) ; un état n'apparaît que s'il y a quelque chose à publier. Le menu **⋯** propose affecter, voir l'affectation, renommer, dupliquer, supprimer.
2. **Créer un modèle** : choisissez un point de départ (institutionnelle avec logo, compacte, avec bannière, vierge), donnez un nom, **Continuer**. Rien n'est créé tant que vous n'avez pas cliqué sur **Enregistrer** : si vous fermez, aucun modèle vide n'apparaît.
3. À gauche, le **contenu** : cliquez sur un bloc (Logo, Identité, Coordonnées, Bannière…) pour ouvrir ses réglages (ses boutons monter, descendre, dupliquer, supprimer apparaissent alors) ; **+ Ajouter un bloc** ouvre la liste des blocs. À droite, l'**aperçu** reste visible : dans « Aperçu pour », tapez un nom de l'annuaire ou choisissez un profil d'essai (nom long, sans téléphone, boîte partagée). Une ligne vide est masquée (« Lignes masquées » le détaille).
4. **Annuler / Rétablir** (ou Ctrl+Z / Ctrl+Y) en haut. La police et les couleurs sont dans « Nom, police et couleurs » ; tailles, lien et conditions dans « Plus d'options » de chaque bloc ; le HTML dans « Réglages avancés ». « Utilisé par … personnes · Détails » montre qui est concerné.
5. **Enregistrer** (ou Ctrl+S), puis **Affecter cette signature** pour choisir qui la reçoit. Les PC ne voient rien avant **Publier**.
6. **Garder la signature de chacun et n'ajouter qu'une bannière ou un logo** : en haut de l'éditeur, choisissez **Complément sous la signature de chacun** (au lieu de « Signature complète ») (ou le point de départ « Bannière sous la signature de chacun »). Chaque personne garde la signature qu'elle a écrite elle-même dans Outlook (nom, fonction, adresse) : l'outil ajoute seulement vos blocs dessous. Pour **retirer l'ancien logo** que chacun avait recopié, déposez son fichier dans « Images à retirer » : le poste l'enlève quand il le reconnaît, sans toucher au texte. L'aperçu montre un cadre gris à la place de la signature personnelle.

**Étape 3 — L'annuaire** (menu **Annuaire**)
1. Cherchez une personne ; les autres filtres sont dans **Filtres**. Cliquez sur un nom : la **fiche** montre ses informations principales (le reste dans « Plus d'informations »), l'aperçu de **sa** signature, **pourquoi** elle la reçoit (avec des liens vers le modèle et l'affectation), et une ligne sur ses **postes Outlook** (« À jour sur son poste Outlook » ; le tableau des postes est dans « Détails »).
2. **Modifier** ouvre le formulaire (les champs rares sont dans « Plus d'informations »). Les groupes se choisissent dans une liste avec recherche. Désactiver et supprimer sont dans **⋯ Plus** de la fiche.
3. **⋯ Plus → Importer un fichier** : l'aperçu montre tout avant de valider ; les compteurs (ajouts, modifications, désactivations, erreurs) se cliquent pour voir les noms. L'export Excel est dans le même menu.
4. **⋯ Plus → Active Directory** : chez un client uniquement. *Sur votre PC, le test indiquera que le serveur est injoignable, c'est normal.*

**Étape 4 — Choisir qui reçoit quelle signature** (menu **Affectations**)
1. Chaque ligne se lit comme une phrase : « Le groupe Ventes reçoit Équipe commerciale. », avec son numéro et le nombre de bénéficiaires (cliquable). La première affectation de la liste qui concerne une personne décide (le « ? » sous le titre l'explique).
2. **Nouvelle affectation** : 1) la signature, 2) pour qui (tout le monde, un groupe, une personne), 3) une période si c'est une campagne, 4) des exceptions, 5) le nom (priorité et verrouillage dans « Réglages avancés »). À droite, la **vérification** dit d'abord combien de personnes la recevront, puis **pourquoi les autres non** (exception, autre affectation prioritaire, personne désactivée) ; les listes de noms se déplient.
3. Pour une campagne, **Vérifier 3 dates** (à côté des dates) montre la veille, le premier jour et le lendemain de la fin : la signature habituelle revient toute seule.
4. **Changer l'ordre** : les poignées et les flèches ↑ ↓ apparaissent ; la console montre qui change de signature **avant** que vous validiez.

**Étape 5 — Vérifier** (menu **Qui reçoit quoi**)
- Tapez un nom ; **Filtres** permet de choisir une signature, une affectation ou une date. Cliquez sur une personne : l'aperçu, et « Pourquoi cette signature ? » à déplier.

**Étape 6 — Vos informations** (menu **Paramètres**)
- Indiquez le nom de votre organisation et les **informations par défaut** (société, standard, site web, adresse) : elles complètent la signature des personnes dont la fiche est incomplète. **Enregistrer**.

**Étape 7 — Publier, suivre, revenir en arrière** (bouton **Publier**, menu **Publications**)
1. Cliquez sur **Publier**. Si vous étiez en train de modifier quelque chose, la console propose d'abord de l'enregistrer.
2. Le **bilan** s'affiche : ce qui a été modifié, les adresses qui **changent** de signature, celles qui vont la **perdre** (toujours visibles, nom par nom), et un exemple **avant / après**. Confirmez avec **Publier la version …**. Si un collègue a modifié quelque chose entre-temps, le bilan est actualisé avant que vous confirmiez.
3. Vous arrivez sur le **suivi** : « Version 2 publiée aujourd'hui à 10 h 42 », puis « Version 2 signalée par … postes sur … connus » et la liste des PC qui ne l'ont pas encore signalée.
4. Menu **Publications** : l'historique ; sur une version, le menu **⋯ → « Revenir à cette version »** montre d'abord ce qui serait réappliqué avec l'annuaire d'aujourd'hui (y compris les personnes arrivées depuis), puis republie sous un **nouveau numéro**.

**Étape 8 — Votre signature dans votre Outlook** (Outlook « classique » : celui qui a le menu **Fichier** en haut à gauche, comme votre Office 2019)

Ce que vous allez voir : votre nom, avec le modèle « Signature classique » (et votre logo si vous l'avez ajouté à l'étape 2), en bas de chaque nouveau message dans Outlook. Votre signature actuelle n'est **pas effacée**.

1. La console est ouverte. Cliquez sur **Postes Outlook** dans le menu de gauche. Un encadré **« Essayer dans votre Outlook »** affiche 3 étapes ; il se met à jour tout seul (une fois l'essai fait, il reste en haut, replié).
2. Ouvrez le dossier où se trouve SignatureManager.exe et double-cliquez sur **SignatureManagerAgent.exe** (même avertissement Windows qu'au début : « Informations complémentaires » puis « Exécuter quand même »). Une deuxième fenêtre noire s'ouvre : **laissez-la ouverte** (vous pouvez la réduire).
   → Dans la console, l'étape 1 devient verte (« Agent connecté ») et **votre adresse e-mail apparaît toute seule**.
3. Étape 2 de l'encadré : tapez **votre nom et prénom** (la fonction, la société et le téléphone sont facultatifs), puis cliquez sur **Installer dans mon Outlook**.
   → Une dizaine de secondes plus tard, l'encadré affiche **« Signature installée dans votre Outlook »**.
4. **Fermez complètement Outlook, puis rouvrez-le.** Cliquez sur **Nouveau message** : votre signature est en bas. Elle est aussi utilisée quand vous répondez à un message.
5. Facultatif — vérifier qu'elle est protégée : dans Outlook, **Fichier → Options → Courrier → Signatures**, modifiez « Signature Manager » et enregistrez. Quelques secondes plus tard, la fenêtre de l'agent indique « remise en place » : un nouveau message montre de nouveau la bonne signature.
6. Facultatif — changer la signature : modifiez le modèle dans **Modèles de signature** (par exemple la couleur), **publiez**, revenez dans **Postes Outlook** et cliquez de nouveau sur **Installer dans mon Outlook**, puis rouvrez Outlook.
7. Facultatif — **imposer la signature** : sous « Signature installée », cochez **Mode strict**, puis fermez et rouvrez Outlook.
   - Vos autres signatures disparaissent de la liste d'Outlook : on ne peut plus choisir l'ancienne. Elles ne sont **pas effacées** : elles sont mises de côté et reviennent quand vous décochez la case ou retirez l'agent.
   - **Contrôle à l'envoi** : la fenêtre de l'agent affiche « Contrôle à l'envoi actif ». Écrivez un message, **effacez la signature**, envoyez-vous-le : le message reçu contient la signature, et la fenêtre de l'agent indique « la signature avait été effacée, elle a été remise ». L'agent doit tourner : fenêtre ouverte, ou agent installé (point 8).
   - Si Outlook affiche un avertissement du type « Un programme tente d'accéder à des informations… », c'est l'agent qui lit le message au moment de l'envoi : choisissez **Autoriser**. (Cet avertissement n'apparaît normalement pas quand l'antivirus de Windows est à jour.)

> **Et sur un téléphone ou sur le web ?** L'agent ne protège que l'Outlook du PC où il tourne. Pour tous les appareils, c'est la **passerelle** (sur un serveur) qui remet la signature à l'envoi, y compris l'ancienne signature choisie dans Outlook ou tapée à la main. Pour le voir : **Paramètres → Outils → Tester la passerelle de messagerie**, situation **« Ancienne signature choisie dans Outlook »**.

8. Facultatif — **agent installé « pour de vrai »** : double-cliquez sur **Installer l'agent** (dans le même dossier). L'agent démarre alors tout seul à chaque ouverture de session Windows, **sans fenêtre**, et redémarre dans les 5 minutes s'il est arrêté. Aucun droit d'administrateur n'est demandé. Vous pouvez fermer la fenêtre noire de l'agent : il continue en arrière-plan (un double-clic sur SignatureManagerAgent.exe montre alors ce qu'il a fait récemment).

**Pour tout remettre comme avant** : double-cliquez sur **Retirer la signature Outlook** (dans le même dossier). Il arrête l'agent, retire son démarrage automatique et la signature, remet vos autres signatures et vos réglages d'origine. Fermez et rouvrez Outlook.

**Si ça ne marche pas** :

| Ce que vous voyez | Que faire |
|---|---|
| L'étape 1 reste « En attente de l'agent » | Vérifiez que la fenêtre noire de l'agent est ouverte et lisez son dernier message : il dit quoi faire. |
| « Outlook classique est introuvable » | Vous utilisez peut-être le **nouvel Outlook** (interrupteur « Nouvel Outlook » en haut à droite) : il n'est pas encore pris en charge. Désactivez l'interrupteur pour revenir à Outlook classique. |
| « Contrôle à l'envoi indisponible » dans la fenêtre de l'agent | Envoyez-moi le message affiché (avec son code) : c'est une information sur votre version d'Outlook. Le reste (signature installée, mode strict) fonctionne quand même. |
| La signature n'apparaît pas dans Outlook | Outlook doit être **complètement** fermé puis rouvert (vérifiez qu'il n'est pas resté ouvert en bas à droite de l'écran). Sinon, double-cliquez sur **Diagnostic agent** et envoyez-moi le fichier `diagnostic-agent.txt` créé dans le dossier (il ne contient ni mot de passe ni message). |

**L'écran Postes pour un parc** : chaque PC équipé de l'agent y apparaît (il donne des nouvelles environ une fois par minute). Une ligne résume le parc ; **« À traiter »** n'apparaît que s'il y a un problème (PC sans nouvelles, version en retard, compte absent de l'annuaire…) : cliquez sur une alerte pour filtrer. Cliquez sur le nom d'un PC pour sa fiche (informations techniques, historique et retrait sont repliés en bas). En bas de l'écran, **Réglages des postes** (replié) : délai d'alerte, et **mode strict par groupe** (par exemple « Direction : imposé »).

**Étape 9 (facultatif) — Tester la passerelle** (menu **Paramètres** → Outils → **Tester la passerelle de messagerie**, pour le lot 2) : c'est le vrai moteur de la passerelle sur votre PC. À gauche, le message tel que l'utilisateur l'écrit ; à droite, ce que reçoit le destinataire. Essayez les situations « Signature modifiée à la main » (rétablie), « Ancienne signature choisie dans Outlook » et « Signature tapée à la main » (remplacées), « Réponse à un client » (signature au-dessus de l'historique), « Message signé numériquement » (jamais modifié).

## 4. Ce qui n'est pas testable sur le PC

- La **passerelle elle-même** s'installe sur un serveur Linux chez le client ; elle est testée automatiquement de notre côté (vrai serveur de messagerie, signatures DKIM vérifiées). L'écran « Tester la passerelle » utilise le même moteur, sans le serveur de messagerie : le sceau DKIM et le code secret de la messagerie n'y sont pas simulés.
- Le nouvel Outlook, Gmail et les téléphones viendront avec les autres connecteurs (l'agent couvre l'Outlook classique pour Windows).

## 5. Où sont vos données ?

Dans `%LOCALAPPDATA%\SignatureManager\poste`. Pour **repartir de zéro** (données fictives d'origine), fermez le programme puis supprimez ce dossier. L'agent Outlook de ce PC reconnaît tout seul la console « neuve » au démarrage suivant (message « Nouvelle console détectée sur ce PC ») et applique ses publications : rien à réinstaller.

## 6. En cas de problème

| Symptôme | Que faire |
|---|---|
| Rien ne s'ouvre | Vérifiez que vous avez bien extrait le zip, et non lancé le programme depuis l'intérieur du zip. |
| Le navigateur affiche « Hôte non autorisé » | Utilisez exactement l'adresse indiquée dans la fenêtre noire (`127.0.0.1`). |
| L'antivirus bloque le programme | Le programme n'est pas encore signé numériquement (prévu avant toute diffusion). Autorisez-le pour l'essai, ou attendez la version signée. |
| « Corrigez d'abord ces erreurs » dans Tester la passerelle | Une règle ou un modèle contient une erreur : corrigez-la dans **Affectations** ou **Modèles de signature** (le message indique laquelle). |
| Une version plus ancienne s'ouvre | Fermez toutes les fenêtres noires, puis relancez le nouveau fichier. |

Envoyez-moi une capture d'écran et une description de ce que vous attendiez.
