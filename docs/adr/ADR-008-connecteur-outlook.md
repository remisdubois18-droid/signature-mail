# ADR-008 — Connecteur Outlook classique

- **Statut** : Proposé (à confirmer par POC) — **intégré à ADR-012** le 2026-11-17
- **Date** : 2026-11-03
- **Liens** : cahier §12, §38 ; `docs/research/VERIFICATIONS.md` §3 ; CR-001 ; ADR-004 ; ADR-005

## Contexte

Objectif : la signature institutionnelle apparaît **pendant la rédaction** dans Outlook classique pour Windows, pour le compte principal, les boîtes partagées et les alias, y compris hors ligne, et le connecteur est déployable par MSI/GPO.

Faits vérifiés (détail et sources dans VERIFICATIONS.md) :
- New Outlook ne supporte pas les boîtes Exchange Server on-premise : **hors périmètre**.
- Outlook classique est supporté par Microsoft « jusqu'à au moins 2029 ». Office 2016/2019 (14/10/2025) et Office LTSC 2021 (13/10/2026) sont **hors support Microsoft** ; LTSC 2024 jusqu'au 09/10/2029 ; Microsoft 365 Apps suit la politique Modern Lifecycle.
- Les compléments COM/VSTO restent supportés dans Outlook classique mais pas dans New Outlook ; Outlook désactive automatiquement les compléments lents (résilience).
- Les compléments web Outlook côté serveur Exchange 2016/2019/SE plafonnent au requirement set Mailbox 1.5 ; Exchange 2013 n'est plus listé. `setSignatureAsync` (1.10) ne s'exécute que si le **client** supporte 1.10. Les événements Smart Alerts/OnMessageFromChanged sont documentés comme supportés en Outlook classique Windows avec Exchange SE, 2019 CU12+ et 2016 CU22+ ; pour `OnNewMessageCompose`, c'est une **inférence non confirmée**.
- Le dossier des signatures (`%APPDATA%\Microsoft\Signatures`) est documenté par Microsoft ; les clés de registre de signature par défaut (`NewSignature`/`ReplySignature`) ne sont documentées que par des sources secondaires : **à qualifier au labo**.

## Options

### A — Dépôt de fichiers de signature + signature par défaut (proposée)
Exécutable signé lancé à l'ouverture de session (GPO/tâche planifiée) puis périodiquement. Il récupère la tranche de l'utilisateur (Kerberos), vérifie la signature du paquet, écrit les fichiers `.htm`/`.txt` (et `.rtf` si nécessaire) dans le dossier de signatures, puis définit les signatures par défaut.
- Avantages : rien n'est chargé dans le processus Outlook (pas de résilience, pas de crash Outlook imputable) ; fonctionne avec toutes les versions d'Outlook classique et Exchange 2013 → SE ; fonctionne hors ligne ; approche éprouvée sur le marché (cf. CR-001, à titre de référence fonctionnelle uniquement).
- Inconvénients : pas de variation selon le destinataire au moment de la rédaction ; pas de bascule automatique de signature lors du changement de « De » vers une boîte partagée en automapping (l'agent Exchange corrige à l'envoi) ; mécanismes de registre non documentés officiellement → dépendance à des comportements observés.
- Risques : chemin localisé du dossier, interaction avec les signatures déjà définies par l'utilisateur, réinitialisation des valeurs par défaut lors de certaines mises à jour d'Outlook → POC 2.

### B — Complément COM/VSTO
- Avantages : insertion dynamique (changement de « De », destinataires).
- Inconvénients : chargé dans Outlook (stabilité, désactivation automatique si lent, temps de démarrage) ; technologie sans avenir côté New Outlook ; maintenance lourde.
- Rejeté pour la V1.

### C — Complément web Outlook à activation événementielle
- Avantages : modèle d'avenir de Microsoft ; réagit au changement d'expéditeur (`OnMessageFromChanged`).
- Inconvénients : ne couvre ni Exchange 2013, ni OWA on-premise, ni mobile ; dépend du niveau d'API du client ; déploiement on-premise et support d'`OnNewMessageCompose` non confirmés ; nécessite un hébergement HTTPS du complément joignable par les postes.
- **Non retenu pour la V1, à garder en veille** (prototype exploratoire possible après G1 sur Exchange 2019/SE).

## Décision (proposée)

Option A pour la V1, développée en **clean-room** (CR-001) tant que la licence produit n'est pas décidée.

## Conséquences

- Le connecteur ne contient aucun secret ; il ne reçoit que les données de l'utilisateur (ADR-005).
- L'agent Exchange reste indispensable pour Send As / Send on behalf depuis une boîte en automapping, et pour tout utilisateur sans connecteur.
- La GPO « Ne pas autoriser les signatures » ne doit **pas** être activée (elle empêcherait Outlook d'insérer notre signature) ; la protection contre la modification est assurée par Exchange, pas par le poste. À confirmer en POC 2.
- Le roaming des signatures (cloud) ne concerne pas les boîtes on-premise ; en environnement hybride, il devra être désactivé (valeur de registre documentée par des sources secondaires, à qualifier).

## Révision 2026-11-17 (ADR-010, ADR-012)

**Mise en œuvre (2026-11-18)** : agent Outlook classique `SigMgr.Agent` (spécification clean-room CR-001, sources publiques) — fichiers de signature + valeurs `NewSignature` / `ReplySignature` de `Common\MailSettings` (REG_EXPAND_SZ), verrou logiciel par réécriture, publication signée récupérée auprès de la console. Points 🟡 à confirmer sur le poste du commanditaire (Office 2019).

Ce connecteur devient **l'un des connecteurs de remplissage** : il sert Outlook classique pour Windows quelle que soit la messagerie (Microsoft 365, Exchange on-premise, IMAP). La réécriture périodique des fichiers de signature constitue le « verrouillage » côté poste ; l'imposition réelle est assurée par la passerelle (ADR-011). Pour Microsoft 365, le complément web Outlook (option C ci-dessus) remonte en priorité car il couvre aussi OWA, New Outlook, Mac et mobile : voir ADR-012.
