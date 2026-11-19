# Changelog

Format : [Keep a Changelog](https://keepachangelog.com/fr/1.1.0/) — versions : [SemVer](https://semver.org/lang/fr/).

## [Non publié]

### Ajouté (2026-11-19) — lot 1, étape 1 : agent installé
- `Installer l'agent.cmd` / `SignatureManagerAgent.exe --installer [--console URL]` : installation pour l'utilisateur sans droits d'administrateur, démarrage automatique à l'ouverture de session **sans fenêtre**, relance dans les 5 minutes s'il est arrêté, une seule instance ; l'adresse de la console peut être fournie (déploiement sur plusieurs postes).
- L'agent devient une application Windows sans fenêtre ; lancé à la main, il ouvre sa fenêtre de messages comme avant (ou écrit dans la fenêtre du fichier .cmd) ; s'il tourne déjà en arrière-plan, un double-clic montre ce qu'il a fait récemment.
- `Retirer la signature Outlook` arrête l'agent et retire aussi le démarrage automatique et la copie installée.

### Ajouté (2026-11-19) — signature remise à l'envoi dans Outlook
- Agent, mode strict : **contrôle à l'envoi** dans Outlook classique. Au clic sur « Envoyer », si la signature officielle a été effacée ou remplacée, elle est remise (logo joint au message) ; jamais de doublon (signature reconnue même remise en forme par Outlook) ; jamais de blocage (en cas d'erreur, le message part tel quel). Abonnement à l'événement d'envoi d'Outlook depuis le processus de l'agent, interface lue dans la bibliothèque de types d'Outlook (T-43).
- Passerelle : `SignatureApplier.CheckOutgoing` (même logique, reconnaissance tolérante) partagée avec l'agent.
- Agent : connexion à Outlook même quand il n'est pas inscrit dans la table des objets actifs de Windows (création COM de l'instance ouverte, jamais de démarrage d'Outlook) ; nouvel essai toutes les 10 s tant qu'Outlook n'est pas rejoint ; « Diagnostic agent » indique le mode strict, l'état du contrôle à l'envoi (avec codes) et les 40 dernières lignes du journal.

### Ajouté (2026-11-18) — empêcher le changement de signature
- Passerelle : une **ancienne signature choisie dans le menu « Signature » d'Outlook classique** (repère `_MailAutoSig` de son éditeur) est remplacée par la signature officielle, logo compris, à sa place ; prudence : repère unique dans le message, 25 lignes au plus ; désactivable avec `SIGMGR_HANDWRITTEN=keep`. Situation **« Ancienne signature choisie dans Outlook »** dans Tester la passerelle.
- Agent : **mode strict** (case à cocher dans Postes (Outlook)) — les autres signatures sont retirées de la liste d'Outlook pour qu'on ne puisse plus les choisir ; mises de côté dans « Signatures masquées (Signature Manager) », jamais effacées, restaurées en décochant ou à la désinstallation (T-42).
- Agent : messages d'état affichés une seule fois tant que la situation ne change pas.

### Modifié (2026-11-18) — essai de l'agent Outlook simplifié
- Console, écran **Postes (Outlook)** : encadré **« Essayer dans votre Outlook »** en 3 étapes (agent détecté, signature choisie, Outlook rouvert), mis à jour tout seul. L'adresse est lue dans Outlook par l'agent ; l'utilisateur tape seulement son nom (fonction, société, téléphone facultatifs) ou choisit une personne de l'exemple ; le bouton **« Installer dans mon Outlook »** crée la fiche, publie et installe — plus besoin de « Publier » ni d'associer un compte à la main.
- Agent : messages en clair avec l'étape suivante, affichés seulement quand ils changent ; vérification toutes les 10 s tant que la signature n'est pas en place ; retrouve la console même si elle a changé de port (adresse notée par la console).
- Paquet Windows : fichier **COMMENCER ICI.txt** (démarrage en une page) ; guide réécrit (« En bref », étape 7, dépannage).

### Ajouté (2026-11-18, nuit) — signature tapée à la main
- Passerelle : une signature écrite par l'utilisateur sous sa formule de politesse (« Cordialement, » puis nom, titre, téléphone…) est **remplacée** par la signature officielle quand c'est clairement une signature ; la formule est gardée ; au moindre doute, rien n'est retiré (signature ajoutée en dessous). HTML (Outlook, Gmail…) et texte brut, réponses comprises (historique intact). Désactivable : `--handwritten keep` / `SIGMGR_HANDWRITTEN=keep` (T-41).
- Console : situation **« Signature tapée à la main »** dans Tester la passerelle (guide Windows, étape 2.3).

