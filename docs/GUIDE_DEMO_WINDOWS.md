# Signature Manager — essayer la console sur un PC Windows

Version de démonstration locale (« mode poste »). La console ne touche **ni à votre messagerie, ni à Outlook** : tout reste sur votre PC et aucun message n'est envoyé. Seule l'étape 8, facultative, installe une signature dans votre Outlook (elle se retire en un double-clic).

## En bref : deux programmes, deux double-clics

Le fichier téléchargé contient deux programmes. Pour les utiliser comme des applications ordinaires (menu Démarrer, sans fenêtre noire, démarrage automatique) : double-cliquez sur **Installer la console sur ce PC**, puis sur **Installer l'agent** (aucun droit d'administrateur ; voir « 2. Lancer »). On peut aussi les lancer d'un double-clic, sans rien installer :

| Programme | À quoi il sert |
|---|---|
| **SignatureManager.exe** | La **console** : le site (dans votre navigateur) où l'on crée les signatures, choisit qui reçoit quoi, et essaie la passerelle. |
| **SignatureManagerAgent.exe** | Le **petit programme** qui pose la signature dans **votre Outlook** et la remet si on la modifie. Il n'y a rien à régler dedans : tout se fait depuis la console. |

Vous n'avez **jamais à taper votre adresse e-mail** : l'agent la lit dans votre Outlook.

> **Nouveau dans cette version (20 novembre) — console refaite pour agir d'abord :**
> - l'accueil demande **« Que souhaitez-vous faire ? »** : ajouter une bannière, créer ou modifier une signature, retirer ou remplacer une image, choisir qui reçoit une signature, voir la signature d'une personne (étape 1) ;
> - **Ajouter une bannière** est un parcours continu : l'image, qui la reçoit, quand, un bilan en français, puis « Enregistrer pour plus tard » ou « Confirmer l'envoi aux PC » (étape 2) ;
> - une bannière s'ajoute **sous la signature de chacun sans la remplacer** ; un **brouillon** ne part jamais aux PC tant que vous ne le confirmez pas, même si un collègue envoie les siens ;
> - les mots de l'outil ont changé : « Signatures et bannières », « Destinataires et périodes », « Personnes et services », « Envois aux PC », « PC équipés », « Réglages ».

## 1. Récupérer le fichier

Le plus simple : utilisez le fichier **SignatureManager-win-x64.zip** que je vous envoie directement, puis **extrayez-le** (clic droit → « Extraire tout… »). Autre possibilité, quand les vérifications automatiques de GitHub tournent :

1. Ouvrez la page **Actions** du dépôt GitHub : <https://github.com/remisdubois18-droid/signature-mail/actions>.
2. Cliquez sur la dernière exécution **CI** marquée d'une coche verte.
3. En bas de la page, section **Artifacts**, téléchargez **SignatureManager-win-x64**.
4. Ouvrez le fichier `.zip` téléchargé et **extrayez-le** : clic droit → « Extraire tout… ».

## 2. Lancer

