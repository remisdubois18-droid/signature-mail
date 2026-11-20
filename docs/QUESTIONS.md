# Questions au commanditaire

- **Mise à jour** : 2026-11-20 (questions Q-UX-01 à 04, Q-L1-09 modifiée).
- Les identifiants sont **stables** : une question résolue garde son numéro et passe en « Résolues / closes ». Les nouvelles questions prennent les numéros suivants.
- Sans réponse à une question IMPORTANTE ou NON BLOQUANTE, l'hypothèse indiquée s'applique (`docs/ASSUMPTIONS.md`).

## Lot 1 — questions ouvertes (2026-11-19, issues des six chantiers ; choix par défaut entre parenthèses)

Aucune ne bloque l'essai ; elles orientent les prochaines versions. Détails dans `docs/chantiers/*.md`.

| N° | Question | Choix actuel |
|---|---|---|
| Q-L1-01 | Rôles distincts dans la console (ex. « Communication » qui modifie les modèles sans gérer comptes et postes) ? | un seul rôle « administrateur » |
| Q-L1-02 | Connexion des administrateurs avec leur compte Windows (Kerberos) plutôt qu'un mot de passe propre ? | mot de passe propre à la console |
| Q-L1-03 | Restauration de la console sur un **autre** serveur (panne matérielle) : export de la clé de publication protégé par mot de passe ? | même serveur uniquement |
| Q-L1-04 | Port par défaut de la console partagée | 5443 |
| Q-L1-05 | Conservation des sauvegardes et du journal de sécurité (RGPD) | 14 jours |
| Q-L1-06 | Délai d'alerte « poste sans nouvelles » | 24 h (réglable ; 72 h évite les alertes du lundi) |
| Q-L1-07 | Alerte par e-mail au service informatique ; retrait automatique des postes non vus depuis 90 jours ? | non (écran seulement) |
| Q-L1-08 | Icônes de réseaux sociaux fournies par le logiciel ? | non (droits sur les logos) : l'utilisateur ajoute les siennes |
| Q-L1-09 | Quitter l'éditeur : enregistrement automatique ou question « Enregistrer ? » | **changé le 20/11** : la console demande « Enregistrer et continuer / Quitter sans enregistrer / Rester » (plus d'enregistrement silencieux) |
| Q-L1-10 | Largeur maximale d'une bannière | 600 px |
| Q-L1-11 | Lire directement les fichiers Excel `.xlsx` (nouvelle dépendance) ? | CSV (Excel « Enregistrer sous CSV ») |
| Q-L1-12 | Active Directory multi-domaines, photos (`thumbnailPhoto`), Microsoft Entra ID / Google dès le lot 1 ? | un domaine, sans photo ; Entra ID et Google au lot 2 |
| Q-L1-13 | Seuil de confirmation d'une synchronisation AD massive | 3 personnes ou 10 % désactivées |
| Q-L1-14 | Retour arrière : rétablir aussi l'annuaire de l'époque ? Durée de l'historique des versions ? | non ; pas de purge automatique |
| Q-L1-15 | Export « Qui reçoit quoi » : CSV suffisant ou vrai `.xlsx` ? | CSV |
| Q-L1-16 | Nom de l'organisation dans les signatures ; fuseau par défaut « France métropolitaine » ; « Tester la passerelle » dans le menu pendant le lot 1 ? | champ « Société » ; fuseau de l'ordinateur ; entrée secondaire |

## Parcours UX (2026-11-20) — décisions **validées par le commanditaire le 2026-11-20**

Aucune ne change qui reçoit quoi, l'ordre d'évaluation des affectations, les périodes, les exceptions, le verrouillage ni les droits de publication. Détails : `docs/chantiers/UX2.md` et `docs/chantiers/ux-*.md`.

