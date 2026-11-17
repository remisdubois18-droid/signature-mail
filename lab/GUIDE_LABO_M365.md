# Guide : créer un laboratoire de test Microsoft 365 (gratuit pendant 1 mois)

**Objectif** : disposer d'un environnement réel pour tester la signature forcée dans Outlook (Outlook classique Windows, New Outlook, Outlook sur le web, mobile), **sans serveur à installer**.

**Durée** : environ 1 heure. **Coût** : 0 € pendant 1 mois, à condition de couper la facturation récurrente (étape 2).

> Les intitulés exacts des menus Microsoft peuvent légèrement varier. En cas de doute, faites une capture d'écran et envoyez-la.

## Ce qu'il vous faut

- Un **PC Windows 10 ou 11** sur lequel vous pouvez installer des logiciels. Un PC personnel ou de test convient ; évitez un PC professionnel géré par une DSI.
- Une adresse e-mail personnelle et un numéro de téléphone (pour créer le compte).
- Un moyen de paiement : Microsoft le demande pour l'essai, même s'il est gratuit.
- Facultatif : un smartphone avec l'application Outlook, pour tester le mobile.

**Alternative gratuite sans limite de durée** : si vous avez un abonnement Visual Studio Professional ou Enterprise, le programme développeur Microsoft 365 peut fournir un tenant de test gratuit. Sans cet abonnement, l'éligibilité est aujourd'hui très restreinte : utilisez l'essai ci-dessous.

## Étape 1 — Créer le tenant d'essai

1. Ouvrez la page de l'essai gratuit **Microsoft 365 Business Standard** (1 mois, jusqu'à 25 utilisateurs) : <https://www.microsoft.com/microsoft-365/business/microsoft-365-business-standard-one-month-trial>.
2. Suivez l'assistant :
   - choisissez un nom d'organisation de test, par exemple « Labo Signature » ;
   - choisissez le nom de domaine proposé en `.onmicrosoft.com`, par exemple `labosignature.onmicrosoft.com`. **Pas besoin d'acheter un nom de domaine** pour ces tests ;
   - créez le compte administrateur, par exemple `admin@labosignature.onmicrosoft.com`. Notez son mot de passe dans un gestionnaire de mots de passe, **jamais dans un chat ni dans un fichier du projet**.

## Étape 2 — Couper la facturation récurrente (important)

L'essai se transforme automatiquement en abonnement payant à la fin du mois.

1. Ouvrez le centre d'administration : <https://admin.microsoft.com>.
2. Allez dans **Facturation → Vos produits**, puis ouvrez **Microsoft 365 Business Standard**.
3. **Désactivez la facturation récurrente.**

## Étape 3 — Créer les utilisateurs de test

Dans **Utilisateurs → Utilisateurs actifs → Ajouter un utilisateur**, créez trois utilisateurs. Attribuez à chacun une licence Business Standard et remplissez l'onglet des coordonnées (fonction, service, téléphone) :

| Utilisateur | Fonction | Service | Téléphone | Pourquoi |
|---|---|---|---|---|
| Alice Martin | Chargée de communication | Communication | +33 1 23 45 67 89 | Cas complet |
| Bruno Leroy | Commercial | Ventes | (laisser vide) | Champ manquant |
| Chloé Dubois | (laisser vide) | Direction | +33 6 12 34 56 78 | Autre champ manquant |

Ces valeurs sont des exemples fictifs ; vous pouvez en mettre d'autres.

## Étape 4 — Créer un groupe et une boîte partagée

1. **Équipes et groupes → Groupes actifs → Ajouter un groupe**. Créez un groupe « Ventes » de type *Microsoft 365* ou *sécurité*, et mettez-y Bruno.
2. **Équipes et groupes → Boîtes aux lettres partagées → Ajouter**. Créez « Contact » (`contact@…`) et donnez accès à Alice.

Ce groupe et cette boîte partagée servent à tester les règles « un groupe » et l'envoi depuis une boîte partagée.

## Étape 5 — Installer Outlook sur le PC Windows

1. Sur le PC, connectez-vous à <https://www.office.com> avec le compte d'**Alice**.
2. Cliquez sur **Installer les applications → Applications Microsoft 365** et installez-les.
3. Ouvrez **Outlook**. Restez sur **Outlook classique** : si l'interface propose « New Outlook », gardez l'ancien pour l'instant. Connectez le compte d'Alice et envoyez un mail de test à Bruno.
4. Vérifiez aussi l'accès à **Outlook sur le web** : <https://outlook.office.com>.

## Étape 6 — Me transmettre l'information (sans aucun mot de passe)

Indiquez-moi seulement :

- le nom de domaine du tenant (par exemple `labosignature.onmicrosoft.com`) ;
- la version d'Outlook installée : dans Outlook, **Fichier → Compte Office → À propos d'Outlook** (une capture d'écran suffit) ;
- si vous avez un smartphone avec l'application Outlook connecté au compte d'un des utilisateurs.

## Ce qui viendra ensuite (je vous guiderai pas à pas)

- **Complément web Outlook** : vous chargerez un fichier que je fournirai dans **Paramètres → Applications intégrées → Charger des applications personnalisées**. Il couvre Outlook web, New Outlook, Outlook classique récent, Mac et mobile.
- **Agent et complément pour Outlook classique** : vous lancerez sur le PC un installateur que je fournirai.
- Pour chaque test, une liste de vérifications à cocher. Vous me renvoyez les résultats et des captures d'écran, et je corrige.

## Plus tard (seulement si nécessaire)

- **Google Workspace** : essai gratuit de 14 jours, à créer au moment de tester Gmail.
- **Passerelle** (blocage pour les logiciels autres qu'Outlook) : demandera un nom de domaine (≈ 10 €/an) et un petit serveur loué (quelques euros par mois). Pas nécessaire pour commencer.
