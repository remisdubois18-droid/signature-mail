# Vérifications techniques et juridiques — synthèse (phase 0)

- **Date** : 2026-11-03
- **Méthode** : sources primaires uniquement pour les faits retenus. `learn.microsoft.com`, `support.microsoft.com` et `techcommunity.microsoft.com` n'étant pas joignables depuis l'environnement de travail, la documentation Microsoft a été lue via **ses dépôts sources publics sur GitHub** (MicrosoftDocs/office-docs-powershell, MicrosoftDocs/office-developer-exchange-docs, OfficeDev/office-js-docs-pr), qui sont le texte publié sur Learn, et via le **Microsoft Download Center**. Certaines informations proviennent d'extraits de moteur de recherche des pages officielles : elles sont marquées *(extrait)* et doivent être relues sur la page avant toute décision contractuelle.
- **Niveaux** : ✅ confirmé source primaire · 🟡 confirmé indirectement / extrait · ❌ non confirmé (ne pas utiliser comme fait).
- Notes brutes : `research-exchange.raw.md`, `research-outlook-owa.raw.md`, `research-licenses.raw.md`.

## 1. Cycle de vie Exchange

| Fait | Niveau | Source |
|---|---|---|
| Exchange 2013 : fin de support 11/04/2023 | 🟡 | learn.microsoft.com/lifecycle/products/exchange-server-2013 |
| Exchange 2016 et 2019 : fin de support 14/10/2025, non prolongée | 🟡 | learn.microsoft.com/lifecycle/products/exchange-server-2019 |
| Programme ESU payant 2016 CU23 / 2019 CU14-CU15 : période 1 (oct. 2025 → avr. 2026), période 2 (mai → oct. 2026) ; « not an extension of the support lifecycle » ; dernières mises à jour publiées le 13/10/2026, « no more updates » | 🟡 | Blog Exchange Team (annonces ESU périodes 1 et 2 ; « Released: October 2026 Exchange Server Security Updates ») |
| Exchange SE : Modern Lifecycle, début 01/07/2025 ; RTM 15.02.2562.017 (KB5047155) | ✅ | Download Center id=108244 |
| Exchange SE : dernier build RTM Oct26SU 15.2.2562.56, publié le 13/10/2026 ; **CU1 non publié**, sans date | ✅ / 🟡 | Download Center id=108875 ; blog « Where is Exchange SE CU1 anyway? » |
| SE RTM « code equivalent to Exchange Server 2019 CU15 », aucune fonctionnalité ajoutée/retirée | 🟡 | Blog Exchange Team (mise à niveau vers SE) |
| Remote PowerShell : supportée en SE CU1, **dépréciée dans de futurs CU** ; une « Admin API » est prévue | 🟡 | Blog « Exchange Server Roadmap Update » |
| EWS : retiré d'Exchange Online (désactivé par défaut au 01/10/2026, retrait 01/04/2027) ; **toujours supporté on-premise** | 🟡 | Blog Exchange Team EWS |

**Conséquences produit** : (1) trois des quatre générations cibles sont hors support Microsoft ; c'est une compatibilité technique que nous assumons, pas un support de plateforme. (2) Les clients sur 2013/2016/2019 sont exposés à des vulnérabilités non corrigées : notre documentation doit le dire sans ambiguïté. (3) L'adaptateur OWA basé sur PowerShell distant devra suivre la future API d'administration d'Exchange SE (risque R-11).

## 2. Builds, OS et .NET

