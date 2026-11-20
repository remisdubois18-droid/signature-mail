# Signature Manager — essayer la console sur un PC Windows

Version de démonstration locale (« mode poste »). La console ne touche **ni à votre messagerie, ni à Outlook** : tout reste sur votre PC et aucun message n'est envoyé. Seule l'étape 8, facultative, installe une signature dans votre Outlook (elle se retire en un double-clic).

## En bref : deux programmes, rien à installer

Le fichier téléchargé contient deux programmes. On les lance d'un double-clic, sans installation :

| Programme | À quoi il sert |
|---|---|
| **SignatureManager.exe** | La **console** : le site (dans votre navigateur) où l'on crée les signatures, choisit qui reçoit quoi, et essaie la passerelle. |
| **SignatureManagerAgent.exe** | Le **petit programme** qui pose la signature dans **votre Outlook** et la remet si on la modifie. Il n'y a rien à régler dedans : tout se fait depuis la console. |

Vous n'avez **jamais à taper votre adresse e-mail** : l'agent la lit dans votre Outlook.

> **Nouveau dans cette version (lot 1, 19 novembre)** — la console a été entièrement repensée :
> - un **tableau de bord** à l'ouverture, un menu par sections, l'état « publié / modifications non publiées » toujours visible (étape 1) ;
> - un **éditeur de signatures** plus complet : logo à gauche et texte à droite, bannière, réseaux sociaux, lignes affichées seulement pour certaines personnes, aperçu ordinateur / téléphone (étape 2) ;
> - un **annuaire** modifiable à la main, l'import Excel avec aperçu, et la **synchronisation Active Directory** (étape 3) ;
> - des **règles** plus claires (exceptions, « pour qui », « pourquoi cette signature ») et le **retour arrière** d'une publication (étapes 4, 5 et 7) ;
> - un écran **Postes** pour suivre tous les PC, avec alertes et mode strict par groupe (étape 8) ;
> - la **console partagée** pour un client (installée une fois sur un serveur, avec identifiants) : décrite dans le guide d'installation client, pas nécessaire pour cet essai.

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
- À l'ouverture, vous arrivez sur le **tableau de bord**. En haut, une carte orange « Rien n'est encore publié ». Dessous : le nombre de personnes, de modèles, de règles et de postes à jour, les **alertes**, les **signatures temporaires** à venir et la liste **« Premiers pas »**, qui se coche toute seule au fur et à mesure.
- Le **menu à gauche** regroupe les écrans : *Signatures* (Modèles, Règles, Qui reçoit quoi), *Personnes* (Annuaire), *Diffusion* (Postes, Publications) et *Administration* (Paramètres, Tester la passerelle).
- En haut à droite, la **pastille** dit si tout est publié, et le bouton **Publier** envoie les signatures aux PC.

**Étape 2 — Modifier une signature** (menu **Modèles**)
1. Chaque carte montre à quoi ressemble la signature et **qui la reçoit**. Cliquez sur **Modifier** sous « Signature classique ».
2. À droite, l'**aperçu** montre la signature exacte qui sera envoyée. Choisissez une personne dans « Pour : », et essayez les onglets **Ordinateur**, **Téléphone** et **Version texte**.
3. À gauche, la signature est faite de **blocs**. Cliquez sur un bloc pour l'ouvrir. Pour changer l'ordre, faites glisser la poignée **⠿** (ou cliquez dessus puis utilisez les flèches du clavier). Les boutons à droite d'un bloc le **dupliquent** (⧉) ou le **suppriment** (✕) ; « Annuler la suppression » le remet.
4. **Logo à gauche, texte à droite** : en bas, dans « Ajouter un bloc », cliquez sur **Colonnes**. Dans la colonne 1, ajoutez « Image / logo » et choisissez votre logo sur le PC ; donnez une largeur à la colonne 1 (par exemple 110). Vous pouvez faire glisser des blocs d'une colonne à l'autre.
5. **Une ligne seulement pour certaines personnes** : ouvrez un bloc, dans « Affichage » choisissez **Afficher seulement si…** puis « Service » « vaut » « Ventes ». La console indique si le bloc est affiché ou masqué pour la personne de l'aperçu.
6. **Bannière** et **Réseaux sociaux** : deux nouveaux blocs (image cliquable de campagne, liens vers vos pages).
7. Cliquez sur **Enregistrer** (ou Ctrl+S). Les PC ne voient le changement qu'après **Publier**. Dans la liste des modèles : **Dupliquer**, **Renommer**, **Supprimer** (refusé, avec explication, si une règle utilise le modèle). L'onglet **Expert (HTML)** reste disponible pour modifier le code directement.