**Comme une application (conseillé)** :
1. Double-cliquez sur **Installer la console sur ce PC** (même avertissement Windows que ci-dessous). La console s'ouvre dans votre navigateur ; la fenêtre noire d'installation se ferme toute seule (la fermer n'arrête rien) : la console tourne **sans fenêtre**, en arrière-plan.
2. Double-cliquez sur **Installer l'agent**.
3. Désormais, tout est dans le **menu Démarrer** : **« Signature Manager (console) »** ouvre la console dans le navigateur (elle démarre toute seule si besoin), **« Mes coordonnées (signature) »** ouvre la fenêtre de l'étape 8 bis. Les deux programmes démarrent tout seuls à chaque ouverture de session, sans fenêtre noire. Vos données sont les mêmes qu'en lançant SignatureManager.exe à la main.
4. **À côté de l'horloge** (en bas à droite) : l'icône de l'agent, une enveloppe bleue avec un stylo. Clic droit : **« Mes coordonnées… »** (aussi au double-clic), **« Ouvrir la console de signatures »**, et en gris où en est votre signature (« Signature à jour (envoi n° 3) », « Console injoignable : nouvel essai dans 1 minute », « Aucun compte Outlook trouvé »…). Windows range souvent les nouvelles icônes derrière la flèche **« ^ »** : cliquez dessus et faites glisser l'enveloppe sur la barre des tâches pour la garder visible (ou : clic droit sur la barre des tâches → « Paramètres de la barre des tâches » → « Autres icônes… » → activez « Signature Manager (agent) »).

**Sans rien installer** (essai rapide) :
1. Double-cliquez sur **SignatureManager.exe**.
2. Windows peut afficher « Windows a protégé votre ordinateur », car le programme n'est pas encore signé numériquement. Cliquez sur **Informations complémentaires**, puis sur **Exécuter quand même**.
3. La console démarre **en arrière-plan, sans fenêtre** (rien à fermer par erreur) et votre navigateur l'affiche. Si le navigateur ne s'ouvre pas, tapez `http://127.0.0.1:5080`. Fermer le navigateur n'arrête pas la console : double-cliquez de nouveau pour la rouvrir.
4. Elle s'arrête à la fermeture de la session Windows (installée, elle redémarre toute seule). Pour un diagnostic seulement : `SignatureManager.exe --fenetre` ouvre l'ancienne fenêtre de messages (la fermer arrête la console).

La console n'est accessible que depuis votre PC : elle n'écoute que l'adresse locale `127.0.0.1`.

L'outil démarre avec une société fictive, « Exemple SA » : 7 personnes, 3 modèles de signature et 4 règles.

## 3. Parcours de test conseillé (45 minutes)

Chaque étape indique ce que vous devez voir. Si ce n'est pas le cas, faites une capture d'écran. Les étapes sont indépendantes : **pour voir tout de suite votre signature dans Outlook, allez directement à l'étape 8.**

> **Vous aviez déjà essayé une version précédente ?** Le programme reprend vos anciennes données. Pour retrouver exactement les résultats décrits ci-dessous, fermez la session Windows (ou « Retirer la signature Outlook »), supprimez le dossier `%LOCALAPPDATA%\SignatureManager\poste` (collez ce chemin dans la barre d'adresse de l'Explorateur), puis relancez.

**Étape 1 — L'accueil : par où commencer**
- En haut, **« Que souhaitez-vous faire ? »** : le grand bouton bleu **Ajouter une bannière**, et à côté **Créer ou modifier une signature**, **Retirer ou remplacer une image**, **Choisir qui reçoit une signature**.
- **Voir la signature d'une personne** : tapez un nom, une adresse ou un service, puis Entrée : sa fiche s'ouvre.
- **En cours** : les brouillons à reprendre, ce qui est prêt à partir, les campagnes programmées ou en place, chacun avec le bon bouton (Reprendre, Envoyer aux PC, Modifier les dates, Arrêter).
- **Dernier envoi** : quand il est parti, combien de PC l'ont confirmé, et les problèmes à regarder (chaque problème ouvre les PC concernés).
- En haut à droite : la pastille (« 3 changements prêts », « Tout est envoyé ») et le bouton **Envoyer aux PC**. **Rien ne part aux PC sans ce bouton.**

**Étape 2 — Ajouter la bannière de Noël** (bouton **Ajouter une bannière** de l'accueil) — *le parcours principal, sans rien connaître de l'outil*
1. **Votre bannière** : déposez l'image (ou cliquez pour la choisir). Elle apparaît aussitôt à droite, sous un exemple de signature. Donnez-lui un nom (« Noël »), et un lien si vous voulez. Plusieurs images (logo + label, partenaires…) : déposez-les ensemble ou avec « Ajouter une autre image », puis « L'une sous l'autre » ou « Côte à côte ».
2. **Qui la reçoit ?** : Tout le personnel, un ou plusieurs groupes, ou des personnes précises ; « Ajouter des exceptions » si besoin. Le nombre de personnes s'affiche, avec la liste.
3. **Quand ?** : **Pendant une période**, premier et dernier jour (les deux sont **inclus**). La phrase sous les dates le confirme.
4. **Vérifier et envoyer** : une phrase résume tout (« La bannière « Noël » sera ajoutée sous la signature de 79 personnes, du mardi 1er décembre au jeudi 31 décembre 2026 inclus… »). Chaque point a son lien « Modifier » : on corrige sans recommencer.
5. Choisissez : **Enregistrer pour plus tard** (un brouillon que personne n'enverra par erreur ; vous le retrouvez dans l'accueil, « En cours ») ou **Confirmer l'envoi aux PC** (le bilan s'ouvre, puis « Envoyer aux PC »). Vous arrivez alors sur le **suivi de l'envoi**.
- La bannière s'ajoute **sous** la signature de chacun : la signature de l'organisation, ou celle que la personne a écrite dans Outlook, reste telle quelle.

**Étape 3 — Retirer ou remplacer une image** (bouton de l'accueil) — par exemple l'ancien logo que chacun a recopié dans sa signature
- **Quelles images retirer ?** « Une ou plusieurs images précises » : déposez l'ancien logo (et, si les signatures ont été faites à des époques différentes, les autres anciens logos : ensemble ou l'un après l'autre, 10 au plus). La console montre chaque image recherchée, dit si elle sera reconnue à coup sûr (PNG : oui, même réenregistrée ; JPG/GIF : seulement le même fichier), et ce qui est **conservé** (le texte de chacun, ses autres images).
- Ou **« Toutes les images de leur signature »** : tous les logos, quelle que soit leur version, la photo et les icônes sont retirés ; le texte reste. À essayer sur une signature Outlook qui contient deux logos différents et une icône.
- Puis « Les retirer seulement » ou « Les remplacer par une nouvelle image » (ajoutée dessous). Vous pouvez déposer **plusieurs images à la fois** et choisir « L'une sous l'autre » ou « Côte à côte ». Avant / après à droite, puis même fin qu'à l'étape 2.
- À vérifier dans le vrai Outlook : après l'envoi et le passage de l'agent, la signature « Signature Manager » garde votre texte, sans aucune des anciennes images, avec la ou les nouvelles images dessous. **L'agent du PC doit être celui de ce paquet** (un agent plus ancien ignore « toutes les images »).
- Cela concerne les personnes qui **gardent leur propre signature**. Pour l'activer pour tout le monde : **Destinataires et périodes** → la ligne « tout le personnel » → « Chacun garde sa propre signature ».

**Étape 4 — Signatures et bannières** (menu)
- En haut, trois boutons : **Créer une signature**, **Ajouter une bannière**, **Retirer ou remplacer une image**. Juste dessous, **« En ce moment »** dit en une phrase qui reçoit quelle signature aujourd'hui, et ce qui est programmé.
- Une ligne par signature : son aperçu, **qui la reçoit**, et deux boutons : **Modifier la signature** et **Changer qui la reçoit** (le menu « ⋯ » garde Dupliquer, Renommer, Supprimer). Les bannières sont en dessous. Les explications « avant / après » sont repliées tout en bas (« Comment ça marche ? »).
- **Modifier la signature** : à gauche, **« Ce qui apparaît dans la signature »** — **Logo** (ajouter, changer, **place : à gauche, au-dessus, à droite ou en dessous du texte**, **taille : petit, moyen, grand**, lien au clic facultatif), **Coordonnées affichées** (cases à cocher, dont « Téléphone interne »), **Couleurs**, **Bannière** (lien au clic **facultatif** : laissé vide, la bannière n'est pas cliquable). À droite, l'aperçu suit chaque changement. Plus bas, repliés : **Mise en page détaillée** (chaque élément, pour aller plus loin) et **Réglages avancés** (type de signature, HTML). Annuler / Rétablir / Enregistrer en haut.

**Étape 5 — Destinataires et périodes** (menu)
- **Une carte par signature** : sa miniature, **qui la reçoit** (groupes ●, personnes ◆, « Tout le personnel »), les **exceptions barrées**, **quand** (« Tout le temps », « du 1er au 14 décembre inclus », « le lundi et le mardi ») et combien de personnes. Deux boutons : **Changer qui la reçoit**, **Changer les dates** (le menu « ⋯ » garde la fiche, Dupliquer, Arrêter, Supprimer). Au-dessus, une **frise de trois mois** montre ce qui change dans le temps (le trait rouge : aujourd'hui). Plus bas : les **bannières** (elles s'empilent) et les **brouillons**.
- **Plus d'ordre à gérer : la plus précise l'emporte.** Une personne nommée passe avant son groupe, un groupe avant tout le personnel ; pendant ses dates (ou ses jours), une campagne passe avant la signature habituelle ; un compte « sans signature » le reste toujours.
- **« À décider »** n'apparaît que dans un cas : des personnes dans **deux groupes qui ont chacun leur signature**. Il dit combien elles sont et propose les deux signatures : un clic, c'est réglé (en attendant, elles reçoivent celle marquée « pour l'instant »).
- **Donner une signature à des personnes** : la signature (ou « Chacun garde sa propre signature », « Aucune signature »), pour qui, **quand** (dates, et **« Certains jours de la semaine »** : Lun … Dim). À droite, la vérification **prévient tout de suite** si des personnes ont déjà une autre signature (« 12 personnes reçoivent déjà « Classique » : elles recevront « Équipe commerciale » à la place »), qui garde une signature plus précise et pourquoi. **Enregistrer pour plus tard** ou **Enregistrer** : jamais d'envoi automatique.
- **Essai « jours de la semaine »** : donnez « Pôle Culture » à une personne nommée, « Certains jours de la semaine » → Lun et Mar. Sa carte dit « Le lundi et le mardi ; les autres jours, ces personnes reçoivent leur signature habituelle ». **Signature de chacun** (lien en haut des cartes) à la date d'un lundi puis d'un mercredi : la signature change.
- Une campagne s'ouvre sur sa **fiche** : ce qu'une personne recevra **avant, pendant et après**, et les boutons Modifier, Prolonger, Dupliquer, Arrêter.

**Étape 6 — Personnes et services** (menu, ou la recherche de l'accueil)
- La fiche d'une personne : sa **signature prévue** (avec la bannière), **pourquoi** elle a celle-là, les **coordonnées utilisées** (et d'où elles viennent : sa fiche, les informations par défaut, l'annuaire de l'organisation, ou **« corrigé par la personne depuis son PC »**), et **son PC** : le dernier envoi qu'il a confirmé, et ce qu'il faut faire s'il est en retard. « Corriger » ouvre directement le champ concerné.
- Ce qui vient de l'Active Directory ne fait que **pré-remplir** : tout reste modifiable ici, et une correction est **gardée** aux synchronisations suivantes (« Reprendre la valeur de l'annuaire » l'annule). Seuls l'adresse, les groupes et l'activation restent tenus par l'AD.
- Importer un fichier, Active Directory, exporter : menu **⋯ Plus**.

**Étape 7 — Envoyer, suivre, revenir en arrière** (bouton **Envoyer aux PC**, menu **Envois aux PC**)
1. Le bilan liste ce que vous venez de préparer, puis **« Cette diffusion comprend aussi… »** (ce qu'un collègue a préparé, avec son nom), l'effet adresse par adresse, et les **brouillons gardés pour plus tard, qui ne partiront pas**. Le bouton dit exactement ce qu'il fait (« Envoyer tous les changements listés »). Si un collègue change quelque chose entre-temps, le bilan est actualisé avant que vous confirmiez.
2. Le **suivi** compte à part les personnes concernées et les PC qui ont confirmé ; trois listes s'ouvrent : PC qui ont confirmé, en attente, en erreur.
3. **Envois aux PC** : ce qui est prêt à partir, l'historique ; sur un envoi, menu **⋯ → « Revenir à cet envoi »** montre d'abord les conséquences, puis repart comme un nouvel envoi (les brouillons restent gardés).
4. **Réglages** (menu) : le nom de l'organisation et les informations par défaut (société, standard, site web, adresse) qui complètent les fiches incomplètes.

**Étape 8 — Votre signature dans votre Outlook** (Outlook « classique » : celui qui a le menu **Fichier** en haut à gauche, comme votre Office 2019)

Ce que vous allez voir : votre nom, avec le modèle « Signature classique » (et votre logo si vous l'avez ajouté à l'étape 2), en bas de chaque nouveau message dans Outlook. Votre signature actuelle n'est **pas effacée**.

1. La console est ouverte. Cliquez sur **PC équipés** dans le menu de gauche. Un encadré **« Essayer dans votre Outlook »** affiche 3 étapes ; il se met à jour tout seul (une fois l'essai fait, il reste en haut, replié).
2. Ouvrez le dossier où se trouve SignatureManager.exe et double-cliquez sur **SignatureManagerAgent.exe** (même avertissement Windows qu'au début : « Informations complémentaires » puis « Exécuter quand même »), ou sur **Installer l'agent**. L'agent démarre **en arrière-plan, sans fenêtre** : un message le confirme et son icône apparaît à côté de l'horloge.
   → Dans la console, l'étape 1 devient verte (« Agent connecté ») et **votre adresse e-mail apparaît toute seule**.
3. Étape 2 de l'encadré : tapez **votre nom et prénom** (la fonction, la société et le téléphone sont facultatifs), puis cliquez sur **Installer dans mon Outlook**.
   → Une dizaine de secondes plus tard, l'encadré affiche **« Signature installée dans votre Outlook »**.
4. **Fermez complètement Outlook, puis rouvrez-le.** Cliquez sur **Nouveau message** : votre signature est en bas. Elle est aussi utilisée quand vous répondez à un message.
5. Facultatif — vérifier qu'elle est protégée : dans Outlook, **Fichier → Options → Courrier → Signatures**, modifiez « Signature Manager » et enregistrez. Quelques secondes plus tard, la fenêtre de l'agent indique « remise en place » : un nouveau message montre de nouveau la bonne signature.
6. Facultatif — changer la signature : modifiez-la dans **Signatures et bannières** (par exemple la couleur), **Envoyer aux PC**, revenez dans **PC équipés** et cliquez de nouveau sur **Installer dans mon Outlook**, puis rouvrez Outlook. Ou ajoutez la bannière de l'étape 2 et envoyez-la : elle apparaît sous votre signature.
7. Facultatif — **imposer la signature** : sous « Signature installée », cochez **Mode strict**, puis fermez et rouvrez Outlook.
   - Vos autres signatures disparaissent de la liste d'Outlook : on ne peut plus choisir l'ancienne. Elles ne sont **pas effacées** : elles sont mises de côté et reviennent quand vous décochez la case ou retirez l'agent.
   - **Contrôle à l'envoi** : la fenêtre de l'agent affiche « Contrôle à l'envoi actif ». Écrivez un message, **effacez la signature**, envoyez-vous-le : le message reçu contient la signature, et la fenêtre de l'agent indique « la signature avait été effacée, elle a été remise ». L'agent doit tourner : fenêtre ouverte, ou agent installé (point 8).
   - Si Outlook affiche un avertissement du type « Un programme tente d'accéder à des informations… », c'est l'agent qui lit le message au moment de l'envoi : choisissez **Autoriser**. (Cet avertissement n'apparaît normalement pas quand l'antivirus de Windows est à jour.)

> **Et sur un téléphone ou sur le web ?** L'agent ne protège que l'Outlook du PC où il tourne. Pour tous les appareils, c'est la **passerelle** (sur un serveur) qui remet la signature à l'envoi, y compris l'ancienne signature choisie dans Outlook ou tapée à la main. Pour le voir : **Paramètres → Outils → Tester la passerelle de messagerie**, situation **« Ancienne signature choisie dans Outlook »**.

8. Facultatif — **agent installé « pour de vrai »** : double-cliquez sur **Installer l'agent** (dans le même dossier). L'agent démarre alors tout seul à chaque ouverture de session Windows, **sans fenêtre**, et redémarre dans les 5 minutes s'il est arrêté. Aucun droit d'administrateur n'est demandé. Un double-clic sur SignatureManagerAgent.exe dit alors simplement qu'il tourne déjà (son icône est à côté de l'horloge) ; ce qu'il a fait récemment se lit dans « Diagnostic agent ». Son **icône apparaît à côté de l'horloge** (voir « 2. Lancer », point 4) : la ligne en gris de son menu suit l'état de votre signature (« Signature à jour (envoi n° 3) » après l'étape 3).

**Pour tout remettre comme avant** : double-cliquez sur **Retirer la signature Outlook** (dans le même dossier). Il arrête l'agent, retire son démarrage automatique et la signature, remet vos autres signatures et vos réglages d'origine ; il retire aussi la console installée sur ce PC (raccourci du menu Démarrer, démarrage automatique), **sans toucher à vos données**. Fermez et rouvrez Outlook.

**À vérifier sur votre PC (console et agent installés)** :
- Après « Installer la console sur ce PC » : menu Démarrer → **« Signature Manager (console) »** (avec l'icône enveloppe) ouvre la console ; aucune fenêtre noire ne reste ouverte. Fermez le navigateur, rouvrez le raccourci : la console s'affiche tout de suite.
- **Fermez la session Windows et rouvrez-la** (ou redémarrez) : sans rien faire, l'icône de l'agent revient à côté de l'horloge (éventuellement derrière « ^ ») et le raccourci de la console s'ouvre aussitôt ; aucune fenêtre noire au démarrage.
- Clic droit sur l'icône : les textes du menu, la ligne d'état ; double-clic : « Mes coordonnées ». « Masquer cette icône… » la retire jusqu'à la prochaine ouverture de session.
- Double-cliquez sur **SignatureManager.exe** du dossier alors que la console tourne déjà : la console s'ouvre simplement dans le navigateur, sans fenêtre noire (pas de deuxième console).
- « Retirer la signature Outlook » : l'icône et les deux raccourcis disparaissent ; après une nouvelle ouverture de session, rien ne redémarre ; vos signatures et personnes sont toujours là si vous réinstallez.

**Si ça ne marche pas** :

| Ce que vous voyez | Que faire |
|---|---|
| L'étape 1 reste « En attente de l'agent » | Vérifiez que l'icône de l'agent est à côté de l'horloge (sinon, double-cliquez sur SignatureManagerAgent.exe) ; sa ligne grise dit quoi faire. Détail : « Diagnostic agent ». |
| « Outlook classique est introuvable » | Vous utilisez peut-être le **nouvel Outlook** (interrupteur « Nouvel Outlook » en haut à droite) : il n'est pas encore pris en charge. Désactivez l'interrupteur pour revenir à Outlook classique. |
| « Contrôle à l'envoi indisponible » dans la fenêtre de l'agent | Envoyez-moi le message affiché (avec son code) : c'est une information sur votre version d'Outlook. Le reste (signature installée, mode strict) fonctionne quand même. |
| La signature n'apparaît pas dans Outlook | Outlook doit être **complètement** fermé puis rouvert (vérifiez qu'il n'est pas resté ouvert en bas à droite de l'écran). Sinon, double-cliquez sur **Diagnostic agent** et envoyez-moi le fichier `diagnostic-agent.txt` créé dans le dossier (il ne contient ni mot de passe ni message). |

**L'écran PC équipés pour un parc** : chaque PC équipé de l'agent y apparaît (il donne des nouvelles environ une fois par minute). Une ligne résume le parc ; **« À traiter »** n'apparaît que s'il y a un problème (PC sans nouvelles, version en retard, compte absent de l'annuaire…) : cliquez sur une alerte pour filtrer. Cliquez sur le nom d'un PC pour sa fiche (informations techniques, historique et retrait sont repliés en bas). En bas de l'écran, **Réglages des postes** (replié) : délai d'alerte, et **mode strict par groupe** (par exemple « Direction : imposé »).

**Étape 8 bis — Mes coordonnées : chacun complète ses informations** (après l'étape 8 : l'agent a vu votre Outlook)
1. Double-cliquez sur **Mes coordonnees** (dans le dossier). Agent installé (point 8) : **menu Démarrer → « Mes coordonnées (signature) »**, ou double-clic sur l'icône de l'agent à côté de l'horloge. Une petite fenêtre s'ouvre (sans barre d'adresse), **déjà remplie** avec ce que la console connaît : prénom, nom, fonction, service, téléphones, adresse.
2. Corrigez ou complétez : **téléphone (ligne directe)**, **téléphone interne**, **portable** (case « Afficher dans ma signature » : décochez-la pour le garder pour vous), adresse (« Adresses déjà utilisées » remplit les trois champs d'un clic), adresse e-mail affichée. Tapez « 0470123456 » : il devient « 04 70 12 34 56 ». **L'aperçu** en bas montre votre signature avec ces informations, avant d'enregistrer.
3. **Enregistrer** : « Votre signature sera mise à jour sur votre PC au prochain envoi du service communication ». Dans la console, la pastille passe à « 1 changement prêt » ; le bilan d'envoi indique qui a fait la modification (« … depuis son PC »). **Envoyer aux PC**, puis rouvrez Outlook.
4. Dans la console, **Personnes et services** → votre fiche : le téléphone est marqué « corrigé par la personne depuis son PC », le portable « non affiché dans sa signature ».
5. Une personne **absente de l'annuaire** (par exemple une adresse d'une autre mairie) remplit la même fenêtre : sa fiche est créée.
6. **PC équipés → Réglages des PC** : « Proposer à chacun de compléter ses coordonnées » (activé) — quand une fiche est absente ou incomplète (prénom, nom, fonction, téléphone), le PC ouvre la fenêtre **une seule fois** de lui-même.
- À vérifier sur votre PC : la fenêtre s'ouvre bien dans Edge sans barre d'adresse ; le raccourci du menu Démarrer apparaît après « Installer l'agent » et disparaît avec « Retirer la signature Outlook ». Le téléphone interne n'apparaît dans la signature que si la signature choisie le prévoit (réglages rapides de l'éditeur : case « Téléphone interne »).

**Étape 8 ter — Plusieurs services, boîtes partagées** (agent installé, nouveau paquet)
1. **Signature selon le jour** : dans la console, donnez « Pôle Culture » à votre adresse avec **« Certains jours de la semaine »** → le jour d'aujourd'hui, et une autre signature aux autres jours (ou à votre groupe). **Envoyer aux PC**. Rouvrez Outlook : la signature du jour est là. Le lendemain (ou en changeant la date de Windows), elle change toute seule après minuit.
2. **« Aujourd'hui je travaille pour… »** : clic droit sur l'icône près de l'horloge → choisissez l'autre signature. Rouvrez Outlook (ou un nouveau message) : c'est elle. La ligne grise du menu dit « Aujourd'hui : « … » (votre choix) ». **« Automatique (selon le jour) »** revient à la signature prévue ; le lendemain, le choix est oublié. Dans Outlook, **Insérer › Signature** propose aussi « Signature Manager - Pôle Culture », « Signature Manager - Pôle Sport »…
3. **Boîte partagée ajoutée comme compte** (Fichier › Paramètres du compte, elle apparaît comme un compte à part) : donnez-lui une signature dans la console (« Une adresse qui n'est pas dans Personnes et services ? » ou sa fiche), **Envoyer aux PC**, rouvrez Outlook. **Nouveau message**, changez **De** : la signature change avec le compte.
4. **Boîte partagée choisie dans « De »** sur votre compte : écrivez un message, choisissez la boîte dans **De**, envoyez-le-vous. Le message reçu porte la **signature de la boîte**, pas la vôtre (le remplacement se fait à l'envoi : à l'écran, avant l'envoi, vous voyez encore la vôtre).
- À vérifier sur votre PC : que chaque compte garde bien sa signature par défaut dans Fichier › Options › Courrier › Signatures (liste « Compte de messagerie ») ; et, après « Retirer la signature Outlook », que chaque compte retrouve sa signature d'avant.

**Étape 8 quater — Une signature pour les collègues, une autre pour l'extérieur** (agent installé, nouveau paquet)
1. **Réglages → Messages internes** : les domaines de l'organisation repris de Personnes et services sont affichés (par exemple « exemple.fr ») ; ajoutez-en si besoin (une annexe, un ancien domaine). Enregistrez.
2. **Signatures et bannières** : créez une signature courte (par exemple « Courte » : nom, service, téléphone interne).
3. **Destinataires et périodes → Donner une signature à des personnes** : « Courte », « Tout le personnel », puis à l'étape « Quand ? » → **« Pour quels messages ? » → « Messages internes seulement »**. La carte affiche « Messages : internes seulement ». **Envoyer aux PC**.
4. Dans Outlook, écrivez à **un collègue seulement** (adresse de l'organisation) et envoyez-le-vous en copie : le message reçu porte la signature **courte**. Pendant que vous écriviez, Outlook montrait votre signature habituelle : le changement se fait **à l'envoi**.
5. Écrivez à **une adresse extérieure** (par exemple votre adresse personnelle) : la signature **habituelle** part. **Un collègue et une adresse extérieure ensemble** : sans la passerelle, la signature habituelle part pour tous (l'extérieur ne reçoit jamais la version courte) ; avec la passerelle, chacun reçoit la sienne (voir étape 9).
6. Insérer › Signature propose aussi « Signature Manager (messages internes) » pour la mettre à la main.
- À vérifier sur votre PC : aucune fenêtre « Un programme tente d'accéder… » à l'envoi (si elle apparaît, choisissez « Autoriser » et dites-le-moi) ; un collègue choisi dans le carnet d'adresses de l'organisation compte bien comme interne ; dans une réponse, l'historique cité n'est pas modifié.

**Étape 9 (facultatif) — Tester la passerelle** (menu **Paramètres** → Outils → **Tester la passerelle de messagerie**, pour le lot 2) : c'est le vrai moteur de la passerelle sur votre PC. À gauche, le message tel que l'utilisateur l'écrit ; à droite, ce que reçoit le destinataire. Essayez les situations « Signature modifiée à la main » (rétablie), « Ancienne signature choisie dans Outlook » et « Signature tapée à la main » (remplacées), « Réponse à un client » (signature au-dessus de l'historique), « Message signé numériquement » (jamais modifié).

## 4. Ce qui n'est pas testable sur le PC

- La **passerelle elle-même** s'installe sur un serveur Linux chez le client ; elle est testée automatiquement de notre côté (vrai serveur de messagerie, signatures DKIM vérifiées). L'écran « Tester la passerelle » utilise le même moteur, sans le serveur de messagerie : le sceau DKIM et le code secret de la messagerie n'y sont pas simulés.
- Le nouvel Outlook, Gmail et les téléphones viendront avec les autres connecteurs (l'agent couvre l'Outlook classique pour Windows).

## 5. Où sont vos données ?

Dans `%LOCALAPPDATA%\SignatureManager\poste`, que la console soit lancée à la main ou installée sur ce PC (le programme installé est dans `%LOCALAPPDATA%\SignatureManager\console`, son journal dans `%LOCALAPPDATA%\SignatureManager\console.log`). Pour **repartir de zéro** (données fictives d'origine), fermez le programme (console installée : « Retirer la signature Outlook », puis réinstallez après) puis supprimez ce dossier. L'agent Outlook de ce PC reconnaît tout seul la console « neuve » au démarrage suivant (message « Nouvelle console détectée sur ce PC ») et applique ses envois : rien à réinstaller.

## 6. En cas de problème

| Symptôme | Que faire |
|---|---|
| Rien ne s'ouvre | Vérifiez que vous avez bien extrait le zip, et non lancé le programme depuis l'intérieur du zip. |
| Le navigateur affiche « Hôte non autorisé » | Utilisez l'adresse `http://127.0.0.1:5080` (pas « localhost » ni le nom du PC). |
| L'antivirus bloque le programme | Le programme n'est pas encore signé numériquement (prévu avant toute diffusion). Autorisez-le pour l'essai, ou attendez la version signée. |
| « Corrigez d'abord ces erreurs » dans Tester la passerelle | Une signature ou un choix de destinataires contient une erreur : corrigez-la dans **Destinataires et périodes** ou **Signatures et bannières** (le message indique laquelle). |
| Une version plus ancienne s'ouvre | Fermez toutes les fenêtres noires, puis relancez le nouveau fichier. |

Envoyez-moi une capture d'écran et une description de ce que vous attendiez.
