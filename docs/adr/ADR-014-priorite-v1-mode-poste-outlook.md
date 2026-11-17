# ADR-014 — Priorité V1 : « mode poste » (signature forcée dans Outlook), passerelle ensuite

- **Statut** : **Remplacé par ADR-015** (2026-11-17) — le commanditaire ne peut pas monter de tenant d'essai ; l'analyse technique du forçage dans Outlook reste valable
- **Date** : 2026-11-17
- **Révise** : la priorisation d'ADR-010 (passerelle en premier). Ne remet pas en cause l'architecture cible.
- **Liens** : ADR-010, ADR-011, ADR-012, `lab/GUIDE_LABO_M365.md`

## Contexte

- Le commanditaire **ne dispose d'aucun laboratoire** et ne sait pas comment tester les méthodes serveur (passerelle, routage Microsoft 365 / Google, Exchange).
- La passerelle exige : un domaine public, un serveur exposé sur Internet (port 25, TLS), des réglages DNS (SPF, DKIM) et des modifications du routage de messagerie. C'est le composant le plus risqué (sur le chemin du mail) et le plus difficile à tester.
- Le commanditaire a demandé si l'on pouvait **détecter Outlook et y forcer directement la signature**. C'est possible :
  - Outlook classique Windows : complément COM qui intercepte l'envoi (`Application.ItemSend`, modification du message ou annulation de l'envoi), maintenu actif par stratégie de groupe (liste des compléments gérés) ;
  - Outlook Microsoft 365 (classique, New Outlook, web, Mac, mobile) : complément web déployé par l'administrateur, insertion à la rédaction (`OnNewMessageCompose` + `setSignatureAsync`), contrôle à l'envoi (Smart Alerts `OnMessageSend`, modes « bloquer » ou « blocage souple »), ajout à l'envoi (`appendOnSendAsync`) ;
  - agent poste qui réécrit en continu les réglages de signature d'Outlook.
- Un **tenant d'essai Microsoft 365 Business Standard** (gratuit 1 mois, 25 utilisateurs, Outlook de bureau inclus) et un PC Windows suffisent à tester tout cela, **sans serveur exposé ni domaine**.

## Décision proposée

1. **V1 = mode poste** : serveur central (console, modèles, règles utilisateur/groupe/tous, annuaires) + forçage dans Outlook (complément web, complément COM, agent poste). Aucune modification du flux de messagerie.
2. **V2 = mode complet** : ajout de la passerelle (ADR-011) pour couvrir les logiciels autres qu'Outlook (Gmail, applications mobiles natives, Thunderbird, applications métier SMTP). C'est le seul blocage garanti à 100 %, à proposer aux clients qui en ont besoin.
3. **Google Workspace** : remplissage par l'API Gmail possible en V1 (ou V1.x) ; le forçage à l'envoi pour Gmail relève de la passerelle (V2), faute de mécanisme officiel d'interception de l'envoi dans Gmail.
4. **Ordre de travail** :
   - d'abord ce qui ne demande aucun labo : moteur de rendu, moteur de règles, console, import CSV, paquets signés ;
   - ensuite, sur le tenant d'essai : complément web Outlook, puis complément COM et agent pour Outlook classique.

## Conséquences

- **Ce que le mode poste ne couvre pas**, à dire clairement aux clients : envoi depuis un logiciel sans notre module (Mail iPhone, Gmail, Thunderbird, PC personnel), applications qui envoient en SMTP, New Outlook avec Exchange on-premise (non supporté par Microsoft), Outlook web et mobile avec Exchange on-premise (compléments limités).
- Risques R-14, R-15, R-16 et R-18 (passerelle, DKIM, anti-boucle, exposition Internet) **sortent de la V1**.
- Nouveaux risques : complément désactivé ou contourné par l'utilisateur ; modification du message à l'envoi peu fiable dans certaines versions d'Outlook (à mesurer) ; correction automatique à l'envoi par le complément web **non confirmée** par la documentation (repli : bloquer l'envoi et demander de remettre la signature).

## Points à valider en POC (tenant d'essai)

| POC | Question |
|---|---|
| O1 — Complément web | Insertion à la rédaction sur Outlook web, New Outlook, classique, mobile ; à l'envoi, peut-on **corriger** automatiquement, ou seulement **bloquer** ? |
| O2 — Complément COM | `ItemSend` : restauration fiable de la signature dans le HTML, sans doublon, sur les versions d'Outlook disponibles ; impossible à désactiver pour l'utilisateur via la stratégie de groupe |
| O3 — Agent poste | Réécriture des fichiers et des signatures par défaut ; restauration après modification par l'utilisateur |
