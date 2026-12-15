# Changelog

Format : [Keep a Changelog](https://keepachangelog.com/fr/1.1.0/) — versions : [SemVer](https://semver.org/lang/fr/).

## [Non publié]

### Sécurité (2026-12-15) — correctifs issus de l'audit du 14 décembre
- **Comptes des postes vérifiés par Windows** (audit L1-02 et L1-03, choix du 15/12) : en console partagée, chaque PC
  prouve la session Windows ouverte (authentification Windows, Kerberos, `POST /api/agent/identity`, le poste restant
  identifié par son secret). La console la rattache à la fiche Active Directory (SID, sinon identifiant ou nom
  d'utilisateur principal, jamais en cas d'ambiguïté) et ne sert plus que les signatures de cette personne, des boîtes
  qu'elle utilise par délégation dans Exchange (`msExchDelegateListBL`, `publicDelegatesBL`) et des boîtes partagées ;
  « Mes coordonnées » n'ouvre que ses propres fiches. Les comptes qu'Outlook déclare sans preuve ne reçoivent rien et
  sont signalés (« Compte non vérifié par Windows »). NTLM refusé (relayable). Session prouvée valable 30 jours.
  Réglage dans Postes : Automatique (vérifiés quand la console tourne sous Windows et qu'une synchronisation Active
  Directory a rapporté les comptes Windows), Vérifiés, Déclarés. Sans SID (console hors de Windows), seul le nom
  principal, domaine compris, est reconnu. Negotiate n'est traité que sur ce point d'entrée (pas d'oracle de mots de
  passe pour un client anonyme) ; le mode strict suit aussi les comptes vérifiés. La synchronisation AD lit `objectSid`, `sAMAccountName`, `userPrincipalName` et les délégations.
  Nouvelle dépendance : Microsoft.AspNetCore.Authentication.Negotiate (MIT, Microsoft). Remplace la limite « comptes
  déclarés » et la délégation non couverte notées ci-dessous.
- **Paquet propre à chaque poste** (console partagée) : un poste ne reçoit plus les signatures de tout le parc, seulement
  celles de ses comptes Outlook (adresses et alias de leurs fiches, correspondances) et des boîtes partagées, signées par
  la console pour lui ; images communes. Toutes les versions servies aux postes sont filtrées ; la publication complète
  reste réservée aux administrateurs (kit de la passerelle). Compte ajouté ou fiche modifiée : le poste reprend le paquet
  de la même publication au cycle suivant (empreinte du périmètre transmise au passage). Le poste efface ensuite les
  paquets complets reçus avant la mise à jour. Seules la dernière publication et la précédente sont servies aux postes.
  Mode poste inchangé. **Limites connues** : un poste resté sur une version antérieure de l'agent reçoit déjà le paquet
  limité, mais ne le reprend pas quand ses comptes changent (nouveau compte couvert à la publication suivante) ; une boîte d'un collègue utilisée en
  « envoyer de la part de » sans être ouverte comme compte dans Outlook n'est plus couverte (les boîtes partagées le
  restent) : adresses déléguées à déclarer par l'administrateur, prévu avec la validation des comptes.
- **Clé d'enrôlement limitée dans le temps** (une vague d'installation) : 14 jours par défaut, de 1 à 90 jours au choix
  (Comptes et sécurité). Une clé expirée ne permet plus d'équiper de PC (refus noté au journal, sans blocage de
  l'adresse) ; un poste déjà enregistré dont le script d'ouverture de session garde l'ancienne clé continue de
  fonctionner, sans même examiner la clé (son secret suffit). Une clé d'une version précédente reste valable 14 jours
  à partir de la mise à jour, puis expire comme les autres.
- **Enrôlement** : la clé d'enrôlement seule ne permet plus de prendre la place d'un poste déjà enrôlé (même
  identifiant). Une réinstallation présente le secret actuel du poste, qui le garde (pas de rotation à chaque ouverture
  de session) ; sinon refus `409`, noté au journal de sécurité. Un vrai poste dont le secret est perdu ou illisible (mot
  de passe Windows réinitialisé, profil restauré) prend alors une nouvelle identité et s'enregistre seul ; l'ancienne
  ligne de « Postes » reste sans nouvelles jusqu'à son retrait.