| Génération | Dernier CU | Dernier SU connu | Windows Server | .NET Framework supporté | Niveau |
|---|---|---|---|---|---|
| 2013 | CU23 15.0.1497.2 | Mar23SU 15.0.1497.48 | 2008 R2 SP1, 2012, 2012 R2 | 4.8, 4.7.2 | 🟡 |
| 2016 | CU23 15.1.2507.6 | Oct26SU 15.1.2507.77 (ESU) | 2012, 2012 R2, 2016 | 4.8 | ✅ CU / ❌ build SU |
| 2019 | CU15 15.2.1748.10 (CU14 15.2.1544.4) | Oct26SU (build non confirmé) | 2019, 2022, 2025 (CU15) | 4.8.1 (recommandé) ou 4.8 ; 4.8 seul sur WS2019 | ✅ CU / ❌ build SU |
| SE | RTM 15.2.2562.17 | Oct26SU 15.2.2562.56 | 2019, 2022, 2025 | 4.8.1 (recommandé) ou 4.8 | ✅ |

La matrice Microsoft précise : « Versions of .NET Framework that aren't listed … are not supported on any version of Exchange Server ». **Conséquence** : l'agent cible **.NET Framework 4.7.2 au plus** pour Exchange 2013 si l'on veut couvrir les serveurs 2013 restés en 4.7.2, sinon 4.8 ; la décision est prise au POC 4A selon le .NET installé chez les clients cibles.

## 3. Coexistence (impact labo)

| Fait | Niveau |
|---|---|
| L'installation de SE RTM bloque la coexistence avec Exchange 2013 | 🟡 |
| Exchange 2019 coexiste avec 2016 CU11+ ; 2019 CU15 bloque 2013 | 🟡 |
| SE coexiste avec 2016 CU23 et 2019 CU14/CU15 ; de futurs CU de SE bloqueront 2016/2019 (Microsoft se contredit sur CU2 vs CU3) | 🟡 |

**Conséquence** : au moins deux forêts AD de labo.

## 4. Agents de transport

| Fait | Niveau | Source |
|---|---|---|
| Le service Transport (Mailbox) et l'Edge supportent toutes les classes du SDK ; le Front End Transport seulement `SmtpReceiveAgent` ; les services Mailbox Transport Submission/Delivery ne supportent pas le SDK | 🟡 / ✅ (docs développeur 2013) | « Transport agents in Exchange Server » ; « Transport agent concepts in Exchange 2013 » |
| Classes : `SmtpReceiveAgent`, `RoutingAgent`, `DeliveryAgent` (+ fabriques) | ✅ | Docs développeur Exchange 2013 (dépôt source) |
| Cmdlets `Install/Enable/Disable/Uninstall/Get/Set-TransportAgent` existent de 2010 à SE ; `-TransportService` : `Hub`, `MailboxSubmission`, `MailboxDelivery`, `FrontEnd`, `Edge` | ✅ | Référence cmdlets (dépôt source, maj 2026-10-30) |
| « Exchange puts no restrictions on a transport agent's behavior. Transport agents that are unstable … might affect the stability and security of Exchange » | ✅ | Install-TransportAgent |
| Docs développeur : classes nécessitant .NET Framework 4.5 (Exchange 2013) | ✅ | Docs développeur 2013 |
| Compatibilité d'un agent compilé pour une génération sur une autre | ❌ | Aucune source → **un build par génération, tests obligatoires** |
| Une exception non gérée tue le processus de transport | ❌ | Non documenté explicitement ; la doc des files mentionne des messages poison « victimes d'un agent mal écrit » ; `PoisonThreshold` = 2 par défaut ✅ |

## 5. Règles de transport « disclaimer » (option C)

| Fait | Niveau |
|---|---|
| `ApplyHtmlDisclaimerText/Location/FallbackAction` : Exchange 2010 → SE et Online ; on-premise sur serveurs Mailbox | ✅ |
| HTML + CSS inline + `IMG` ; 23 jetons d'annuaire (`%%DisplayName%%`, `%%Title%%`…) ; **5 000 caractères max** | ✅ |
| `Append` = fin du corps complet ; Microsoft liste comme limite « insert the signature directly under the latest email reply or forward » | ✅ / 🟡 |
| Repli pour messages signés/chiffrés : `Wrap` (défaut), `Ignore`, `Reject` | ✅ |

