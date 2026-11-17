# Signature Manager — essayer la console sur un PC Windows

Version de démonstration locale (« mode poste »). Elle ne touche **ni à votre messagerie, ni à Outlook** : tout reste sur votre PC.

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

## 3. Ce que vous pouvez essayer (10 minutes)

L'outil démarre avec une société fictive « Exemple SA » : 7 personnes, 3 modèles et 4 règles.

| Écran | À essayer |
|---|---|
| **Qui reçoit quoi** | Cliquez sur chaque personne pour voir sa signature. Bruno et David (groupe Ventes) ont la signature commerciale ; « noreply » n'en a aucune. |
| **Modèles** | Ouvrez « Signature classique ». Changez une couleur, ajoutez un bloc, insérez une information (Prénom, Fonction…). L'aperçu se met à jour ; vous pouvez changer la personne utilisée pour l'aperçu. Cliquez sur **Enregistrer**. |
| **Règles** | Changez la signature d'un groupe, ajoutez une règle pour une seule personne, puis **Enregistrez** et revenez sur « Qui reçoit quoi ». |
| **Annuaire** | Cliquez sur **Télécharger un fichier exemple**, ouvrez-le dans Excel, ajoutez vos lignes (avec des données fictives), enregistrez en CSV, puis importez-le. |
| **Publier** | Le bouton en haut à droite fige une version signée de toutes les signatures. Elle apparaît dans **Publications**. |

Les signatures ne sont pas encore envoyées dans Outlook ni dans Gmail : ce sera le rôle des connecteurs et de la passerelle, construits ensuite.

## 4. Où sont vos données ?

Dans `%LOCALAPPDATA%\SignatureManager\poste`. Pour **repartir de zéro** (données fictives d'origine), fermez le programme puis supprimez ce dossier.

## 5. En cas de problème

| Symptôme | Que faire |
|---|---|
| Rien ne s'ouvre | Vérifiez que vous avez bien extrait le zip, et non lancé le programme depuis l'intérieur du zip. |
| Le navigateur affiche « Hôte non autorisé » | Utilisez exactement l'adresse indiquée dans la fenêtre noire (`127.0.0.1`). |
| L'antivirus bloque le programme | Le programme n'est pas encore signé numériquement (prévu avant toute diffusion). Autorisez-le pour l'essai, ou attendez la version signée. |

Envoyez-moi une capture d'écran et une description de ce que vous attendiez.
