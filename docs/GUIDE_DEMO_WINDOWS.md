# Signature Manager — essayer la console sur un PC Windows

Version de démonstration locale (« mode poste »). La console ne touche **ni à votre messagerie, ni à Outlook** : tout reste sur votre PC et aucun message n'est envoyé. Seule l'étape 7, facultative, installe une signature dans votre Outlook (elle se retire en un double-clic).

> **Nouveau dans cette version** (18 novembre)
> - **Votre logo depuis le PC** dans l'éditeur de modèles (étape 3.3), jusque dans Outlook (étape 7).
> - **Onglet Expert (HTML)** pour modifier le code de la signature (étape 3.4).
> - **Signature tapée à la main** remplacée par la signature officielle (étape 2.3).
> - **Signatures temporaires** sur une période (étape 5).
> - **Agent Outlook** : la signature directement dans votre Outlook 2019 (étape 7).

## 1. Récupérer le fichier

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

## 3. Parcours de test conseillé (30 minutes)

Chaque étape indique ce que vous devez voir. Si ce n'est pas le cas, faites une capture d'écran.

> **Vous aviez déjà essayé une version précédente ?** Le programme reprend vos anciennes données. Pour retrouver exactement les résultats décrits ci-dessous, fermez la fenêtre noire, supprimez le dossier `%LOCALAPPDATA%\SignatureManager\poste` (collez ce chemin dans la barre d'adresse de l'Explorateur), puis relancez.

**Étape 1 — Qui reçoit quoi** (menu de gauche)
- Cliquez sur **Alice Martin** : signature bleue « classique ».
- Cliquez sur **Bruno Leroy** : signature rouge de l'équipe commerciale (il est dans le groupe Ventes).
- Cliquez sur **Notifications automatiques** : « Aucune signature ».

**Étape 2 — Tester la passerelle** : c'est le vrai moteur de la passerelle qui fonctionne sur votre PC. À gauche, le message tel que l'utilisateur l'écrit ; à droite, ce que reçoit le destinataire.
1. Expéditeur **Alice Martin**, situation **Nouveau message** → bandeau vert « Signature ajoutée » ; à droite, la signature d'Alice apparaît sous le texte.
2. Situation **Signature modifiée à la main** → à gauche, une ligne rouge « Poste : Directeur général (modifié à la main) » ; à droite, elle a disparu : « Signature rétablie ».
3. Situation **Signature tapée à la main** → à gauche, l'utilisateur a écrit sa propre signature sous « Bien cordialement » (« Alice M. », un autre titre, un autre numéro) ; à droite, ces lignes sont remplacées par la signature officielle : « Signature tapée à la main remplacée ». La passerelle ne le fait que si c'est clairement une signature (formule de politesse, puis quelques lignes courtes avec le nom ou des coordonnées) ; au moindre doute, elle ne retire rien et ajoute la signature officielle en dessous. Essayez : ajoutez une phrase longue ou une question sous les coordonnées → plus rien n'est retiré.
4. Situation **Réponse à un client** → la signature se place sous la réponse, **au-dessus** de l'ancien message.
5. Situation **Message signé numériquement** → « Message protégé, non modifié ».
6. Revenez à **Nouveau message** et choisissez l'expéditeur **Notifications automatiques** → « Transmis sans signature ».
7. Expéditeur **Personne hors annuaire** → « Expéditeur inconnu » : le message passe sans modification.
8. Expéditeur **Bruno Leroy**, format **Texte brut** → la version texte de sa signature est ajoutée.
9. Modifiez le texte du message : le résultat se met à jour tout seul.

