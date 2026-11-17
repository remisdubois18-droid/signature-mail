# ADR-010 — Réorientation : plateforme multi-messageries, signature imposée à l'envoi

- **Statut** : **Accepté** (arbitrages du commanditaire du 2026-11-17)
- **Date** : 2026-11-17
- **Remplace** : ADR-001 (enforcement centré Exchange). Révise ADR-002, ADR-003, ADR-007, ADR-008.
- **Liens** : `docs/QUESTIONS.md` (questions résolues), ADR-011, ADR-012, ADR-013

## Contexte

La phase 0 (2026-11-03) avait été construite autour d'Exchange Server on-premise, conformément au cahier des charges initial. Le commanditaire a recadré le besoin :

> Un outil qui **remplit automatiquement** la signature et surtout la **bloque**, pour **un utilisateur, un groupe d'utilisateurs ou tous les utilisateurs**, **sans dépendre de Microsoft Exchange**, viable pour **toutes les plateformes de mail**.

Arbitrages rendus le 2026-11-17 :

| Sujet | Décision |
|---|---|
| Hébergement | **Chez le client** (auto-hébergé : serveurs ou cloud du client) |
| Plateformes V1 | **Microsoft 365, Google Workspace, Exchange on-premise, autres serveurs SMTP** |
| Sens de « bloquer » | **Les deux** : remplie et réécrite régulièrement dans les logiciels **et** imposée à l'envoi |
| Visibilité à la rédaction | **Oui dès la V1** (connecteurs de remplissage par plateforme) |

## Constat technique qui structure tout

Aucune plateforme n'offre un verrouillage natif et universel de la signature dans le logiciel de l'utilisateur (Gmail n'a pas de verrou d'administration ; Outlook ne sait que désactiver les signatures). **Le seul blocage valable partout est à l'envoi**, sur le flux SMTP sortant : c'est le modèle documenté par Microsoft pour Exchange Online (« email add-on service » via connecteurs) et reproductible sur Google Workspace (routage sortant), Exchange on-premise (connecteur d'envoi via smart host) et tout MTA (relais).

## Décision

Le produit devient une plateforme en trois couches, indépendante de toute messagerie :

1. **Serveur central** (auto-hébergé) : annuaires multiples, modèles, règles de ciblage *utilisateur / groupe / tous*, publication signée. Inchangé dans son principe (ADR-005, ADR-006).
2. **Passerelle de signature** (auto-hébergée, haute disponibilité) : **cœur du blocage**. Tout le courrier sortant y transite ; elle vérifie, ajoute ou restaure la signature attendue (ADR-004), en fail-open interne. → ADR-011.
3. **Connecteurs de remplissage** par plateforme : écrivent la signature dans les logiciels (pour qu'elle soit visible à la rédaction et dans les éléments envoyés) et la **réécrivent périodiquement** si l'utilisateur la modifie. → ADR-012.

Les annuaires deviennent pluriels (AD/LDAP, Entra ID, Google Directory, import CSV). → ADR-013.

## Ce qui reste valable de la phase 0

| Élément | Statut |
|---|---|
| ADR-004 marqueur + empreinte attendue, sans secret côté client | **Valable**, appliqué par la passerelle au lieu de l'agent Exchange |
| ADR-005 configuration compilée (moteur de règles au centre seulement) | **Valable** : la passerelle reçoit le paquet complet, chaque connecteur sa tranche |
| ADR-006 paquets signés, activation atomique | **Valable** |
| ADR-009 licence produit | Toujours ouvert |
| Modèle de menaces, stratégie de test, checklist de release, registre des licences | Valables, à compléter (passerelle) |
| ADR-001 agent de transport Exchange | **Remplacé** : n'est plus le mécanisme de blocage. Pourra devenir un connecteur optionnel plus tard |
| ADR-008 connecteur Outlook classique (fichiers de signature) | **Valable** comme l'un des connecteurs (ADR-012) |
| Exigence « Exchange 2013 obligatoire » | **Caduque** comme exigence structurante : Exchange on-premise est couvert par la passerelle (smart host) quelle que soit la version capable de relayer vers un smart host ; Exchange 2013 n'est plus prioritaire |

## Conséquences et limites à assumer (à dire aux clients)

1. **La passerelle est sur le chemin du mail.** Fail-open interne (erreur de notre code ⇒ message transmis tel quel). Mais si **toutes** les instances sont arrêtées, la plateforme amont met les messages en file : **retard, pas de perte** tant que la panne est plus courte que la durée de nouvelle tentative de la plateforme. ⇒ Haute disponibilité (≥ 2 instances) et **procédure de contournement d'urgence** (désactiver le routage) obligatoires.
2. **Exposition réseau** : pour Microsoft 365 et Google Workspace, la passerelle doit être joignable depuis Internet en SMTP/TLS (DMZ ou cloud du client).
3. **Messages signés/chiffrés (S/MIME, PGP, IRM)** : jamais modifiés ; comptabilisés.
4. **DKIM** : toute modification après signature DKIM casse la signature. Le message doit être signé **après** la passerelle (retour vers la plateforme qui signe, ou signature par la passerelle).
5. **Éléments envoyés** : la signature ajoutée par la passerelle n'apparaît pas dans la copie « Envoyés » de l'expéditeur ; d'où l'intérêt des connecteurs de remplissage.
6. **« Autres serveurs SMTP »** : le blocage à l'envoi fonctionne dès que le serveur sait relayer vers un smart host ; le **remplissage** dans le logiciel dépend de l'existence d'une API par plateforme (évalué au cas par cas, ADR-012).