**Étape 3 — L'annuaire** (menu **Annuaire**)
1. **Ajouter une personne** : remplissez l'adresse et les informations, puis « Ajouter ». Cliquez sur un nom pour le corriger ; « Désactiver » retire sa signature sans effacer sa fiche ; la croix rouge la supprime (après confirmation).
2. **Import Excel** (onglet « Importer un fichier ») : téléchargez le fichier exemple, remplissez-le dans Excel, enregistrez-le en CSV et choisissez-le. **« Voir les changements »** montre qui sera ajouté ou modifié **sans rien changer** ; « Valider ces changements » applique. « Exporter (Excel) » donne l'annuaire actuel.
3. **Active Directory** (onglet du même nom) : chez un client, son informaticien y remplit les réglages une fois et clique sur « Tester la connexion ». *Sur votre PC, il n'y a pas d'Active Directory : le test indiquera que le serveur est injoignable, c'est normal.*

**Étape 4 — Choisir qui reçoit quelle signature** (menu **Règles**)
1. Les règles sont lues **de haut en bas** : la première qui concerne une personne décide ; « Tous les utilisateurs » reste en bas. Sous chaque règle, « → 2 personnes » : cliquez pour voir les noms.
2. **Une signature pour une seule personne** : « + Ajouter une règle », « Pour qui » **Une personne** → **Emma Petit**, « Signature » **Équipe commerciale**, puis **Enregistrer les règles**.
3. **Une exception** : sur la règle « Équipe commerciale », « Détails », choisissez « Une personne » → David Nguyen, « Ajouter l'exception » : David garde la signature normale.
4. **Une signature temporaire** : une règle avec une **période** (date de début dans 2 jours, fin dans 4 jours). Elle s'applique et se retire toute seule aux bonnes dates, sans republier ; le tableau de bord l'affiche dans « Signatures temporaires ».

**Étape 5 — Vérifier** (menu **Qui reçoit quoi**)
- Tapez un nom ou choisissez une signature pour filtrer. Cliquez sur une personne : sous l'aperçu, **« Pourquoi cette signature ? »** explique quelle règle s'applique et pourquoi. « Exporter (Excel) » enregistre la liste.

**Étape 6 — Vos informations** (menu **Paramètres**)
- Indiquez le nom de votre organisation et les **informations par défaut** (société, standard, site web, adresse) : elles complètent la signature des personnes dont la fiche est incomplète. **Enregistrer**.

**Étape 7 — Publier, et revenir en arrière** (bouton **Publier**, menu **Publications**)
1. La pastille en haut est orange (« Modifications non publiées ») et un bandeau le rappelle. Cliquez sur **Publier** : une fenêtre résume ce qui a changé ; confirmez.
2. Menu **Publications** : chaque version dit **ce qui a changé** depuis la précédente, et « Postes par version » combien de PC l'ont reçue. **« Revenir à cette version »** republie une version précédente sous un **nouveau numéro** : rien n'est effacé, on peut revenir encore.
3. Chaque version garde aussi son **kit passerelle** (pour le lot 2).

**Étape 8 — Votre signature dans votre Outlook** (Outlook « classique » : celui qui a le menu **Fichier** en haut à gauche, comme votre Office 2019)

Ce que vous allez voir : votre nom, avec le modèle « Signature classique » (et votre logo si vous l'avez ajouté à l'étape 2), en bas de chaque nouveau message dans Outlook. Votre signature actuelle n'est **pas effacée**.