## 6. Connecteur d'envoi et relais (option B)

| Fait | Niveau |
|---|---|
| Smart hosts indisponibles ⇒ messages en file `Retry`, nouvelles tentatives, expiration après 2 jours (`MessageExpirationTimeout`) puis NDR | ✅ |
| Avec smart host, `DNSRoutingEnabled` = `$false` : pas de repli MX | ✅ |
| Bascule automatique vers un autre connecteur | ❌ (non documentée → considérée comme inexistante) |

## 7. OWA

| Fait | Niveau |
|---|---|
| `Set-MailboxMessageConfiguration` : `SignatureHtml`, `SignatureText`, `AutoAddSignature` (2010 → SE) ; `AutoAddSignatureOnReply` (**2016 → SE, pas 2013**) ; paramètres mobiles (2013 → SE) ; signatures multiples (`SignatureName`, `DefaultSignature`…) **Exchange Online uniquement** | ✅ |
| « These settings are applied in Outlook on the web only » ; JavaScript retiré de `SignatureHtml` | ✅ |
| Désactivation des signatures OWA : `Set-OwaMailboxPolicy -SignaturesEnabled $false` | ✅ |
| Rôle RBAC minimal pour l'appliquer à d'autres boîtes | ❌ → à déterminer au labo (`Get-ManagementRole -Cmdlet Set-MailboxMessageConfiguration`) |

## 8. Outlook

| Fait | Niveau |
|---|---|
| New Outlook : « doesn't currently support on-premises, hybrid, or sovereign Exchange accounts » (page datée 23/06/2026) | ✅ |
| Outlook classique supporté « until at least 2029 », préavis ≥ 12 mois | 🟡 |
| Fin de support : Office 2016/2019 14/10/2025 ; LTSC 2021 13/10/2026 ; LTSC 2024 09/10/2029 | 🟡 |
| COM/VSTO : supportés dans Outlook classique, pas dans New Outlook ; résilience : désactivation des compléments lents | ✅ |
| Compléments web : Exchange 2016/2019/SE serveur Mailbox 1.1–1.5 ; 2013 non listé ; OWA on-premise jusqu'à 1.6 ; `setSignatureAsync` (1.10) dépend du client | ✅ |
| Événements `OnMessageSend`/`OnMessageFromChanged` : Outlook classique Windows supporté avec SE, 2019 CU12+, 2016 CU22+ | ✅ |
| `OnNewMessageCompose` avec Exchange on-premise | ❌ (inférence) |
| Dossier `%APPDATA%\Microsoft\Signatures` | 🟡 |
| Fichiers .htm/.rtf/.txt + dossier `_files` ; valeurs `NewSignature`/`ReplySignature` ; stratégie `DisableSignatures` ; valeur `DisableRoamingSignaturesTemporaryToggle` | ❌ officiellement (sources secondaires concordantes) → **qualification labo obligatoire** |
| Signet `_MailAutoSig` marquant la signature auto | ❌ (communauté uniquement) |

## 9. Mobile

| Fait | Niveau |
|---|---|
| La signature OWA n'est pas utilisée par Outlook mobile / ActiveSync | ✅ (doc cmdlet) |
| Outlook iOS/Android : HMA non strictement requis (repli ActiveSync en authentification de base) ; depuis le 08/09/2026, authentification moderne AD FS possible en on-premise pur | 🟡 |
| Pas de signature serveur par utilisateur pour ActiveSync hormis les règles de transport | 🟡 |

## 10. Runtimes et base de données