- **Agent Outlook** : si le contrôle à l'envoi échoue après avoir joint les images de la signature, ces pièces jointes
  cachées sont retirées (le message part tel qu'il était, sans images orphelines).
- **Restauration d'une sauvegarde** : si la bascule échoue après la mise de côté des données actuelles, celles-ci sont
  remises en place (la console n'est plus laissée sans dossier de données).
- **Passerelle, DKIM** : DKIM activé mais aucune clé pour le domaine expéditeur → message laissé intact (comme une clé
  inutilisable), au lieu d'un corps modifié sans signature DKIM qui échouerait probablement à DMARC.
- **Passerelle, envoi séparé désactivé par défaut** (`SIGMGR_SPLIT_ENABLED=no`) : une coupure entre les deux remises peut
  produire un doublon chez les destinataires extérieurs ; à activer explicitement, pas pour un premier pilote.

### Sécurité (2026-12-14) — CI de nouveau verte
- **System.Text.Json 10.0.15 → 10.0.16** (et les autres paquets Microsoft 10.0.x alignés) : deux failles de gravité
  haute publiées début décembre (GHSA-jhxf-6qff-p2jg, GHSA-mr7c-36pq-2g89) faisaient échouer la restauration verrouillée,
  donc toute la CI depuis le 25/11. Fichiers de verrouillage régénérés ; plus aucun paquet vulnérable connu.

### Amélioré (2026-12-14)
- **Fiche d'une campagne 20 fois plus rapide** (3 000 personnes : 4,3 s → 0,2 s) : la signature d'une adresse ne
  compile plus toute l'organisation, seulement les fiches qui portent cette adresse.

### Corrigé (2026-12-14)
- CI : test de fumée Windows (publication envoyée en JSON) ; parcours Chromium « messages internes » et « annuaire »
  qui n'attendaient pas la fin de l'enregistrement.
- Tests de la bannière de Noël (`BrouillonsEnvoiTests`, parcours `refonte-parcours`) : dates fixes en décembre 2026, faux
  depuis le 1er décembre (le bilan part d'aujourd'hui une fois la période commencée). La campagne est désormais placée
  l'année suivante, jours de la semaine calculés.

### Ajouté (2026-11-25) — une signature pour les collègues, une autre pour l'extérieur
- **« Pour quels messages ? »** (Destinataires et périodes, étape « Quand ? ») : tous les messages, **messages internes
  seulement** (tous les destinataires dans l'organisation) ou **messages vers l'extérieur seulement**. Pour ces messages, la
  signature prévue pour eux passe avant les autres (un compte « sans signature » le reste toujours). Carte « Messages :
  internes seulement », couleur à part dans la frise ; les bannières peuvent aussi être réservées à un type de message.
- **Domaines de l'organisation** (Réglages → Messages internes) : repris tout seuls de Personnes et services, complétés à la
  main (une annexe, un ancien domaine).
- **Sur le PC** : Outlook montre la signature habituelle pendant l'écriture ; **à l'envoi**, si tous les destinataires
  (À, Cc, Cci) sont de l'organisation (domaines, ou annuaire Exchange), l'agent met la signature des messages internes. Dès
  qu'un destinataire est extérieur, ou au moindre doute : la signature habituelle. Elle est aussi proposée dans Outlook
  (Insérer › Signature : « Signature Manager (messages internes) »), jamais par défaut ; le mode strict attend la signature
  qui correspond au type de message. « Aujourd'hui je travaille pour… » ne vaut que pour les messages vers l'extérieur.
- **Passerelle : envoi séparé** — un message adressé à la fois à des collègues et à des personnes extérieures part en deux
  exemplaires, chacun avec sa signature ; « À », « Cc » et l'identifiant du message sont identiques, l'expéditeur garde un
  seul exemplaire dans ses éléments envoyés. Si la copie ne peut pas partir, tout le monde reçoit la signature vers
  l'extérieur : rien n'est perdu. Sans passerelle, un message mixte part avec la signature vers l'extérieur pour tous.
  Vérifié avec un vrai Postfix (`tools/gateway-e2e.sh` : 35/35).
- « Pourquoi cette signature », la fiche d'une personne, « Signature de chacun », le bilan d'envoi et l'export indiquent
  la signature des messages internes quand elle diffère. Diagnostic de l'agent : domaines internes, signature interne de
  chaque compte.
- Tests : 671 (dont 8 contre OpenLDAP) ; nouveau parcours Chromium « signature interne / externe ».

### Ajouté (2026-11-24) — « Destinataires et périodes » lisible d'un coup d'œil, jours de la semaine, boîtes partagées
- **Une carte par signature** : miniature, qui la reçoit (groupes ●, personnes ◆, « Tout le personnel »), exceptions
  barrées, quand (« Tout le temps », dates, jours), nombre de personnes, **« Changer qui la reçoit »** et **« Changer les
  dates »** (le formulaire s'ouvre directement à la bonne étape). Une **frise de trois mois** montre chaque signature et
  bannière dans le temps, avec aujourd'hui marqué. Bannières et brouillons à part.
- **Plus d'ordre à gérer : la plus précise l'emporte.** Une personne nommée passe avant son groupe, qui passe avant tout
  le personnel ; pendant ses dates (ou ses jours), une campagne passe avant une signature permanente ; un compte « sans
  signature » le reste toujours. « Changer l'ordre » et « place dans la liste » disparaissent.
- **« À décider »** : seul cas où l'on vous demande, des personnes dans deux groupes qui ont chacun leur signature
  (« 12 personnes sont à la fois dans « Ventes » et dans « Conservatoire » ») ; un clic sur la signature voulue.
- **Avertissement au moment de choisir les destinataires** : « 32 personnes reçoivent déjà « Conservatoire » : elles
  recevront « Pôle Culture » à la place », qui garde une signature plus précise et pourquoi ; si le groupe a déjà sa
  signature, la question est posée tout de suite (« les faire passer à celle-ci » / « elles la gardent »).
- **Signature selon le jour de la semaine** (« Certains jours de la semaine » : Lun … Dim) : par exemple « Pôle Culture »
  le lundi et le mardi, « Pôle Sport » les autres jours. Le PC change de signature dès minuit, sans attendre la console ;
  la passerelle suit aussi le jour.
- **« Aujourd'hui je travaille pour… »** (clic droit sur l'icône près de l'horloge) : une personne qui travaille pour
  plusieurs services choisit sa signature de la journée ; « Automatique (selon le jour) » revient à la signature prévue ;
  le choix est oublié le lendemain. Ses signatures possibles sont aussi dans Outlook (Insérer › Signature,
  « Signature Manager - … ») et le mode strict les accepte. Proposé seulement aux personnes qui ont vraiment plusieurs
  services (pas « tout le personnel » quand un groupe a sa signature, ni les campagnes datées).
- **Boîtes partagées** : ajoutée comme compte dans Outlook, chaque compte a sa propre signature par défaut (changer « De »
  change la signature) ; choisie dans « De » sur le même compte, la signature du message est remplacée à l'envoi par
  celle de la boîte (ou retirée pour « aucune signature »), avec ou sans mode strict. À la désinstallation, chaque compte
  retrouve sa signature.
- « Pourquoi cette signature ? » et la fiche d'une personne parlent simplement (« son nom figure dans… », « passe ces
  jours-là avant… »), sans numéro d'ordre. Diagnostic de l'agent : adresse de chaque compte, choix du jour.
- **À savoir** : un agent d'une version antérieure applique une règle « certains jours » tous les jours : installer le
  nouvel agent avant d'utiliser les jours de la semaine. Les espaces existants passent à la nouvelle priorité : le bilan
  d'envoi liste les personnes qui changent de signature avant tout envoi.
- Tests : 639 (dont 8 contre OpenLDAP), 39 nouveaux (moteur, paquet, passerelle, API « À décider », agent, de la console à
  l'agent selon le jour) ; nouveau parcours Chromium « Destinataires en cartes ».

### Corrigé (2026-11-24) — « Retirer la signature Outlook » ne fait plus perdre sa signature personnelle
- Outlook recopie dans **chaque compte** la signature imposée par l'agent ; la désinstallation ne rétablissait que le
  réglage commun : les comptes restaient sur la signature de l'agent, supprimée, et la signature personnelle n'était plus
  utilisée (son fichier, lui, était intact). Désormais l'agent **note la signature par défaut de chaque compte** à son
  installation et la **rétablit** à la désinstallation ; à défaut (installation plus ancienne), il remet la signature
  personnelle (celle d'avant, celle qu'il complétait, ou la seule autre signature du poste). Un choix fait par la
  personne n'est jamais modifié ; seules les signatures créées par l'agent (« Signature Manager… ») sont retirées.
- Pour un poste déjà touché : relancer « Retirer la signature Outlook » (nouveau paquet) remet la signature personnelle.
- Diagnostic de l'agent : signature par défaut de chaque compte Outlook. Tests : 3 (désinstallation complète, poste déjà
  désinstallé, choix de la personne conservé).

### Ajouté (2026-11-23) — une application Windows comme les autres (menu Démarrer, icône près de l'horloge)
- **Icône de l'agent près de l'horloge** (agent installé, en arrière-plan) : infobulle « Signature Manager » et état ;
  clic droit : ligne d'état (« Signature à jour (envoi n° 3) », « Console injoignable… »), **« Mes coordonnées… »**
  (aussi au double-clic), **« Ouvrir la console de signatures »** (seulement quand la console est sur ce PC), « Masquer
  cette icône jusqu'à la prochaine ouverture de session ». Pas d'icône en diagnostic ni au double-clic.
- **Console installée sur le PC comme une application** : « Installer la console sur ce PC » (`--installer-poste`)
  la copie dans le profil, la démarre **à l'ouverture de session sans fenêtre noire** et ajoute **« Signature Manager
  (console) »** au menu Démarrer (`--ouvrir` : ouvre la console, la démarre si besoin). Données inchangées (même dossier).
  « Retirer la signature Outlook » retire aussi la console installée (données conservées). Double-cliquer
  SignatureManager.exe garde la fenêtre noire ; si la console tourne déjà, elle est simplement ouverte.
- **Plus aucune fenêtre noire à laisser ouverte** : un double-clic sur SignatureManager.exe démarre la console en
  arrière-plan et l'ouvre dans le navigateur (si elle tourne déjà, elle est simplement ouverte) ; un double-clic sur
  SignatureManagerAgent.exe démarre l'agent en arrière-plan (icône à côté de l'horloge, message de confirmation). Les
  fichiers « Installer… » se ferment tout seuls (ils ne s'arrêtent qu'en cas d'erreur) : les fermer n'arrête rien.
  L'ancienne fenêtre de messages reste disponible pour un diagnostic : option `--fenetre` (ou lancement depuis une
  invite de commandes).
- Icône (enveloppe et stylo) pour les deux programmes, les raccourcis et la zone de notification.
- Agent : Windows Forms pour l'icône de notification (programme de l'agent : environ +14 Mo). Console : programme sans
  fenêtre propre (elle ouvre sa fenêtre de messages au double-clic) ; en ligne de commande, `start /wait` pour attendre
  la fin de `--installer-service` (guide d'installation client mis à jour).
- Tests : 16 tests (options, état affiché, console locale ou non, pas de double démarrage).

### Modifié (2026-11-23) — gestion des signatures simplifiée, place du logo, bannière non cliquable
- **Signatures et bannières** : trois boutons en haut (Créer une signature, Ajouter une bannière, Retirer ou remplacer
  une image) ; **« En ce moment »** dit en une phrase qui reçoit quelle signature aujourd'hui et ce qui est programmé ;
  une ligne par signature (aperçu, qui la reçoit, **Modifier la signature**, **Changer qui la reçoit**, menu ⋯) ; les
  explications « avant / après » sont repliées (« Comment ça marche ? »).
- **Éditeur** : « Ce qui apparaît dans la signature » d'abord (logo, coordonnées affichées, couleurs, bannière, nom et
  police) ; la **mise en page détaillée** (chaque élément) et les **réglages avancés** (type de signature, HTML) sont
  repliés et s'ouvrent quand on en a besoin (erreur à corriger, « Taille… », signature presque vide).
- **Logo** : **place** au choix — à gauche, au-dessus, à droite ou en dessous du texte (bannière, trait, liens et
  mentions restent en bas sur toute la largeur) —, **taille** petit / moyen / grand, lien au clic facultatif.
- **Bannière** : le **lien au clic est facultatif** (vide : l'image n'est pas cliquable, la version texte n'indique
  pas d'adresse).

### Ajouté (2026-11-23) — « Mes coordonnées » : chacun complète ses informations depuis son PC
- **Fenêtre « Mes coordonnées »** ouverte par le PC (menu Démarrer « Mes coordonnées (signature) » une fois l'agent
  installé, « Mes coordonnees » dans le dossier du paquet, et **une fois d'elle-même** si la fiche est absente ou
  incomplète — réglage « Proposer à chacun de compléter ses coordonnées », PC équipés → Réglages des PC) : prénom, nom,
  fonction, service, téléphone (ligne directe), **téléphone interne** (nouveau champ, attribut AD `ipPhone`), portable
  (avec « Afficher dans ma signature »), adresse (adresses déjà utilisées proposées), adresse e-mail affichée.
  Pré-remplie avec l'annuaire, **tout reste modifiable** ; numéros mis en forme ; aperçu de la signature pendant la
  saisie ; une personne absente de l'annuaire crée sa fiche. La page est relayée par le programme du PC
  (127.0.0.1, jeton à usage unique) : rien à ouvrir dans la console partagée, aucun certificat à faire accepter.
- **L'Active Directory pré-remplit, il ne bloque plus** : une coordonnée venue de l'AD (ou d'un fichier importé) se
  corrige dans la console ou par la personne, et la correction est **gardée aux synchronisations et imports suivants**
  (valeur de l'annuaire notée, « Reprendre la valeur de l'annuaire » ; la correction disparaît quand l'AD donne la même
  valeur). L'adresse, les groupes et l'activation restent tenus par l'AD.
- Fiche d'une personne : provenance de chaque coordonnée (« corrigé par la personne depuis son PC le … »), portable
  non affiché, adresse affichée. La modification attend « Envoyer aux PC » ; le bilan nomme son auteur.
- Éditeur : « Téléphone interne » dans les réglages rapides ; import/export CSV : colonne « Téléphone interne ».
- API : `/api/agent/coordonnees` (+ `/apercu`), page `/moi/` ; `CompleteDetails` dans la réponse au PC (T-89).
- Programme du PC : commande `--mes-coordonnees` (Edge en mode application, sinon le navigateur par défaut), relais
  local (jeton à usage unique, cookie propre à la fenêtre, contrôle de `Host`, d'`Origin` et de l'en-tête anti-CSRF,
  tailles bornées, arrêt sans signe de vie), raccourci du menu Démarrer créé à l'installation et retiré à la
  désinstallation, invitation au premier passage mémorisée par compte.
- Tests : 38 tests .NET (correction, mise en forme, portable masqué, personne hors annuaire, compte d'un autre PC
  refusé, synchronisation AD qui garde la correction, console, invitation ; relais : jeton, cookie, Host/Origin,
  requêtes malformées ou trop grosses, console partagée avec secret du PC, arrêt) ; parcours `mes-coordonnees.cjs`.

### Ajouté (2026-11-23) — plusieurs logos différents, toutes les images, plusieurs images à la fois
- **Retirer ou remplacer une image** : « Quelles images retirer ? » — **une ou plusieurs images précises** (jusqu'à
  10 : les différents logos que chacun a recopiés selon l'époque de sa signature, déposés ensemble ou l'un après
  l'autre) ou **toutes les images de leur signature** (anciens logos quelle que soit leur version, photo, icônes,
  images en ligne ; le texte, les liens écrits et la mise en forme sont conservés). Avant / après avec un exemple de
  logos d'époques différentes ; bilan et fiche de campagne adaptés ; une bannière qui retire des images se rouvre
  toujours dans cet assistant.
- **Plusieurs images à la fois** (bannière, ou nouvelles images d'un remplacement) : jusqu'à 6, déposées ensemble,
  chacune avec son lien, sa taille et son texte de remplacement, dans l'ordre choisi (Monter / Descendre), **l'une
  sous l'autre** ou **côte à côte** (3 par ligne, la ligne tient en 600 pixels). Aperçus réduits pour être vus en
  entier.
- Éditeur : case « Retirer toutes les images de leur signature » dans les réglages rapides d'une bannière.
- Paquet signé : consigne `removeAllImages` (absente sinon) ; agent : retrait de toutes les images de la signature
  personnelle composée (T-88). **Mettre à jour l'agent des PC** avant d'utiliser « toutes les images ».
- Tests : 534 tests .NET (dont logos différents, photo et icône en ligne retirés, texte conservé, deux nouvelles
  images dessous, jusqu'au poste) ; parcours `refonte-parcours.cjs` étendu (plusieurs anciens logos, toutes les
  images, deux nouvelles images côte à côte, reprise).

### Modifié (2026-11-20) — refonte « agir d'abord » de toute la console
Conception et vocabulaire : `docs/chantiers/REFONTE.md` ; rapports `refonte-signatures.md`, `refonte-destinataires.md`,
`refonte-personnes-envois.md`. Critère : ajouter une bannière de Noël, choisir destinataires et dates, vérifier et
confirmer l'envoi sans documentation et sans les mots « modèle », « affectation », « publication ».
- **Accueil « Que souhaitez-vous faire ? »** : Ajouter une bannière (en avant), Créer ou modifier une signature, Retirer
  ou remplacer une image, Choisir qui reçoit une signature, recherche directe d'une personne ; « En cours » (brouillons
  à reprendre, prêts à envoyer, programmés, en place, avec Reprendre / Envoyer / Modifier les dates / Arrêter) ;
  « Dernier envoi » (confirmé par N PC sur M, problèmes qui ouvrent les PC concernés).
- **Assistant « Ajouter une bannière »** continu : image montrée aussitôt sous un exemple de signature, destinataires
  (tout le personnel, groupes, personnes, exceptions), période aux dates incluses, bilan chiffré en français courant
  d'où l'on corrige chaque point, « Enregistrer pour plus tard » ou « Confirmer l'envoi aux PC ». **Assistant
  « Retirer ou remplacer une image »** : image recherchée, certitude de la reconnaissance, ce qui est conservé,
  avant / après.
- **Une bannière s'ajoute sous la signature de chacun sans la remplacer** (signature de l'organisation ou personnelle),
  plusieurs s'empilent ; « Chacun garde sa propre signature » distinct de « Aucune signature ».
- **Envoi explicite et fiable** : enregistrer n'envoie jamais ; un brouillon reste hors de tout envoi, même celui d'un
  collègue, jusqu'à ce qu'un envoi le nomme ; le bilan d'envoi montre ce que vous venez de préparer, « Cette diffusion
  comprend aussi… » (avec l'auteur), les brouillons gardés à part, et le bouton dit ce qu'il fait (« Envoyer tous les
  changements listés »). Contenu changé entre la relecture et la confirmation : bilan actualisé.
- **Signatures et bannières** (catalogue en deux familles, dispositions de départ, réglages rapides : logo, coordonnées,
  couleurs, bannière), **Destinataires et périodes** (phrases, bannières et brouillons à part, fiche de campagne avant /
  pendant / après, Prolonger, Dupliquer, Arrêter), **Personnes et services** (fiche : signature prévue, raison,
  coordonnées utilisées et leur source, son PC et ce qu'il faut faire ; lien direct vers un champ), **Envois aux PC**
  (prêt à envoyer, historique, suivi en trois listes de PC), **PC équipés**, **Réglages**.
- Serveur : couche « ajout » et brouillons dans le moteur, auteurs, révision de la liste des règles, API des bannières
  (`/api/ajouts`, bilan, suppression), « en cours » (`/api/travaux`), actions sur une règle, suivi d'un envoi par PC ;
  messages en mots simples. Paquet signé au même format pour les postes et la passerelle (T-86, T-87).
- Tests : 533 tests .NET (dont brouillons à deux comptes, bannière empilée, logo remplacé jusqu'au poste) ; 14 parcours
  Chromium, dont `refonte-parcours.cjs` (Noël repris le lendemain puis envoyé, logo remplacé, deux collègues) et
  `refonte-personne.cjs` (signature d'une personne, PC en retard expliqué).

### Modifié (2026-11-20) — console simplifiée (« Simple d'abord »), aucune fonction retirée
Charte commune `docs/chantiers/SIMPLE.md` (un titre court, une action principale, explications repliées dans « ? », détails dans « Détails » / « Plus d'options », menus ⋯, encadrés seulement en cas de problème) ; quatre chantiers fusionnés, rapports `simple-modeles.md`, `simple-affectations.md`, `simple-annuaire.md`.
- **Structure** : plus de bandeau « Modifications non publiées » répété ; la pastille de l'en-tête ouvre le bilan. Menu sans intertitres ; « Tester la passerelle » rangé dans Paramètres → Outils. Fil d'Ariane seulement pour un élément ouvert.
- **Tableau de bord** : trois cases (à publier, dernière diffusion, à traiter), « À traiter » limité aux trois premiers points, « premiers pas » seulement avant la première publication.
- **Modèles** : carte = miniature, nom, « Reçu par N personnes », état seulement s'il y a quelque chose à publier, « Modifier » + ⋯ ; éditeur avec utilisation en une ligne, « Nom, police et couleurs » replié, « + Ajouter un bloc » unique, « Plus d'options » par bloc, « Aperçu pour » en un seul champ, vérifications seulement en cas de problème.
- **Affectations** : phrase + bénéficiaires + « Modifier » + ⋯, explication de la priorité dans « ? », mode « Changer l'ordre » ; formulaire compact (priorité et verrouillage dans « Réglages avancés »), vérification résumée d'abord. **Qui reçoit quoi** : recherche + « Filtres », tableau Personne / Signature, « Pourquoi cette signature ? » replié. Export CSV : colonne « Affectation » (au lieu de « Règle appliquée »).
- **Annuaire** : « Ajouter une personne » + ⋯ Plus (importer, Active Directory, exporter) au lieu d'onglets ; 3 colonnes ; fiche résumée (« Plus d'informations », diffusion en une ligne avec « Détails », ouverts d'office si un poste est en retard) ; formulaire en deux niveaux.
- **Publications** : une ligne « à publier », une ligne « dernière diffusion », historique avec « Suivi » et ⋯ (revenir à cette version, kit passerelle) ; suivi en une ligne de chiffres, changements repliés.
- **Postes** : une ligne de synthèse, 5 colonnes, alertes seulement s'il y en a ; fiche avec diagnostic d'abord, informations techniques, historique et retrait repliés.
- Corrigé au passage : « null » affiché dans l'éditeur (type de signature, éditeur de condition) et sur certaines fiches ; le curseur posé par un écran sur son premier champ n'est plus repris par la navigation.
- Parcours navigateur : `tools/console-e2e.sh` choisit des ports libres (`E2E_PORT` pour la base).

### Ajouté (2026-11-20) — complément sous la signature personnelle
- Un modèle peut être un **complément** (bannière, logo…) ajouté **sous la signature que chaque personne écrit elle-même dans Outlook** : le haut de sa signature n'est jamais modifié. Choix « Type de signature » dans l'éditeur, point de départ « Bannière sous la signature de chacun », badge « Complément » dans le catalogue, place de la signature personnelle montrée dans les aperçus.
- **Images à retirer** de la signature personnelle (ex. ancien logo recopié par chacun) : déposées dans la console, publiées dans le paquet signé ; le poste les retire quand il les reconnaît (octets identiques ou même empreinte visuelle PNG, insensible au réenregistrement et au redimensionnement par Outlook).
- Agent : signature composée « Signature Manager » = signature personnelle (celle choisie par défaut avant l'agent, lue sans être modifiée) + complément ; recomposée quand la personne modifie la sienne ; signature personnelle jamais masquée par le mode strict. Contrôle à l'envoi et passerelle : le complément est seulement ajouté s'il manque, jamais à la place de la signature personnelle (T-85).
- 5 tests serveur/agent et un parcours Chromium (`ux-complement.cjs`).

### Modifié (2026-11-20) — parcours de la console repensés pour le service communication
Quatre chantiers (socle + annuaire, modèles, affectations, menés en parallèle puis fusionnés) ; rapports `docs/chantiers/UX2.md`, `ux-annuaire.md`, `ux-modeles.md`, `ux-affectations.md`.
- **Tableau de bord** en trois questions : à publier (bouton « Vérifier les changements »), dernière diffusion (version, date, postes qui l'ont signalée), à traiter (chaque nombre ouvre la liste filtrée ; une phrase si tout va bien). Menu : Modèles de signature, Affectations, Qui reçoit quoi, Annuaire, Publications, Postes Outlook.
- **Navigation avec contexte** : adresses avec paramètres, liens contextuels et bouton « Retour : … » sur plusieurs niveaux (filtres et défilement retrouvés).
- **Saisie protégée** : quitter un écran ou publier propose d'enregistrer d'abord ; en cas d'échec la saisie reste à l'écran avec un message exploitable.
- **Publier = revue d'impact** calculée sur ce qui est enregistré : modèles, affectations et personnes modifiés ; adresses qui changent, perdent ou reçoivent une signature, nominativement ; exemple avant / après ; refus si la configuration a changé depuis la vérification (bilan actualisé). Puis **suivi** de la publication (« Version 12 publiée à 10 h 42 », « signalée par 18 postes sur 24 connus », postes en retard et leur dernier retour) ; compteurs d'adresses et de postes séparés ; « Suivi indisponible » + « Réessayer » si la lecture échoue ; aucun poste « à jour » avant toute publication.
- **Retour arrière** : bilan avec l'annuaire actuel (adresses touchées, personnes arrivées depuis, modifications en attente remplacées ou publiées) avant confirmation.
- **Annuaire** : liste regroupée (personne, service, signature prévue, état), filtres dans un panneau, fiche de consultation (identité, aperçu, explication cliquable, prévu / publié / postes), formulaire avec groupes à sélection multiple et champs Active Directory en lecture seule, aperçus d'import et de synchronisation filtrables nominativement.
- **Modèles** : catalogue avec utilisation réelle et état, création guidée par points de départ (rien n'est créé avant « Enregistrer »), éditeur en deux volets (structure en blocs, aperçu « pour… » une personne ou un profil d'essai, lignes masquées expliquées, erreurs cliquables, Annuler / Rétablir, onglets sur tablette), « Affecter cette signature », impact d'une modification d'un modèle utilisé.
- **Affectations** : une phrase par ligne, formulaire guidé avec vérification (écart entre population et bénéficiaires expliqué nom par nom), vérification d'une campagne à trois dates, bilan nominatif avant un changement d'ordre, désactivation ou suppression ; « Qui reçoit quoi » avec filtres dans l'adresse.
- **Postes** : diagnostic d'un poste (prévu par la console, version publiée, version signalée) avec conclusion.
- Tests : 22 tests serveur et 4 parcours Chromium ajoutés, dont `ux-parcours-complet.cjs` (communication puis technicien) ; données fictives `tests/e2e/donnees/ux-donnees.cjs`.

### Corrigé (2026-11-20) — retours du premier essai du lot 1
- **Nouvelle signature non appliquée après avoir remis la console à zéro** : l'agent avait gardé la clé de l'ancienne console et refusait toutes ses publications (« Publication refusée (UnknownKey) »), en gardant l'ancienne signature. En mode poste, l'agent reconnaît désormais la console réinstallée de ce PC (vérification de l'identité notée par la console dans le profil de l'utilisateur), oublie les anciennes publications et applique les nouvelles. En console partagée, le refus est maintenu par sécurité mais **signalé dans l'écran Postes** (alerte « publications refusées », filtre dédié) et expliqué dans la fenêtre de l'agent ; la réponse de la console aux agents inclut son identifiant d'installation (ajout compatible) (T-83).
- **Agent qui se fermait d'un coup** quand Outlook était ouvert en mode strict (`NotImplementedException` dans `GetIDsOfNames`) : la recherche de l'événement d'envoi parcourt désormais la bibliothèque de types d'Outlook ; aucune erreur du contrôle à l'envoi, ni aucune erreur inattendue d'un cycle, n'arrête plus l'agent (T-84).
- 7 tests ajoutés (nouvelle règle → Outlook, console réinstallée, console étrangère, console partagée, console plus ancienne, erreur du contrôle à l'envoi).

### Ajouté (2026-11-19) — lot 1 : offre « PC uniquement » (six chantiers menés en parallèle puis fusionnés)

#### Refonte de l'administration (chantier F)
- **Administration repensée.** La console s'ouvre sur un **tableau de bord** (état de publication, chiffres clés, alertes, signatures temporaires à venir, état des postes, actions rapides, « premiers pas »). Nouveau **menu latéral par sections**, fil d'Ariane, **indicateur « modifications non publiées »** dans l'en-tête et bandeau de rappel, **confirmation avant publication** avec le résumé des changements. Nouvel écran **Paramètres** : nom de l'organisation, **informations par défaut** des signatures (société, standard, site web, adresse…), fuseau horaire, options de publication. Système de design commun (fenêtres de confirmation, panneau latéral, notifications, tableaux triables avec recherche, états vides), accessible au clavier, contrastes AA, affichage adapté au téléphone. API : `/api/settings`, champs ajoutés à `/api/status`.

#### Console partagée et sécurité (chantier A, étape L1.2)
- **Console partagée (lot 1, étape L1.2).** La console peut désormais être installée une fois sur un serveur ou un PC Windows toujours allumé et utilisée par toute l'équipe depuis le réseau : service Windows (`SignatureManager.exe --installer-service`, ou « Installer la console (serveur).cmd »), HTTPS avec certificat créé à l'installation ou importé, comptes administrateur (premier compte protégé par un code d'installation, mots de passe PBKDF2-SHA256 600 000 itérations, blocage après 5 essais, sessions sécurisées, jeton anti-CSRF par session, journal de sécurité), écran **Administration**, enrôlement des agents par une clé avec une commande prête à copier (secret propre à chaque poste, certificat épinglé), sauvegarde quotidienne automatique avec rotation, sauvegarde à la demande et restauration en une commande. Le mode poste (double-clic, sans identifiant) est inchangé. Nouvelle dépendance : `System.ServiceProcess.ServiceController` 10.0.15 (MIT, Microsoft). 32 nouveaux tests serveur, parcours Chromium `console-partagee.cjs`, étape Windows en CI.

#### Gestion des postes (chantier B, étape L1.3)
- Console, écran **Postes (Outlook)** pour un parc : **alertes en tête** (poste sans nouvelles depuis N heures — réglable, version en retard, erreur, compte absent de l'annuaire, Outlook absent, contrôle à l'envoi indisponible), chiffres clés, **tableau de tous les PC** (utilisateur, comptes, version d'Outlook, état de la signature, version appliquée / publiée, mode strict et sa raison, contrôle à l'envoi, version de l'agent, dernier contact) avec **recherche, filtres, tri** et **export Excel** ; **fiche d'un poste** (comptes et associations, derniers comptes rendus) ; **retirer un poste** de la liste. L'encadré « Essayer dans votre Outlook » reste en haut (replié quand plusieurs postes sont connus).
- **Mode strict par groupe** : réglage par défaut et exceptions par groupe de l'annuaire (imposé / non imposé ; « imposé » l'emporte), calculé pour chaque poste d'après les personnes de ses comptes et envoyé à l'agent.
- Agent : compte rendu enrichi (version de l'agent, mode strict appliqué, état du contrôle à l'envoi et sa raison) — ajouts compatibles avec les anciennes versions ; une erreur d'installation est signalée à la console.
- Console : postes gardés en mémoire, « dernier contact » écrit au plus une fois par minute (parc de 500 postes) (T-54 à T-59).

#### Éditeur et modèles (chantier C, étape L1.4)
- **Éditeur de modèles (lot 1, étape L1.4).** Liste des modèles avec miniature, nombre de règles et de personnes
concernées, duplication, renommage et suppression contrôlée (refus expliqué si une règle utilise le modèle).
Éditeur : blocs repliables, réordonnancement par glisser-déposer ou au clavier, duplication, suppression annulable,
colonnes modifiables (largeur, alignement, blocs déplaçables d'une colonne à l'autre), affichage conditionnel
(« afficher seulement si le champ … est rempli / vaut … »), nouveaux blocs **Bannière** (image cliquable de campagne)
et **Réseaux sociaux** (liens texte, icônes seulement si ajoutées), erreurs signalées sur le bloc concerné, aperçu
par personne en largeur ordinateur ou téléphone et en version texte, Ctrl+S et enregistrement automatique. Rendu
inchangé pour les modèles existants (fichiers de référence identiques) ; HTML toujours en tableaux et styles en ligne
pour Outlook.

#### Annuaire et Active Directory (chantier D, étape L1.4)
- Console, écran **Annuaire** : recherche et filtres (type, état, origine, groupe), **ajout, modification,
  désactivation et suppression** d'une personne (tous les champs, groupes, alias, type, champs personnalisés `ext.*`) ;
  suppression refusée si la personne est citée dans une règle.
- **Import Excel/CSV avec aperçu** : « ajouter et mettre à jour » (seules les colonnes du fichier changent) ou
  « remplacer » ; détail des changements par personne, validation explicite, confirmation si changement massif ;
  **export** CSV réimportable, protégé contre les formules.
- **Synchronisation Active Directory / LDAP** (`System.DirectoryServices.Protocols`, MIT) : LDAPS, StartTLS ou
  Kerberos signé ; compte de lecture (mot de passe chiffré DPAPI, jamais renvoyé ni réutilisé pour un autre serveur)
  ou compte Windows du service ; unités d'organisation, groupe requis (imbrication comprise), filtre ; correspondance
  des attributs ; alias `proxyAddresses` ; comptes désactivés ; boîtes partagées Exchange ; bouton « Tester la
  connexion » ; aperçu puis validation ; synchronisation automatique (1 à 24 h) avec garde-fou contre les
  désactivations massives ; historique ; champs de l'AD en lecture seule. Personne sortie de l'AD : désactivée, jamais
  supprimée (T-60 à T-67).
- Tests : 52 tests (annuaire simulé, API) dont 8 contre un **OpenLDAP réel en conteneur**
  (`tools/ldap-test-server.sh`), parcours navigateur `tests/e2e/annuaire-ad.cjs`.

#### Règles et publications (chantier E, étape L1.4)
- Règles : ordre expliqué et modifiable par glisser-déposer, boutons ↑ ↓ ou clavier ; exceptions (personnes ou groupes exclus) modifiables ; dupliquer ; « pour qui cette règle s'applique » (qui la reçoit, qui est servi par une règle placée avant, qui est exclu), calculé avant même d'enregistrer ; validation stricte des règles reçues par le serveur.
- Qui reçoit quoi : recherche, filtres par signature et par règle, export pour Excel (protégé contre les formules), et « Pourquoi cette signature ? » qui détaille règle par règle la décision pour une personne.
- Publications : historique détaillé (ce qui a changé depuis la version précédente : modèles, règles, personnes, adresses), modifications non publiées, postes par version, et **retour arrière** : une ancienne version est republiée comme nouvelle version (numéro supérieur), sans réécrire l'historique ; les postes l'appliquent normalement. Format des paquets signés inchangé (T-68 à T-72).

#### Fusion et harmonisation
- Console découpée en un fichier par écran (`core.js`, `view-*.js`, `view-*.css`) et API serveur par domaine (`ServerApp.<Domaine>.cs`) ; `tools/console-e2e.sh` lance chaque parcours navigateur sur une console neuve.
- Raccordements entre chantiers : écran « Comptes et sécurité » dans le menu Administration et section Administrateurs des Paramètres (console partagée) ; retrait d'un poste = retrait de son autorisation en console partagée ; fenêtres de confirmation communes ; tableau de bord alimenté par les alertes de l'écran Postes ; publication et retour arrière appliquent les paramètres de l'organisation et mettent à jour l'indicateur « modifications non publiées » ; mot de passe AD en DPAPI portée machine en console partagée ; essai « ce PC » réservé au mode poste ; tableau de l'annuaire sans débordement.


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
