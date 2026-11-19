# Spécification clean-room CR-001 — agent pour Outlook classique (Windows)

- **Date** : 2026-11-18 — rédigée à partir de sources **publiques** uniquement (liste ci-dessous) ; aucun code d'outil existant consulté.
- **Statut** : phase A terminée ; points marqués 🟡 à confirmer sur le poste du commanditaire (Outlook 2019, menu « Fichier ») avec la commande de diagnostic de l'agent.

## Comportement attendu

1. L'agent tourne dans la session de l'utilisateur Windows. Il récupère la **publication signée** auprès de la console, vérifie sa signature (clé épinglée au premier contact), puis installe dans Outlook la signature attribuée à chaque compte de messagerie.
2. Il la définit comme signature par défaut pour les **nouveaux messages** et pour les **réponses / transferts**.
3. Toutes les minutes (et dès qu'un fichier change), il vérifie que la signature installée n'a pas été modifiée et la **remet en place** sinon (verrou logiciel).
4. Sans console joignable, il continue d'appliquer la dernière publication valide.
5. `--desinstaller` retire ses fichiers et rétablit les réglages par défaut qui existaient avant lui.
6. Il rend compte à la console : poste, utilisateur, comptes Outlook trouvés, version appliquée, corrections effectuées.

## Faits utilisés (sources publiques)

| Fait | Niveau | Source |
|---|---|---|
| Outlook classique pour Windows stocke les signatures dans `%APPDATA%\Microsoft\Signatures` (dossier caché) ; le nom du dossier peut être traduit selon la langue | 🟡 concordant, non officiel | Guides publics (Exclaimer FR, Ablebits, universités) ; recherche du 18/11/2026 |
| Une signature = fichiers `<nom>.htm`, `<nom>.txt`, `<nom>.rtf` et un dossier `<nom>_files` pour les images | 🟡 | Mêmes sources |
| L'éditeur d'Outlook classique délimite la signature insérée dans un message par le signet Word **`_MailAutoSig`** (utilisé pour la remplacer quand on change de signature) ; dans le HTML envoyé, il apparaît comme une ancre `<a name="_MailAutoSig">` au début de la signature | 🟡 signet documenté par de nombreux exemples publics d'automatisation d'Outlook ; forme exacte dans le HTML envoyé **à confirmer** sur un message réel d'Outlook 2019 | Exemples publics (forums Microsoft, macros Outlook) |
| Modèle objet d'Outlook (documentation publique Microsoft) : l'événement **`Application.ItemSend(Item, Cancel)`** survient au clic sur « Envoyer », avant l'envoi ; `MailItem.HTMLBody` / `Body` / `BodyFormat` (1 texte, 2 HTML, 3 RTF) y sont modifiables ; `Attachments.Add(source, type, position, nom)` ; `PropertyAccessor.SetProperty` avec les propriétés MAPI `PidTagAttachContentId` (0x3712, image « cid: ») et `PidTagAttachmentHidden` (0x7FFE) | ✅ documentation publique (mémoire de la documentation, pages non relues le 19/11 : accès bloqué) | learn.microsoft.com (Outlook VBA, MAPI) |
| Les applications Office peuvent tarder à s'inscrire dans la table des objets actifs (ROT) de Windows : `GetActiveObject` échoue alors que l'application est ouverte ; Outlook n'ayant qu'une instance, une création COM renvoie l'instance ouverte | 🟡 connaissance publique (article de support Microsoft sur `GetObject` et les applications Office) | Support Microsoft |
| Accès au modèle objet depuis un autre programme : soumis au « garde du modèle objet » (avertissement possible si l'antivirus n'est pas à jour) | 🟡 | Documentation publique Microsoft (Trust Center, accès par programme) |
| Les images du dossier `<nom>_files`, référencées **en relatif** depuis le `.htm` (`src="<nom encodé>_files/<image>"`), sont intégrées au message quand Outlook insère la signature | 🟡 comportement observé publiquement (signatures créées par l'éditeur d'Outlook), non documenté officiellement | Guides publics de création manuelle de signatures HTML ; **à confirmer** sur Outlook 2019 (guide, étape 7) |
| Signature par défaut : valeurs `NewSignature` (nouveaux messages) et `ReplySignature` (réponses/transferts) sous `HKCU\Software\Microsoft\Office\16.0\Common\MailSettings`, de type **REG_EXPAND_SZ** (une valeur REG_SZ est signalée inopérante) ; contenu = nom de la signature sans extension | 🟡 retours de terrain concordants | Microsoft Q&A « How can I enable new/reply signatures through the registry? », base de connaissances CodeTwo, Petri |
| Ces valeurs peuvent griser le choix de signature dans Outlook (observations divergentes) | ❌ à observer | Fils de discussion archivés |
| Signatures itinérantes (stockées dans la boîte) : Outlook pour Microsoft 365 à partir de la version 2303 seulement ; **pas Office 2019** | 🟡 | Article Microsoft « Outlook roaming signatures » cité par des tiers |
| Comptes Outlook : sous-clés de `HKCU\Software\Microsoft\Office\16.0\Outlook\Profiles\<profil>\9375CFF0413111d3B88A00104B2A6676\`, valeurs « Account Name » / « Email » (chaîne UTF-16 en binaire) | 🟡 connaissance publique répandue, non documentée | À confirmer par le diagnostic |

## Choix de conception

- **Nom de la signature** : `Signature Manager` (un fichier par compte quand plusieurs comptes ont des signatures différentes : `Signature Manager (<adresse>)`).
- Fichiers écrits : `.htm` (UTF-8, balise meta charset), `.txt` (UTF-16 avec indicateur d'ordre des octets) ; `.rtf` non fourni en V1 (messages au format RTF rares) — à compléter.
- Les marqueurs de bloc (ADR-004) sont conservés dans le HTML : la passerelle reconnaît ainsi la signature déjà présente et ne l'ajoute pas une seconde fois.
- Valeurs `NewSignature` / `ReplySignature` : écrites pour le premier compte ; les valeurs précédentes sont **sauvegardées** dans l'état de l'agent et restaurées à la désinstallation.
- Correspondance de comptes : un compte Outlook absent de l'annuaire peut recevoir la signature d'une personne choisie dans la console (écran « Postes ») — utile pour la démonstration et pour les alias.
- Confiance : au premier contact, l'agent mémorise la clé publique et l'identifiant d'installation ; toute publication signée par une autre clé est refusée. En déploiement réel, la clé est fournie à l'installation (MSI/GPO), pas apprise.
- **Images choisies sur le PC** (révision du 18/11, soir) : embarquées dans la publication signée (`assets/`), déposées par l'agent dans `<nom>_files/` (fichier nommé d'après l'empreinte du contenu), le `.htm` les référence en relatif ; leur contenu est vérifié à chaque passage comme les autres fichiers ; seules les images de l'agent sont retirées du dossier. Images en ligne (https) : laissées telles quelles.
- **Mode strict** (révision du 18/11) : sur demande de la console, les autres signatures de l'utilisateur (fichiers `.htm`, `.rtf`, `.txt` et dossier d'images, dont le nom dépend de la langue d'Office : `_files`, `_fichiers`…) sont **déplacées** dans « Signatures masquées (Signature Manager) », à côté du dossier des signatures — jamais effacées, jamais dans le dossier de l'agent (supprimé à la désinstallation). Seulement si une signature officielle est en place. Restaurées en désactivant le mode strict ou à la désinstallation ; si le nom est repris entre-temps, rien n'est écrasé (l'élément reste de côté, signalé). Un déplacement interrompu est noté avant d'être fait, donc restauré.
- **Contrôle à l'envoi** (révision du 19/11, mode strict) : l'agent s'abonne, depuis son propre processus, à l'événement d'envoi de l'instance d'Outlook ouverte (jamais démarrée par l'agent). L'interface d'événements par défaut de la classe « Application » et l'identifiant de `ItemSend` sont lus dans la bibliothèque de types d'Outlook (rien de codé en dur). Si la signature officielle manque (moins de 70 % de ses lignes dans le message, hors historique), elle est remise avec la logique de la passerelle (images jointes en pièces cachées « cid: ») ; en cas d'erreur, le message part tel quel, jamais bloqué. Limite : l'agent doit tourner ; le téléphone et le web relèvent de la passerelle.
- Hors périmètre V1 : nouvel Outlook (complément obligatoire, ADR-008), Outlook pour Mac, signatures itinérantes, RTF.