| Fait | Niveau | Source |
|---|---|---|
| .NET 10 LTS : sortie 11/11/2025, fin de support **14/11/2028** | ✅ | dotnet.microsoft.com/platform/support/policy/dotnet-core |
| .NET 8 LTS et .NET 9 STS : fin de support **10/11/2026** | ✅ | idem |
| .NET Framework 4.8 / 4.8.1 : cycle de vie de l'OS Windows sous-jacent, pas de date fixe | ✅ | dotnet.microsoft.com/platform/support/policy/dotnet-framework |
| PostgreSQL : 5 ans de support par majeure ; majeures supportées 14 → 18 (18.6, 17.11, 16.15, 15.19, 14.24) ; PG 14 en fin de vie le 12/11/2026 | 🟡 | postgresql.org/support/versioning (extrait) + tags du dépôt |
| Installateurs Windows EDB : dépôt de build sous licence PostgreSQL ; empaquetés avec BitRock InstallBuilder et pgAdmin ; conditions de redistribution dans un bundle commercial | ❌ | À vérifier sur enterprisedb.com avant tout bundling |
| Ed25519 dans la BCL .NET 10 | ❌ | Non vérifié — sans impact (ECDSA P-256 retenu, ADR-006) |

## 11. Licences (synthèse ; détail : THIRD_PARTY_COMPONENTS.md)

| Fait | Niveau |
|---|---|
| Set-OutlookSignatures v4.32.0 (08/10/2026) : EUPL-1.2 (`license.txt` au tag) | ✅ |
| Set-OutlookSignatures charge obligatoirement une DLL propriétaire (ExplicIT Consulting GmbH) : modification/rétro-ingénierie interdites, redistribution seulement comme partie intégrante de Set-OutlookSignatures ; le script s'arrête sans elle | ✅ (fichiers de licence du dépôt) |
| EUPL-1.2 : pas d'obligation en usage interne ; copyleft à la distribution ; la mise à disposition des fonctionnalités en réseau vaut distribution ; liste de compatibilité sans licence permissive ni propriétaire | ✅ (texte livré) / 🟡 (guide CE) |
| WiX v3 → v7 : MS-RL ; EULA OSMF depuis v6.0.0 ; v7 bloque le build (WIX7015) sans acceptation ; « The Fee is not a license fee » | ✅ |
| Inno Setup 7.1.1 : licence permissive inchangée ; licence commerciale demandée (pas exigée) depuis 6.5.0 | ✅ |
| Aucune chaîne MSI complète sous licence permissive confirmée | 🟡 |
| Bibliothèques candidates (MimeKit, HtmlSanitizer, AngleSharp, EF Core, Npgsql, React, dnd-kit, TipTap cœur, Serilog, CycloneDX, Syft) : MIT / BSD / PostgreSQL / Apache-2.0 | ✅ |
| TipTap Pro, GrapesJS Studio SDK : commerciaux | ✅ / conditions ❌ |

## 12. Passerelle (vérifications du 2026-11-17)

Source : miroir source de Postfix (github.com/vdukhovni/postfix, tag v3.11.7 : `postconf.proto`, `README_FILES`, `LICENSE`, code C) — postfix.org n'étant pas joignable, **à revérifier sur l'archive officielle**. Détail : `research-gateway.raw.md`.