**Étape 3 — Modifier une signature, puis retester**
1. Menu **Modèles** → **Signature classique** : changez la couleur **Accent** (c'est la couleur du nom), puis cliquez sur **Enregistrer**.
2. Revenez dans **Tester la passerelle**, expéditeur Alice → le nom apparaît dans la nouvelle couleur. Pas besoin de publier : cet écran utilise la configuration actuelle.
3. **Votre logo** : dans **Signature classique**, tout en bas, « Ajouter un bloc… » → **Image / logo** → **Choisir une image sur le PC…** et prenez un logo (PNG, JPG ou GIF, 1 Mo au plus). Il apparaît dans l'aperçu, réduit à 200 pixels de large au plus (largeur et hauteur modifiables). Remontez le bloc avec la flèche **↑** pour le placer où vous voulez, puis **Enregistrer**. Dans **Tester la passerelle**, le logo est dans la signature d'Alice.
4. **Pour les experts** : en haut du modèle, l'onglet **Expert (HTML)** montre le code de la signature, modifiable directement (aperçu immédiat). Le bouton **Insérer une image du PC…** y ajoute une image. Le code dangereux (scripts…) est retiré automatiquement et signalé dans « Vérifications », avec ce qu'Outlook ou Gmail affichent mal. Revenez à l'onglet **Éditeur simple** pour abandonner le code.

**Étape 4 — Donner une signature à une seule personne**
1. Menu **Règles** → **+ Ajouter une règle**. Sur la nouvelle ligne : colonne « Pour qui », choisissez **Une personne / adresse** puis **Emma Petit** ; colonne « Signature », choisissez **Équipe commerciale**. Cliquez sur **Enregistrer les règles**.
2. **Tester la passerelle**, expéditeur Emma → elle reçoit la signature commerciale (« Découvrez nos offres sur exemple.fr »).

**Étape 5 — Une signature temporaire (salon, congés, campagne…)**
1. Menu **Règles** → **+ Ajouter une règle** : nom « Salon », « Pour qui » **Un groupe** → **Communication**, « Signature » **Équipe commerciale**, et dans la colonne « Période » une date de début dans 2 jours et une date de fin dans 4 jours. **Enregistrer les règles**.
2. **Qui reçoit quoi** : sous le titre, « Signatures temporaires : changements le … ». Cliquez sur la première date → Alice reçoit la signature commerciale ce jour-là ; revenez à aujourd'hui avec « À la date du » → sa signature habituelle.
3. **Tester la passerelle**, expéditeur Alice : changez la **Date d'envoi** → la signature change toute seule selon la date. Une fois publiée, la signature temporaire s'applique et se retire d'elle-même aux bonnes dates, sur les postes comme sur la passerelle, sans republier.

**Étape 6 — Publier et récupérer le kit de la passerelle**
1. Cliquez sur **Publier** en haut à droite → message « Version 1 publiée ».
2. Menu **Publications** → **Télécharger le kit**. Le fichier `.zip` contient la publication signée, la clé qui permet de la vérifier et un mode d'emploi (`LISEZMOI.txt`). C'est ce fichier que l'informaticien du client installera sur la passerelle.

**Étape 7 — La signature directement dans votre Outlook** (Outlook classique : menu « Fichier » en haut à gauche)

L'agent installe la signature dans Outlook, la choisit par défaut pour les nouveaux messages et les réponses, et la remet en place si quelqu'un la modifie. Votre signature actuelle n'est **pas effacée** : elle reste dans la liste d'Outlook, et le fichier « Retirer la signature Outlook » rétablit vos réglages d'origine.
1. Vérifiez qu'au moins une version est publiée (étape 6), et laissez la console ouverte.
2. Dans le même dossier que SignatureManager.exe, double-cliquez sur **SignatureManagerAgent.exe** (même avertissement Windows : « Informations complémentaires » puis « Exécuter quand même »). Une deuxième fenêtre noire s'ouvre : laissez-la ouverte.
3. Votre adresse personnelle n'est pas dans l'annuaire de démonstration : la fenêtre indique « inconnu de l'annuaire ». Dans la console, menu **Postes (Outlook)** : votre PC apparaît ; à côté de votre adresse, colonne « Signature à utiliser », choisissez par exemple **Alice Martin**.
4. Dans la minute, la fenêtre de l'agent affiche « Signature « Signature Manager » installée ».
5. **Fermez puis rouvrez Outlook**, cliquez sur **Nouveau message** → la signature d'Alice apparaît, avec le logo si vous l'avez ajouté à l'étape 3 (avant de publier). Faites aussi **Répondre** à un message.
6. Essayez de la modifier : **Fichier → Options → Courrier → Signatures**, modifiez « Signature Manager », enregistrez → quelques secondes plus tard, la fenêtre de l'agent indique « remise en place ». Un nouveau message montre de nouveau la signature officielle.
7. Pour tout remettre comme avant : fermez la fenêtre de l'agent, double-cliquez sur **Retirer la signature Outlook**, puis fermez et rouvrez Outlook.

Si la signature n'apparaît pas, double-cliquez sur **Diagnostic agent** et envoyez-moi le fichier `diagnostic-agent.txt` créé dans le dossier : il indique ce que l'agent voit de votre Outlook (aucun mot de passe, aucun message).

**Facultatif — Annuaire** : cliquez sur **Télécharger un fichier exemple**, ouvrez-le dans Excel, ajoutez des personnes fictives, enregistrez en CSV, puis importez-le.

## 4. Ce qui n'est pas testable sur le PC

- La **passerelle elle-même** s'installe sur un serveur Linux chez le client ; elle est testée automatiquement de notre côté (vrai serveur de messagerie, signatures DKIM vérifiées). L'écran « Tester la passerelle » utilise le même moteur, sans le serveur de messagerie : le sceau DKIM et le code secret de la messagerie n'y sont pas simulés.
- Le nouvel Outlook, Gmail et les téléphones viendront avec les autres connecteurs (l'agent couvre l'Outlook classique pour Windows).

## 5. Où sont vos données ?

Dans `%LOCALAPPDATA%\SignatureManager\poste`. Pour **repartir de zéro** (données fictives d'origine), fermez le programme puis supprimez ce dossier.

## 6. En cas de problème

| Symptôme | Que faire |
|---|---|
| Rien ne s'ouvre | Vérifiez que vous avez bien extrait le zip, et non lancé le programme depuis l'intérieur du zip. |
| Le navigateur affiche « Hôte non autorisé » | Utilisez exactement l'adresse indiquée dans la fenêtre noire (`127.0.0.1`). |
| L'antivirus bloque le programme | Le programme n'est pas encore signé numériquement (prévu avant toute diffusion). Autorisez-le pour l'essai, ou attendez la version signée. |
| « Corrigez d'abord ces erreurs » dans Tester la passerelle | Une règle ou un modèle contient une erreur : corrigez-la dans **Règles** ou **Modèles** (le message indique laquelle). |
| Une version plus ancienne s'ouvre | Fermez toutes les fenêtres noires, puis relancez le nouveau fichier. |

Envoyez-moi une capture d'écran et une description de ce que vous attendiez.