| N° | Question | Choix actuel |
|---|---|---|
| Q-UX-01 | « Publier » : la revue d'impact est-elle toujours affichée, ou peut-on la désactiver comme l'ancienne confirmation ? | toujours affichée (l'option « Demander une confirmation » des Paramètres est retirée) |
| Q-UX-02 | Revue et vérification d'une affectation : une adresse « change de signature » quand le modèle reçu change ; un simple changement de contenu du même modèle est-il compté à part ? | revue d'impact : compté à part (« signature mise à jour ») ; formulaire d'affectation : seul le changement de modèle compte |
| Q-UX-03 | Désactiver ou supprimer une affectation depuis la liste : enregistré après confirmation (bilan des personnes touchées), sans publier — ou passage obligé par le formulaire ? | enregistré après confirmation, sans publier |
| Q-UX-04 | Publication pendant qu'un collègue modifie : la console refuse de publier une configuration modifiée après la vérification et actualise le bilan. Faut-il aussi un verrou « un seul administrateur à la fois » ? | pas de verrou ; bilan actualisé |

## Résolues le 2026-11-18

| ID | Question | Réponse / décision |
|---|---|---|
| Q-I20 | Livraison de la passerelle | **Paquet** : le client construit l'image chez lui à partir du Dockerfile livré ; une image prête ne sera envisagée qu'après validation juridique (licences Postfix / Ubuntu). Réponse du commanditaire : « oui pour le paquet ». |

## Résolues le 2026-11-17

| ID | Question | Réponse / décision |
|---|---|---|
| — | Où tourne la passerelle ? | **Chez le client** (ADR-010) |
| — | Plateformes V1 ? | **Microsoft 365, Google Workspace, Exchange on-premise, autres SMTP** |
| — | Sens de « bloquer » ? | **Les deux** : réécrite dans les logiciels **et** imposée à l'envoi |
| — | Visible à la rédaction en V1 ? | **Oui** |
| Q-B03 | DLL Exchange pour compiler l'agent | **Close** : plus d'agent Exchange en V1 |
| Q-I05 | PostgreSQL ou SQL Server | **Close** : PostgreSQL (ADR-003 révisé) |
| Q-I06 | Hébergement Windows Server | **Résolue** : conteneurs Linux d'abord, service Windows possible (ADR-007 révisé) |
| Q-I09 | Ordre des POC Exchange 2013 / 2019 | **Close** : sans objet (la passerelle passe en premier) |
| Q-I10 | Multi-forêts | **Résolue** : plusieurs sources d'annuaire par installation (ADR-013) ; une seule organisation cliente |
| Q-N06 | Edge Transport | **Close** : sans objet |

## À CONFIRMER EN PRIORITÉ

**Q-I17 — Feu vert pour le socle commun.** Je peux démarrer maintenant la partie indispensable dans tous les cas (rendu, règles utilisateur/groupe/tous, paquets signés, console, import CSV), entièrement testée ici, sans aucune action de votre part.

**Q-I18 — Phase pilote (action de pilotage, pas technique).** À terme, il faudra :
- soit **un premier client pilote**, dont l'équipe informatique teste sur quelques utilisateurs en suivant nos guides ;
- soit **un testeur mandaté**, quelques jours de prestation.

Il n'y a pas d'urgence : ce n'est pas nécessaire avant que le socle et la passerelle soient prêts.

**Q-I16 / Q-B05** : *closes* — le commanditaire ne peut pas monter de laboratoire (ADR-015). Q-B02 et Q-B04 sont transférées à la phase pilote.

## BLOQUANT (pour les POC d'intégration ; les POC locaux avancent sans)

**Q-B02 — Environnements de test.**
Les POC d'intégration ne peuvent pas tourner dans mon environnement de développement. Il me faut :
- un **tenant Microsoft 365 de test**, avec un compte administrateur pour créer les connecteurs, la règle de flux et déployer le complément ;
- un **domaine Google Workspace de test**, avec un super administrateur pour le routage et la délégation au niveau du domaine ;
- plus tard, un **labo Exchange on-premise** (2019 ou SE) et un **Zimbra** de test (priorité plus basse) ;
- un moyen d'y exécuter le code : par exemple un runner GitHub Actions auto-hébergé, ou des scripts que vous lancez.

**Q-B04 — Domaine public et hôte exposé pour la passerelle de test.**
Microsoft 365 et Google ne peuvent remettre le courrier qu'à une passerelle **joignable depuis Internet**. Il faut :
- un nom DNS public sous un domaine que vous contrôlez ;
- le port 25 entrant ouvert ;
- un certificat TLS public ;
- la possibilité de publier les enregistrements SPF et DKIM du domaine de test.

Mon environnement de développement ne peut pas recevoir de SMTP entrant.

## IMPORTANT

**Q-B01 — Note de cadrage V3** *(reclassée en IMPORTANT)*. Elle n'a jamais été fournie. Est-elle encore pertinente après la réorientation ? Si oui, merci de la déposer dans `docs/reference/`.

**Q-I01 — Licence du produit.** Je recommande une licence **propriétaire** (ADR-009). Nouveau point : la passerelle embarquerait Postfix, sous EPL-2.0 ou IPL-1.0. C'est un programme séparé et non modifié, mais une **validation juridique** est nécessaire avant toute distribution.

**Q-I02 — Périmètre de l'imposition.** Faut-il imposer la signature seulement si le message a au moins un destinataire externe (H-006, mon choix par défaut) ? Ou faut-il aussi faire passer les messages internes par la passerelle ?

**Q-I03 — Envoyer en tant que / de la part de.** Quelle signature appliquer depuis une boîte partagée ?
- celle de la boîte (H-007) ;
- celle de la personne ;
- une signature combinée.

**Q-I04 — Comportements de messagerie.**
- Où réinsérer la signature dans une réponse : sous la réponse (mon choix par défaut) ou en fin de message ?
- Faut-il une signature courte pour les réponses ?
- Les invitations de calendrier doivent-elles être signées ? Par défaut : non (H-009).

**Q-I07 — Certificat de signature de code.** Il sert à signer l'agent Outlook classique, le MSI, les scripts et les images de conteneurs. Qui le fournit ?

**Q-I08 — Images de la signature.** Deux possibilités :
- images embarquées dans le message ;
- images hébergées sur un serveur public du client, que les destinataires chargent.

Je recommande que ce soit configurable par le client, avec les images embarquées par défaut.

**Q-I11 — Outillage MSI (WiX).** Le MSI ne concerne plus que l'agent Outlook classique. Acceptez-vous le coût récurrent de la « maintenance fee » de WiX ?

**Q-I12 — Exposition Internet de la passerelle chez les clients.** Pour Microsoft 365 et Google, la passerelle doit recevoir le courrier depuis Internet (DMZ ou cloud du client). Est-ce acceptable pour vos clients cibles, ou faut-il prévoir une variante, par exemple une passerelle dans le cloud du client uniquement ?

**Q-I13 — Corpus de messages réels anonymisés.** Pouvez-vous fournir des exemples de messages produits par vos clients, en HTML, réponses et transferts, depuis Outlook, Gmail et mobiles ? Ils servent à tester la passerelle. À défaut, je les génèrerai depuis les environnements de test (Q-B02).

**Q-I14 — Remise des messages après la passerelle.**
- Pour Google Workspace, la passerelle doit **remettre elle-même** les messages et les **signer en DKIM**, car Google déconseille le retour par son relais.
- Pour Microsoft 365 et Exchange, je recommande le **retour vers la plateforme**.

Validez-vous ce mode, sachant qu'il implique de gérer des clés DKIM par domaine dans le produit ?

**Q-I15 — « Autres » messageries visées.** Lesquelles précisément : Zimbra, BlueMind, hébergeurs (OVH, Infomaniak, IONOS…), autres ? Le blocage à l'envoi fonctionne dès qu'un relais sortant est configurable. Le remplissage dans le logiciel dépend de l'API de chaque plateforme.

**Q-I19 — Jeton de soumission et Google Workspace.** La passerelle exige par défaut un en-tête secret ajouté par la règle de la plateforme (les adresses d'envoi de Google et de Microsoft sont partagées par tous leurs clients : sans ce secret, un autre client pourrait faire signer du courrier à votre nom, T-33). Microsoft 365 et Exchange savent ajouter un en-tête dans une règle. Pour Google, je dois **vérifier sur la documentation officielle** que la règle de routage permet d'ajouter un en-tête personnalisé avec une valeur ; si ce n'est pas le cas, je proposerai une autre preuve d'origine (à étudier). Rien à faire de votre côté pour l'instant : je vous informe du point.

**Q-I20** : *résolue le 2026-11-18* (voir le tableau en tête) — livraison en paquet.

## NON BLOQUANT

**Q-N01 — Nom du produit** (nom de travail « Signature Manager », H-001).

**Q-N02 — Langue de la console** : français d'abord, traduisible (H-002).

**Q-N03 — Seuils de performance** : propositions dans `docs/POC_PLAN.md`. Je redemanderai validation s'ils doivent devenir contractuels.

**Q-N04 — Rétention par défaut** : audit 1 an, journaux de la passerelle 30 jours (H-015).

**Q-N05 — Double validation des publications** dès la V1 ? Par défaut : après V1.

**Q-N07 — Accès réseau de l'environnement de développement.** Ces sites ne sont pas joignables d'ici :
- learn.microsoft.com, support.google.com, developers.google.com ;
- postfix.org, doc.bluemind.net, wiki.zimbra.com.

Les vérifications sont passées par des sources secondaires fidèles : dépôts sources, miroirs, extraits. Les autoriser permettrait de relire les pages exactes avant toute décision contractuelle.
