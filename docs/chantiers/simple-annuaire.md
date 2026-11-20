# Chantier S3 « Simple d'abord » — Annuaire (rapport)

Brief : `docs/chantiers/SIMPLE.md` (règle commune en 10 points, piste « Annuaire »). Départ : `a78e8f2`.
Fichiers modifiés : `wwwroot/view-directory.js`, `wwwroot/view-directory.css` ; nouveau : `wwwroot/ui-annuaire-menu.js`
(menu « ⋯ Plus » accessible) ; parcours adaptés : `tests/e2e/ux-annuaire.cjs`, `tests/e2e/annuaire-ad.cjs`.
Aucun changement dans `core.js`, `app.css`, `index.html`, `app.js` ni dans le C#. Adresses inchangées
(`#/directory`, `?personne=`, `&modifier=1`, `?nouvelle=1`, `?groupe=`…, `#/directory/import`, `#/directory/ad`).

## Avant / après, écran par écran

### Liste (`#/directory`)

| Avant | Après | Où le retrouver |
|---|---|---|
| Paragraphe de 2 lignes sous le titre | Retiré de l'écran | « ? Comment ça marche ? » sous le titre (avec le nombre de personnes synchronisées depuis l'AD, autrefois dans le paragraphe) |
| « Ajouter une personne » + « Exporter (Excel) » + 3 onglets (Personnes, Importer un fichier, Active Directory) | « Ajouter une personne » (bleu) + « ⋯ Plus » | « Plus » : **Importer un fichier**, **Active Directory**, **Exporter (Excel)** |
| Tableau 4 colonnes ; pastille verte « Active » sur chaque ligne ; colonne État | 3 colonnes : Personne, Service, Signature prévue | Étiquettes d'exception seulement, à côté du nom : « Désactivée », « Boîte partagée » / « Compte technique », « AD » |
| « Aucune (raison) » | « Aucune » + raison en petit dessous | Raison omise quand l'étiquette « Désactivée » la dit déjà |
| Tri par État | Remplacé | Filtre « État » (actives / désactivées), dans le panneau Filtres |
| Compteur sur sa propre ligne | Compteur et filtres actifs sur une même ligne | — |
| « Aucune personne ne correspond… » | Une phrase + « Tout afficher » (efface recherche et filtres) ; annuaire vide : phrase + « Importer un fichier » | — |