### Ajouté (2026-11-18, soir) — images choisies sur le PC
- Éditeur de modèles : bouton **Choisir une image sur le PC…** dans le bloc « Image / logo » (taille ajustée à 200 px de large au plus, proportions conservées, modifiable) et **Insérer une image du PC…** dans l'onglet Expert. Les adresses https restent possibles.
- Console : images conservées dans l'espace de travail (`assets/`), nom = empreinte du contenu ; seuls PNG, JPEG et GIF sont acceptés d'après le contenu réel, 1 Mo au plus (T-39).
- Publication : images embarquées dans le paquet signé (`assets/`) ; une image disparue bloque la publication avec un message clair.
- Agent Outlook classique : image déposée dans le dossier `Signature Manager_files` à côté de la signature (convention d'Outlook), référencée en relatif ; remise en place si elle est supprimée ou modifiée ; retirée à la désinstallation.
- Passerelle : option `--asset-base-url` / `SIGMGR_ASSET_BASE_URL` (adresse https d'hébergement des images) ; sans elle, les images du PC sont retirées des signatures ajoutées (T-40). « Tester la passerelle » affiche les images servies par la console.

### Ajouté (2026-11-17, soir) — DKIM et paquet de la passerelle
- Signature **DKIM** du message final (RFC 6376, rsa-sha256, relaxed/relaxed) implémentée sur le RSA natif de .NET ; en-tête inséré avant toute signature amont, replié à 78 colonnes, `From` sur-signé ; sous-domaines signés par la clé du parent ; message laissé intact si la signature est impossible pour un domaine qui l'attend. Vérifiée par MimeKit (unitaires) et dkimpy (après Postfix).
- Clés DKIM : génération (`dkim-keygen`), rotation sans interruption (`--rotate` puis `dkim-activate`), enregistrements DNS (`dkim-records`), reprise de clés PKCS#1, rechargement à chaud.
- **Jeton de soumission** (T-33) : en-tête secret ajouté par la règle de la plateforme, vérifié avant tout traitement ; refus 550 5.7.1 sinon ; jamais délivré (retiré par le module et par Postfix en sortie).
- **Paquet Linux** de la passerelle (`tools/package-gateway.sh`) : exécutable autonome, Dockerfile (image construite chez le client), configuration Postfix fermée par défaut et validée, compte de service, relance automatique du module, sonde de santé, secrets Docker pour la HA, unité systemd, guide `docs/GUIDE_PASSERELLE.md`.
- CI : test de l'image conteneur construite depuis le paquet (`tools/gateway-container.sh`, 28 vérifications) ; artefact `sigmgr-gateway-linux-x64`.

### Ajouté (2026-11-18) — mode expert (HTML)
- Éditeur de modèles : onglet **Expert (HTML)** — HTML saisi à la main avec les mêmes champs (`{{displayName}}`…), prérempli depuis les blocs, aperçu en direct, version texte facultative. Champs insérés échappés ; HTML assaini par liste blanche adaptée aux e-mails (HtmlSanitizer, MIT) : scripts, formulaires, cadres, feuilles de style, gestionnaires d'événements et liens `javascript:` retirés et signalés ; conseils de compatibilité (flex/grid, coins arrondis, images d'arrière-plan, SVG, positionnement, largeurs min/max, images sans texte alternatif ou en http).

### Ajouté (2026-11-18) — signatures temporaires
- Règles avec **période** (du … au …, dates incluses) : salon, congés, campagne. La publication contient le calendrier des changements ; la passerelle et l'agent appliquent puis retirent d'eux-mêmes la signature temporaire aux bonnes dates (minuit, fuseau de la console), sans republier, même hors ligne. Format de paquet compatible (champ `periods` facultatif).
- Console : colonne « Période » dans Règles ; « À la date du » dans Qui reçoit quoi (avec les dates de changement cliquables) ; « Date d'envoi » dans Tester la passerelle ; changements programmés dans Publications.
- La règle par défaut « Tous les utilisateurs » doit être permanente (une règle temporaire ne la remplace pas).

### Ajouté (2026-11-18) — agent Outlook classique
- `SignatureManagerAgent.exe` (Windows, livré avec la console) : récupère la publication signée, vérifie la clé et la version, installe la signature dans Outlook classique (dossier des signatures, signature par défaut des nouveaux messages et des réponses), la remet en place si elle est modifiée (vérification chaque minute et dès qu'un fichier change), continue hors ligne avec la dernière publication valide, se désinstalle en rétablissant les réglages d'origine. Spécification clean-room CR-001 (sources publiques).
- Console : écran **Postes (Outlook)** (état de chaque poste, version appliquée, corrections, association d'un compte hors annuaire à une personne).
- Paquet Windows : agent, « Diagnostic agent.cmd », « Retirer la signature Outlook.cmd » ; guide étape 6.

### Ajouté (2026-11-18) — console
- Écran **« Tester la passerelle »** : la console fait passer un message (expéditeur de l'annuaire, situation, format, texte) par le moteur réel de la passerelle, sur la configuration actuelle, et montre ce que reçoit le destinataire. Fonctionne sur le poste Windows, sans serveur.
- **Kit passerelle** : chaque publication se télécharge en une archive (paquet signé, clé publique, mode d'emploi) prête à importer sur la passerelle.
- Guide Windows réécrit en parcours de test pas à pas ; parcours vérifié automatiquement dans Chromium (nouveau job CI `console-chromium`).

- Passerelle : tests de robustesse (fuzzing MIME à graine fixe, imbrication et volumes extrêmes) : ni blocage ni plantage.

### Corrigé (2026-11-18)
- DKIM : signature invalide chez le destinataire pour un message contenant des lignes de plus de 998 caractères (Postfix les coupe après la signature). La signature est maintenant calculée sur le message tel que Postfix l'émet ; en-têtes trop longs exclus de la signature (message intact si c'est l'expéditeur). Vérifié avec Postfix 3.8.6 pour des lignes de 997 à 5 000 caractères.
- Configuration Postfix de la passerelle : `smtp_line_length_limit` fixé explicitement, protection contre la contrebande SMTP (`smtpd_forbid_bare_newline = normalize`).

### Modifié (2026-11-17, soir)
- Journal JSON de la passerelle lisible en français (accents non échappés).
- Test de bout en bout Postfix : 21 vérifications (DKIM, jeton).

### Ajouté (2026-11-17) — passerelle de signature (POC G1)
- `SigMgr.Gateway.Core` / `SigMgr.Gateway` : module milter C# pour Postfix ; application de la signature attendue (ajout, remplacement d'une signature modifiée ou d'un autre expéditeur, anti-doublon, placement sous la réponse) ; exclusions S/MIME, PGP, rapports, invitations, réponses automatiques ; contrôle d'intégrité des autres parties ; tampon anti-boucle authentifié (HMAC) ; fail-open (exception, budget de temps, module arrêté ou bloqué) ; rechargement à chaud de la politique signée.
- Test de bout en bout avec Postfix réel (`tools/gateway-e2e.sh`) exécuté en CI.

### Ajouté (2026-11-17) — console « mode poste »
- `SigMgr.Publishing` : compilateur de publication (règles + modèles + annuaire → variantes dédupliquées, empreintes, affectations par adresse, paquet signé).
- `SigMgr.Server` / `SignatureManager.exe` : serveur local et console web (qui reçoit quoi, éditeur de modèles avec aperçu en direct, règles, import d'annuaire CSV Excel, publications), données de démonstration fictives, clé de publication protégée par DPAPI, protections locales (127.0.0.1, Host, anti-CSRF, CSP).
- CI : paquet Windows autonome en artefact et test de fumée sur un runner Windows.

### Ajouté (2026-11-17) — premier code
- Solution .NET 10, dépendances verrouillées, CI GitHub Actions (build, tests, audit des vulnérabilités).
- `SigMgr.Signature.Core` : empreinte canonique des signatures, marqueurs de bloc, paquets de configuration signés ECDSA P-256 avec activation atomique.
- `SigMgr.Rendering` : moteur de rendu par blocs (HTML compatible clients mail + texte brut), champs dynamiques, conditions, validation.
- `SigMgr.Rules` : moteur de règles utilisateur / groupe / tous et compilation par adresse d'envoi.

### Modifié (2026-11-17)
- Réorientation multi-plateforme (ADR-010) : passerelle de signature auto-hébergée (ADR-011), routage et connecteurs par plateforme (ADR-012), annuaires et ciblage utilisateur/groupe/tous (ADR-013). ADR-001 remplacé ; ADR-002, 003, 006, 007, 008 révisés. Plan de POC, roadmap, compatibilité, questions, modèle de menaces et registre des licences mis à jour.

### Ajouté
- Phase 0 : audit du cahier des charges, vérifications techniques et licences, roadmap, plan de POC et critères GO/NO-GO, ADR initiaux (statut Proposé), modèle de menaces v0.1, stratégie de test, registre des composants tiers et registre clean-room.