| Fait | Niveau |
|---|---|
| `milter_default_action` : `accept` (« Proceed as if the mail filter was not present »), `reject`, `tempfail`, `shutdown` (3.11+), `quarantine` | ✅ (source) |
| Valeur par défaut : `tempfail` ≤ 3.10, **`shutdown` ≥ 3.11** ; MILTER_README non à jour | ✅ (source + notes de version) |
| Erreurs de communication et dépassements de délai ⇒ action par défaut | ✅ (code `milter8.c`) |
| Délais par défaut : connexion 30 s, commande 30 s, contenu 300 s ; surcharge par milter depuis 3.0 | ✅ |
| Remplacement du corps (SMFIR_REPLBODY) et modification d'en-têtes supportés ; remplacement en fin de message, non mélangeable avec d'autres requêtes | ✅ |
| `content_filter` après file : courrier différé si le filtre est indisponible (pas de fail-open) | ✅ |
| Licence Postfix : EPL-2.0 **ou** IPL-1.0 ; dernière stable 3.11.7 (07/09/2026) | ✅ (miroir) |
| Programme séparé via socket milter non couvert par les obligations EPL/IPL | 🟡 (lecture des textes, avis juridique requis) |
| `emersion/go-milter` v0.5.0 : BSD-2-Clause ; `libmilter` : licence Sendmail ; `pymilter` : GPL ; bibliothèque .NET disponible : EUPL-1.2 | ✅ |
| Spécification officielle du protocole milter | ❌ inexistante ; spécification publique non officielle disponible |
| MimeKit 5.0.0 (MIT) : aller-retour octet pour octet garanti | ❌ (non documenté ; tests obligatoires, repli sur l'original) |
| Plateformes re-signant DKIM après retour d'un service externe | ❌ → voir §13 |

## 13. Plateformes (vérifications du 2026-11-17)

Détail et URL : `research-platforms.raw.md`. Pages Learn lues via un miroir Markdown à jour (15/11/2026) et les dépôts sources Microsoft ; aides Google en extraits (🟡 au mieux).

| Fait | Niveau |
|---|---|
| Microsoft documente l'intégration d'un « email add-on service » (exemple « Contoso Signature Service ») : connecteur sortant limité par règle + TLS validé, règle « expéditeur interne → connecteur, sauf en-tête », domaine de certificat accepté, connecteur entrant à certificat pour le retour | ✅ |
| « For security reasons, we don't allow third-party email add-on services to be installed in Exchange Online » | ✅ |
| Connecteur sortant M365 : plusieurs smart hosts possibles | ✅ |
| M365 : smart host injoignable ⇒ nouvelles tentatives 24 h puis NDR | ✅ |
| M365 : relais exigeant un domaine accepté dans le certificat ou l'expéditeur d'enveloppe (depuis 01/11/2023) | ✅ |
| M365 : DKIM appliqué après retour d'un service externe | ❌ (à mesurer) |
| Microsoft recommande aux éditeurs l'API de signature des compléments événementiels ; « no plans to support roaming signature management in the Microsoft Graph API » | ✅ |
| `Set-MailboxMessageConfiguration -SignatureHtml` inopérant si les signatures itinérantes sont actives (report possible via `PostponeRoamingSignaturesUntilLater`) | ✅ |
| Complément événementiel `OnNewMessageCompose` + `setSignatureAsync` : Outlook classique (2104+), New Outlook, web, Mac, iOS/Android (4.2352.0+) ; déploiement par l'administrateur ; pas de SVG ni CSS inline | ✅ |
| Google : routage via « Outbound gateway » (OU racine) ou règle de routage « Change route » ; une passerelle qui modifie les messages casse DKIM ; SPF à adapter | 🟡 |
| Google : « SMTP relay should not be used as a relay for email that originates from Gmail » (best effort) | 🟡 |
| Google : passerelle injoignable ⇒ nouvelles tentatives jusqu'à 7 jours | 🟡 (faible) |
| Google : pied de page de conformité (statique, 10 000 caractères, externe par défaut) | 🟡 |
| API Gmail `sendAs.update/patch` : HTML assaini ; signature des **nouveaux** messages de l'interface web ; compte de service avec délégation pour les alias ; ≈ 100 unités par mise à jour | ✅ (document de découverte) / 🟡 (quotas) |
| Google : aucun réglage d'administration n'empêche la modification de la signature | 🟡 (absence constatée) |
| Exchange on-premise : connecteur d'envoi avec plusieurs smart hosts (2010 → SE) | ✅ |
| Zimbra : `zmprov csig/msig`, SOAP `ModifySignatureRequest`, attribut `zimbraFeatureSignaturesEnabled` ; relais MTA unique | ✅ (dépôts Zimbra) |
| BlueMind : API d'identités avec signature ; relais SMTP configurable ; fonction de signatures d'entreprise intégrée | 🟡 |

## 14. DKIM et paquet de la passerelle (vérifications du 2026-11-17, soir)

Sources : RFC 6376 (DKIM), RFC 8301 (taille de clé), RFC 8058 (désabonnement en un clic), RFC 5322 (longueur de ligne) ; **comportement observé** de Postfix 3.8.6 (paquet Ubuntu 24.04) dans `tools/gateway-e2e.sh` et dans l'image ; fichiers `copyright` des paquets installés ; mesures locales.

| Fait | Niveau |
|---|---|
| Canonicalisation relaxed (en-têtes §3.4.2, corps §3.4.4), sélection des en-têtes de bas en haut (§5.4.2), en-tête DKIM-Signature haché sans CRLF final et avec `b=` vide (§3.7), insertion **avant** toute autre DKIM-Signature (§5.6), sur-signature d'en-têtes absents (§8.15) | ✅ (RFC) + ✅ (deux vérificateurs indépendants : MimeKit, dkimpy) |
| Clés RSA < 1024 bits interdites, 2048 recommandées (RFC 8301) ⇒ le produit refuse < 2048 | ✅ (RFC) |
| MimeKit `DkimSigner` signe via BouncyCastle, sans point d'extension (`CreateSigningContext` interne) : 9,8 ms par signature contre 0,65 ms en RSA natif .NET | ✅ (réflexion sur l'assemblage 5.0.0 + mesure locale) |
| Postfix accepte `SMFIR_INSHEADER` en position 0 (en-tête placé avant `Received`) et les valeurs d'en-tête repliées par `\n\t` transmises par un milter (émises en CRLF) | ✅ (observé, Postfix 3.8.6 ; signature vérifiée par dkimpy après remise) |
| Postfix applique `SMFIR_REPLYCODE` « 550 5.7.1 » en fin de message : `milter-reject: END-OF-MESSAGE`, refus transmis au client SMTP | ✅ (observé) |
| `smtp_header_checks` s'applique en sortie, **après** les milters, y compris quand le milter est indisponible (fail-open) : jeton absent des 340 messages délivrés | ✅ (observé) |
| `disable_mime_output_conversion = yes` et `local_header_rewrite_clients` vide : aucune modification après signature dans nos scénarios (pièces jointes, S/MIME, 8 bits) | ✅ (observé) — à rejouer sur corpus réel |
| Postfix coupe en sortie (client SMTP), **après** les milters, toute ligne de plus de `smtp_line_length_limit` = 998 octets en insérant CRLF + espace (postconf(5) de 3.8.6, paquet `postfix-doc`) : premier morceau de 998 octets, puis « espace + 997 octets ». Sans prise en compte, DKIM échoue sur un message non modifié à lignes longues (constaté le 18/11). La passerelle signe désormais la forme émise : DKIM valide pour des lignes de 997 à 5 000 octets | ✅ (documentation + observé) |
| Exécutable .NET 10 autonome en fichier unique sous Linux : bibliothèques natives liées dans l'hôte (aucun `.so` à côté), fonctionne sous un compte sans répertoire personnel | ✅ (observé) |
| Licences des paquets de l'image : Postfix 3.8.6 EPL-2.0 ou IPL-1.0 ; tini 0.19.0 Expat ; ICU 74.2 licence Unicode (type MIT) ; ca-certificates MPL-2.0 + GPL-2+ ; dkimpy 1.1.6 Zlib | ✅ (fichiers `copyright` lus dans l'image / sur la machine de test) |
| Microsoft 365 : une règle de flux peut à la fois rediriger vers un connecteur et définir un en-tête | 🟡 (paramètres `SetHeaderName` / `SetHeaderValue` des règles de transport connus ; combinaison avec la redirection à valider en POC G2) |
| Google Workspace : ajout d'un en-tête personnalisé avec valeur dans une règle de routage | ❌ non vérifié → Q-I19 |
