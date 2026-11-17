# ADR-013 — Sources d'annuaire et ciblage utilisateur / groupe / tous

- **Statut** : Proposé
- **Date** : 2026-11-17
- **Liens** : ADR-010, ADR-005, cahier §14, §16

## Contexte

Le produit ne dépend plus d'Exchange ni d'Active Directory. Il doit obtenir, pour chaque expéditeur, les attributs de signature (nom, fonction, service, téléphones, adresse…) et ses groupes, quelle que soit la plateforme, et permettre de cibler **un utilisateur, un groupe ou tous**.

## Décision proposée

### Connecteurs d'annuaire (lecture seule)

| Source | Protocole / API | Plateformes typiques | Priorité V1 |
|---|---|---|---|
| Active Directory / LDAP générique | LDAPS (lecture, compte à droits minimaux) | Exchange on-premise, Zimbra, BlueMind, OpenLDAP | V1 |
| Microsoft Entra ID | Microsoft Graph (application, permissions de lecture utilisateurs/groupes) | Microsoft 365 | V1 |
| Google Workspace Directory | Admin SDK Directory API (compte de service, délégation au niveau du domaine, lecture) | Google Workspace | V1 |
| Import fichier (CSV) | Téléversement par la console | Toute plateforme sans annuaire exploitable | V1 |
| SCIM (provisionnement poussé) | SCIM 2.0 | Fournisseurs d'identité | Après V1 |

Toutes les sources alimentent un **modèle d'annuaire normalisé** unique : `Personne` (identifiant stable, adresses d'envoi : principale, alias, boîtes partagées autorisées), attributs normalisés, `Groupe` (membres résolus, imbrication aplatie), `Unité` (OU / unité organisationnelle).

Les secrets de connexion (mot de passe LDAP, clé de compte de service Google, secret ou certificat Entra) sont stockés chiffrés (cf. `SECURITY.md`), jamais en clair.

### Ciblage

Une **règle** associe une cible à un modèle (et à ses variantes). Cibles possibles :
- **Tous** (règle par défaut, obligatoire) ;
- **Groupe** (groupe d'annuaire, unité organisationnelle, ou groupe défini dans la console) ;
- **Utilisateur** (une personne ou une adresse d'envoi précise, ex. boîte partagée) ;
- **Exceptions** (exclure un utilisateur ou un groupe d'une règle, ou « aucune signature » pour des comptes techniques).

Résolution déterministe : priorité explicite unique par règle ; la plus spécifique gagne à priorité égale interdite (validation à la saisie) ; la règle « Tous » s'applique en dernier recours. Le résultat est compilé par adresse d'envoi (ADR-005) et diffusé identiquement à la passerelle et aux connecteurs.

### Option « verrouillage » par cible

Chaque règle porte un niveau de verrouillage choisi par l'administrateur :
- **Imposée** : la passerelle restaure la signature à l'envoi et les connecteurs la réécrivent périodiquement (défaut) ;
- **Remplie seulement** : connecteurs uniquement, l'utilisateur peut la modifier, la passerelle n'intervient pas ;
- **Aucune** : pas de signature gérée.

## Conséquences

- Un utilisateur présent dans deux sources (ex. hybride AD + Entra) doit être rapproché par une clé configurable (adresse principale par défaut).
- Les champs manquants utilisent les valeurs de repli des modèles ; jamais de ligne vide.