Inchangés : recherche immédiate, panneau « Filtres » (type, état, origine, groupe, signature prévue ; sans sa phrase
d'introduction), filtres reflétés dans l'adresse, étiquettes retirables, affichage progressif par 100, signature prévue
calculée après la liste, tri par Personne / Service / Signature, ligne entière cliquable.
Premier écran (1440 × 900) : en-tête, barre de recherche, ligne de compteur, puis la liste.

### Fiche d'une personne (`#/directory?personne=<id>`)

| Avant | Après | Où le retrouver |
|---|---|---|
| Pastilles « Active » et « Utilisateur » toujours affichées | Étiquettes d'exception seulement (« Désactivée », type particulier, « AD ») | — |
| 3 boutons : Modifier les informations, Désactiver, Supprimer | « Modifier » (bleu) + « ⋯ Plus » | « Plus » : **Désactiver…** / **Réactiver**, **Supprimer…** (mêmes conditions qu'avant : rien pour un champ tenu par l'AD) |
| Identité : 8 à 10 lignes selon la fiche | Fonction, Service, Téléphone, Mobile (« non renseigné » écrit), Groupes (liens vers l'annuaire filtré) | « Plus d'informations » : Société, Bureau, Adresse, Site web, Autres adresses, champs personnalisés, **Origine des données** (et champs tenus par l'AD, heure de synchronisation) |
| Signature : aperçu + explication | Inchangé : aperçu (`previewFrame`), explication cliquable (modèle, affectation), exceptions, campagne à venir / terminée | — |
| Carte « Diffusion sur ses postes Outlook » toujours dépliée : phrase d'introduction, 3 tuiles, tableau 5 colonnes | **Une ligne** : « À jour sur son poste Outlook (version 3). » (vert), « Son poste Outlook n'a pas encore la version 3 publiée · ce poste signale un problème. » (jaune), « Aucun poste Outlook n'a encore signalé cette adresse. », « … · sa signature changera à la prochaine publication. » + bouton « Détails » | « Détails » : tuiles **prévu / publié n° N / postes** (`#dir-diag`) et tableau des postes (`#dir-postes`). **Dépliés d'office** quand un poste est en retard ou signale un problème (cas du technicien) |
| Lecture des postes en échec : encadré dans le tableau | **« Suivi indisponible » + « Réessayer »** directement dans la ligne Diffusion (visible sans déplier) ; jamais « aucun poste » ; l'aperçu et l'explication restent affichés | Tuile 3 des détails : « Suivi indisponible » |
| Tableau des postes : Poste, Compte Outlook, Version appliquée, Dernier retour, État | 4 colonnes : Poste (avec session Windows, compte Outlook et son état dessous), Version appliquée, Dernier retour, État | — |

### Formulaire « Modifier » / « Ajouter une personne » (`&modifier=1`, `?nouvelle=1`)

| Avant | Après | Où le retrouver |
|---|---|---|
| 2 cartes, 19 contrôles visibles (dont 14 champs de signature) + aides sous les groupes et les alias | Une carte : Adresse e-mail (2 colonnes, lisible), Nom affiché, Prénom, Nom, Fonction, Service, Téléphone, Mobile, Groupes | « Plus d'informations — société, adresse postale, site web, alias, type, champs personnalisés » : Société, Bureau, Adresse, Code postal, Ville, Pays, Site web, Autres adresses (alias), Type, « Reçoit une signature (fiche active) », Champs personnalisés |
| Aide sous Groupes et sous Alias | Supprimées (le texte indicatif du champ dit la même chose) | « {{ext.nom}} » gardé sous Champs personnalisés (évite une erreur) |
| Encadré jaune pour une fiche AD | Une ligne grise : « AD — Les champs marqués « AD » viennent de l'Active Directory : ils se corrigent là-bas. » | Sous chaque champ AD, en lecture seule : « À corriger dans l'Active Directory (attribut « title »), puis synchroniser. » (inchangé) |
| « Aucune modification. » dans la barre du bas | Rien tant que rien n'a changé ; « Modifications non enregistrées » sinon | — |

Comportements gardés : groupes à sélection multiple avec recherche et création (`ui-annuaire-groups.js`, inchangé),
erreur à côté du champ (une erreur sur un champ replié **rouvre « Plus d'informations »** et place le focus dessus),
saisie conservée, `setLeaveGuard` (quitter ou « Publier » propose d'enregistrer d'abord).
Corrigé au passage : le focus initial sur le premier champ était annulé par la navigation (le socle remet le focus sur
la zone principale) ; il est maintenant posé juste après.

### Importer un fichier (`#/directory/import`, « Plus » › Importer un fichier)

| Avant | Après | Où le retrouver |
|---|---|---|
| En-tête « Annuaire » + paragraphe + onglets | Titre « Importer un fichier » + « Un fichier Excel au format CSV, une ligne par personne. » ; fil d'Ariane « Annuaire › Importer un fichier » (socle) | « ? » : formats CSV d'Excel, colonne obligatoire, « exportez-le » (export de l'annuaire actuel), rien n'est modifié avant validation |
| Boutons « Télécharger un fichier exemple » et « Exporter l'annuaire actuel » | Lien « Télécharger un fichier exemple » sous le champ fichier | Export : dans « ? » et dans « Plus » de l'annuaire |
| 2 grandes cartes de mode toujours visibles | « Plus d'options — mode : ajouter et mettre à jour » (le résumé rappelle le mode choisi) | Les 2 modes, dépliés d'un clic |
| Carte résultat avec phrase d'attente | Rien avant l'aperçu | — |

**Aperçu des changements** (import et synchronisation AD) : compteurs cliquables **seulement pour les catégories non
vides** (+ « Tous les changements ») ; « N personnes inchangées · Colonnes ignorées : … » sur une ligne ; encadré
« N personnes ne recevront plus de signature » + « Voir les N » seulement s'il y en a ; recherche seulement au-delà de
20 lignes ; tout reste consultable nom par nom (« Afficher 100 de plus », « Charger la suite », lignes en erreur) ;
« Valider ces changements » devient **la seule action bleue** (« Voir les changements » / « Synchroniser maintenant »
repassent en secondaire, et redeviennent principaux après « Annuler »).

### Active Directory (`#/directory/ad`, « Plus » › Active Directory)

| Avant | Après | Où le retrouver |
|---|---|---|
| En-tête Annuaire + onglets + carte d'état en pastilles | Titre « Active Directory » + « ? » ; **état en une ligne** : « Synchronisation activée — toutes les 4 heures · N personnes synchronisées. » ou « … n'est pas configurée. » | Encadré seulement s'il y a un problème : mot de passe absent, dernier passage en erreur ou non appliqué (avec son message) |
| « Synchroniser maintenant » grisé à côté des réglages | Bouton bleu dans l'en-tête **quand la synchronisation est activée** (sinon c'est « Enregistrer les réglages » qui est bleu) | L'aperçu s'affiche sous l'état |
| Carte de réglages toujours ouverte (13 réglages, 7 aides) | « Réglages de la connexion — dc1… » **replié quand la synchronisation tourne**, ouvert tant qu'elle n'est pas activée, et qui reste ouvert après « Enregistrer » | Tous les champs, « Tester la connexion », « Enregistrer les réglages », « Réglages avancés » (correspondance des champs, filtre, certificat) |
| Aides « Chiffré sur ce PC… », « Groupes imbriqués compris », « Appliquée d'office, sauf si… », « Par exemple DC=… » | Retirées sous les champs | Les trois premières dans « ? » ; la dernière est déjà l'exemple du champ. Gardées sous les champs : « sans ldap:// », « compte sans droit d'écriture », « une par ligne ; vide = toute la racine » (évitent une erreur) |
| « Mot de passe enregistré (protégé) » dans l'état | Dans le champ : « Enregistré — laisser vide pour le conserver » | Encadré si le mot de passe manque alors que la synchronisation est activée |
| Carte « Synchronisation » (paragraphe) | Retirée | « ? » |
| Carte Historique (tableau 7 colonnes) | « Historique des synchronisations — N passages » replié ; 4 colonnes : Date (+ déclenchement), Résultat, Changements (« 3 ajouts, 1 modification »), Message | — |

## Sélecteurs changés (pour `ux-parcours-complet.cjs` et les autres parcours)

`ux-parcours-complet.cjs` n'a pas été modifié et **passe tel quel** : il utilise `#dir-diag`,
`#dir-postes .dir-postes-table` et le texte visible de `#view` (« Version publiée n° 2 », « Version 2 signalée par 0 sur
1 », « PC-CONSERV-07 »). Ces éléments sont dans « Détails », **visibles parce que dépliés d'office** dans ce parcours
(poste en retard). Si un parcours ouvre la fiche d'une personne dont tout est à jour, cliquer `#dir-diffusion-toggle`
avant de lire `#dir-diag` / `#dir-postes`.

Gardés : `#dir-search`, `#dir-filters`, `#dir-filter-<clé>`, `#dir-count`, `#dir-more`, `.dir-chip`, `.dir-table`,
`a.dir-name`, `.dir-panel` (liste, import, AD), `#dir-add`, `#dir-edit` (texte « Modifier »), `#dir-explain`,
`#dir-back-list`, `.dir-sheet-sub .pill`, `.dir-dl dd`, `#dir-diag`, `#dir-diag-publication`, `#dir-postes`,
`.dir-postes-table`, `#dir-no-postes`, `#dir-email`, `#dir-f-<champ>`, `#dir-f-<champ>-aide`, `#dir-groups`,
`#dir-aliases`, `#dir-kind`, `#dir-enabled`, `#dir-save`, `#dir-file`, `.dir-review-filters`, `.dir-counter.<catégorie>`,
`.dir-review-loss`, `.dir-changes`, `#dir-review-search`, `#dir-confirm`, `#ad-<champ>`, `.dir-ad-status`.

| Avant | Après |
|---|---|
| `#dir-tab-people`, `#dir-tab-import`, `#dir-tab-ad` (onglets) | Supprimés : `#dir-actions` (bouton « Plus ») puis `#dir-menu-import`, `#dir-menu-ad`, `#dir-menu-export` ; ou les adresses `#/directory/import`, `#/directory/ad` |
| `#dir-toggle`, `#dir-delete` visibles | Dans le menu `#dir-person-actions` (l'ouvrir d'abord) ; libellés « Désactiver… », « Supprimer… » |
| `#dir-postes .unavailable-box` + « Réessayer » | `#dir-diffusion-line .unavailable-box` |
| Diffusion toujours dépliée | Ligne `#dir-diffusion-line`, bouton `#dir-diffusion-toggle` (`aria-expanded`), zone `#dir-diffusion-details` |
| Colonne `.dir-state` de la liste | Étiquettes dans `.dir-name-line` |
| `#dir-aliases`, `#dir-kind`, `#dir-enabled`, champs secondaires, `form summary` | Dans `#dir-form-more` (replié : `#dir-form-more summary`) |
| Champs secondaires de la fiche | `#dir-more-info` (replié) |
| « Voir les changements », « Valider ces changements » (texte) | Mêmes textes + `#dir-preview`, `#dir-apply` ; mode d'import dans `#dir-import-options` |
| Boutons AD par texte | `#ad-test`, `#ad-save`, `#ad-sync` (en-tête, seulement si activée) ; zones `#ad-status`, `#ad-preview`, `#ad-feedback`, `#ad-settings` (replié si activée), `#ad-history` (replié) |
| « Mot de passe enregistré » dans `.dir-ad-status` | Texte indicatif de `#ad-password` |

## Tests

- `dotnet test --solution SignatureManager.slnx` : **518 tests, 0 échec** (8 sautés : OpenLDAP absent, comme avant).
- `tools/console-e2e.sh <captures> tests/e2e/ux-annuaire.cjs tests/e2e/annuaire-ad.cjs` : **OK** (liste de 3 007 personnes
  affichée en ~0,4 s, recherche en ~0,15 s).
  - `ux-annuaire.cjs` : même intention, nouveaux emplacements, plus : pas d'onglets ni de paragraphe, 3 colonnes, pas de
    pastille « Active » ; menu « Plus » au clavier (flèches, Échap rend le focus) ; **export depuis le menu** (fichier
    téléchargé) ; import ouvert depuis le menu, mode replié ; fiche : ligne de diffusion, détails ouverts d'office en cas
    d'écart, **repliés quand tout va bien** (poste à jour ajouté au jeu de données) puis dépliés au clic ; « Plus
    d'informations » ; « Suivi indisponible » visible dans la ligne puis « Réessayer » ; formulaire : alias repliés, une
    erreur **rouvre la section** et donne le focus ; compteurs vides masqués, une seule action principale dans l'aperçu ;
    tablette : menu de la fiche, formulaire déplié et Active Directory sans débordement.
  - `annuaire-ad.cjs` : désactivation / suppression par le menu de la fiche, import et AD par le menu « Plus », état
    « non configurée », « Synchroniser maintenant » absent tant que non activée puis bouton principal, réglages restés
    ouverts après « Enregistrer », mot de passe enregistré lu dans le champ. Partie OpenLDAP réelle adaptée (historique
    replié, retour par le menu) mais non exécutée ici (`SIGMGR_LDAP_TEST` absent).
- Vérifiés aussi, sans modification : `ux-parcours-complet`, `admin-ux`, `ux-modeles`, `console-smoke`,
  `console-partagee`, `postes` : **OK**.

## Captures (bloc-notes de session)

Données : `tests/e2e/donnees/ux-donnees.cjs` (`importDirectory` 80 personnes, affectation « Direction », publication,
`simulateAgent` : PC-CONSERV-07 à jour pour Camille Martin, PC-CONSERV-01 sans version pour Camille Rousseau), puis
Active Directory configuré et activé (serveur fictif injoignable : un passage en erreur). Script : `captures.cjs`.
1440 × 900 (sans suffixe) et 820 × 1180 (`-tablette`).

- Avant : `/tmp/claude-0/-home-user-signature-mail/fc1fe5fc-a557-5607-a5ee-1ba80136d26c/scratchpad/avant/`
- Après : `/tmp/claude-0/-home-user-signature-mail/fc1fe5fc-a557-5607-a5ee-1ba80136d26c/scratchpad/apres/`
- Parcours : `/tmp/claude-0/-home-user-signature-mail/fc1fe5fc-a557-5607-a5ee-1ba80136d26c/scratchpad/e2e/`

| Vue | Fichier (avant et après) |
|---|---|
| Liste (premier écran, complète) | `1-liste.png`, `1-liste-complete.png` ; après seulement : `1b-menu-plus.png` |
| Panneau Filtres | `2-filtres.png` |
| Fiche à jour (premier écran, complète) | `3-fiche.png`, `3-fiche-complete.png` ; après seulement : `3b-fiche-menu.png` |
| Fiche avec écart (poste sans version) | `4-fiche-ecart-complete.png` |
| Formulaire « Modifier les informations » | `5-formulaire.png`, `5-formulaire-complet.png` |
| Import (avant choix, aperçu) | `6-import.png`, `7-import-apercu.png` |
| Active Directory non configuré | `8-active-directory.png`, `8-active-directory-complet.png` |
| Active Directory configuré | `9-active-directory-configure.png` |
| Contrôles (après) | `controle-vide.png`, `controle-aide.png`, `controle-nouvelle.png`, `controle-import-options.png` |

## Décisions

- **Aucune décision sur les règles métier, l'API ou les droits** : calculs, validations, confirmations d'import massif,
  conditions d'affichage de Désactiver / Supprimer : inchangés. Seule la présentation change.
- Diffusion dépliée d'office quand un poste est en retard ou signale une alerte (autre que « en retard ») : le technicien
  voit tout sans clic, la communication voit une ligne verte. « Changera à la prochaine publication » ne déplie pas
  (état normal après une modification).
- Le tri par état disparaît avec la colonne État ; le filtre « État » donne le même résultat.

## Besoins hors périmètre (pour la conversation principale)

1. **Menu « ⋯ » commun** : il existe maintenant trois menus d'actions (affectations : `<details class="more-menu">` ;
   modèles : `.tpl-menu` ; annuaire : `ui-annuaire-menu.js`, motif « bouton de menu » complet : flèches, Début/Fin, Échap,
   Tab, clic extérieur). Un `actionsMenu({ label, text, items })` dans `core.js` (+ styles dans `app.css`) unifierait le
   rendu et le clavier ; `ui-annuaire-menu.js` peut y être déplacé tel quel (`.dir-menu*` → classes communes).
2. **Focus après navigation** : `navigate()` place le focus sur `#view` après l'affichage, ce qui annule le focus posé par
   un écran sur son premier champ (formulaires). Contourné ici par un `setTimeout`. Proposition : ne focaliser `#view`
   que si le focus n'est pas déjà dans `#view`, ou laisser l'écran indiquer l'élément à focaliser.
3. **Fil d'Ariane des écrans adressés par paramètre** : pour `#/directory?personne=…` le fil d'Ariane du socle reste caché
   (pas de détail dans le chemin) ; la fiche et le formulaire gardent leur propre « Annuaire › Fiche ». Un
   `viewMeta.detailFromParams(params)` permettrait un fil uniforme (« Annuaire › Camille Martin ») et de retirer ce
   doublon d'écran ; `viewMeta.directory.detail` (recherche d'une personne par le chemin) reste sans effet.
4. `.link-button` (bouton présenté comme un lien) est défini dans `view-directory.css` mais générique : à remonter dans
   `app.css` si d'autres écrans en ont besoin.
5. Rappel (rapport UX Annuaire) : écran Postes, contrat `#/agents?adresse=<adresse>` ; la fiche lie toujours chaque poste
   par `#/agents/<id>`.