1. La console est ouverte. Cliquez sur **Postes (Outlook)** dans le menu de gauche. Un encadré **« Essayer dans votre Outlook »** affiche 3 étapes ; il se met à jour tout seul.
2. Ouvrez le dossier où se trouve SignatureManager.exe et double-cliquez sur **SignatureManagerAgent.exe** (même avertissement Windows qu'au début : « Informations complémentaires » puis « Exécuter quand même »). Une deuxième fenêtre noire s'ouvre : **laissez-la ouverte** (vous pouvez la réduire).
   → Dans la console, l'étape 1 devient verte (« Agent connecté ») et **votre adresse e-mail apparaît toute seule**.
3. Étape 2 de l'encadré : tapez **votre nom et prénom** (la fonction, la société et le téléphone sont facultatifs), puis cliquez sur **Installer dans mon Outlook**.
   → Une dizaine de secondes plus tard, l'encadré affiche **« Signature installée dans votre Outlook »**.
4. **Fermez complètement Outlook, puis rouvrez-le.** Cliquez sur **Nouveau message** : votre signature est en bas. Elle est aussi utilisée quand vous répondez à un message.
5. Facultatif — vérifier qu'elle est protégée : dans Outlook, **Fichier → Options → Courrier → Signatures**, modifiez « Signature Manager » et enregistrez. Quelques secondes plus tard, la fenêtre de l'agent indique « remise en place » : un nouveau message montre de nouveau la bonne signature.
6. Facultatif — changer la signature : modifiez le modèle dans **Modèles** (par exemple la couleur), revenez dans **Postes (Outlook)** et cliquez de nouveau sur **Installer dans mon Outlook**, puis rouvrez Outlook.
7. Facultatif — **imposer la signature** : sous « Signature installée », cochez **Mode strict**, puis fermez et rouvrez Outlook.
   - Vos autres signatures disparaissent de la liste d'Outlook : on ne peut plus choisir l'ancienne. Elles ne sont **pas effacées** : elles sont mises de côté et reviennent quand vous décochez la case ou retirez l'agent.
   - **Contrôle à l'envoi** : la fenêtre de l'agent affiche « Contrôle à l'envoi actif ». Écrivez un message, **effacez la signature**, envoyez-vous-le : le message reçu contient la signature, et la fenêtre de l'agent indique « la signature avait été effacée, elle a été remise ». L'agent doit tourner : fenêtre ouverte, ou agent installé (point 8).
   - Si Outlook affiche un avertissement du type « Un programme tente d'accéder à des informations… », c'est l'agent qui lit le message au moment de l'envoi : choisissez **Autoriser**. (Cet avertissement n'apparaît normalement pas quand l'antivirus de Windows est à jour.)

> **Et sur un téléphone ou sur le web ?** L'agent ne protège que l'Outlook du PC où il tourne. Pour tous les appareils, c'est la **passerelle** (sur un serveur) qui remet la signature à l'envoi, y compris l'ancienne signature choisie dans Outlook ou tapée à la main. Pour le voir : **Tester la passerelle**, situation **« Ancienne signature choisie dans Outlook »**.

8. Facultatif — **agent installé « pour de vrai »** : double-cliquez sur **Installer l'agent** (dans le même dossier). L'agent démarre alors tout seul à chaque ouverture de session Windows, **sans fenêtre**, et redémarre dans les 5 minutes s'il est arrêté. Aucun droit d'administrateur n'est demandé. Vous pouvez fermer la fenêtre noire de l'agent : il continue en arrière-plan (un double-clic sur SignatureManagerAgent.exe montre alors ce qu'il a fait récemment).

**Pour tout remettre comme avant** : double-cliquez sur **Retirer la signature Outlook** (dans le même dossier). Il arrête l'agent, retire son démarrage automatique et la signature, remet vos autres signatures et vos réglages d'origine. Fermez et rouvrez Outlook.

**Si ça ne marche pas** :

| Ce que vous voyez | Que faire |
|---|---|
| L'étape 1 reste « En attente de l'agent » | Vérifiez que la fenêtre noire de l'agent est ouverte et lisez son dernier message : il dit quoi faire. |
| « Outlook classique est introuvable » | Vous utilisez peut-être le **nouvel Outlook** (interrupteur « Nouvel Outlook » en haut à droite) : il n'est pas encore pris en charge. Désactivez l'interrupteur pour revenir à Outlook classique. |
| « Contrôle à l'envoi indisponible » dans la fenêtre de l'agent | Envoyez-moi le message affiché (avec son code) : c'est une information sur votre version d'Outlook. Le reste (signature installée, mode strict) fonctionne quand même. |
| La signature n'apparaît pas dans Outlook | Outlook doit être **complètement** fermé puis rouvert (vérifiez qu'il n'est pas resté ouvert en bas à droite de l'écran). Sinon, double-cliquez sur **Diagnostic agent** et envoyez-moi le fichier `diagnostic-agent.txt` créé dans le dossier (il ne contient ni mot de passe ni message). |

**L'écran Postes pour un parc** : chaque PC équipé de l'agent y apparaît (il donne des nouvelles environ une fois par minute). En haut, **« À traiter »** liste ce qui demande votre attention (PC sans nouvelles, version en retard, compte absent de l'annuaire…) ; cliquez sur une alerte pour filtrer. Cliquez sur le nom d'un PC pour sa fiche. En bas, **Réglages des postes** : délai d'alerte, et **mode strict par groupe** (par exemple « Direction : imposé »).

**Étape 9 (facultatif) — Tester la passerelle** (menu Administration → **Tester la passerelle**, pour le lot 2) : c'est le vrai moteur de la passerelle sur votre PC. À gauche, le message tel que l'utilisateur l'écrit ; à droite, ce que reçoit le destinataire. Essayez les situations « Signature modifiée à la main » (rétablie), « Ancienne signature choisie dans Outlook » et « Signature tapée à la main » (remplacées), « Réponse à un client » (signature au-dessus de l'historique), « Message signé numériquement » (jamais modifié).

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
| « Corrigez d'abord ces erreurs » dans Tester la passerelle | Une règle ou un modèle contient une erreur : corrigez-la dans **Règles** ou **Modèles** (le message indique laquelle). |
| Une version plus ancienne s'ouvre | Fermez toutes les fenêtres noires, puis relancez le nouveau fichier. |

Envoyez-moi une capture d'écran et une description de ce que vous attendiez.
