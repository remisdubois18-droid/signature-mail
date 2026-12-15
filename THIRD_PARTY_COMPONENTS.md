# Composants tiers

> **Composants intégrés à ce jour (2026-11-17)** : `System.Text.Json` 10.0.15 (MIT, Microsoft — cible netstandard2.0 de la bibliothèque partagée uniquement), `System.Security.Cryptography.ProtectedData` 10.0.15 (MIT, Microsoft — protection DPAPI de la clé en mode poste, du secret de l'agent et des secrets de la console partagée), `System.ServiceProcess.ServiceController` 10.0.15 (MIT, Microsoft — console partagée en service Windows, ajouté le 2026-11-19, LICENSE lu au commit indiqué par le nuspec), `System.DirectoryServices.Protocols` 10.0.15 (MIT, Microsoft — lecture LDAP / Active Directory par la console, ajouté le 2026-11-19 par le chantier annuaire-ad ; bibliothèque LDAP native du système non livrée), `Microsoft.AspNetCore.Authentication.Negotiate` 10.0.16 (MIT, Microsoft — authentification Windows Kerberos des postes par la console partagée, ajouté le 2026-12-15, licence lue dans le nuspec), le runtime .NET 10 / ASP.NET Core embarqué dans l'exécutable Windows (MIT), Windows Forms (Microsoft.WindowsDesktop.App 10.0.15, MIT — icône de l'agent dans la zone de notification, embarqué dans SignatureManagerAgent.exe depuis le 2026-11-23), `MimeKit.Core` 5.0.0 (MIT, passerelle — fichier LICENSE vérifié au tag 5.0.0), le runtime .NET 10 embarqué dans l'exécutable Linux de la passerelle (MIT) et, pour les tests seulement, `xunit.v3` 4.0.3 (Apache-2.0), `MimeKit.Cryptography` 5.0.0 / `BouncyCastle.Cryptography` 2.7.0 (MIT) et dkimpy 1.1.6 (Zlib), jamais livrés. L'image de la passerelle est **construite par le client** (Ubuntu 24.04 + Postfix + ca-certificates + ICU + tini, licences lues dans les fichiers `copyright` des paquets). Licences lues dans les métadonnées NuGet ; tout le reste ci-dessous est au stade **candidat**.
> Ce document est le registre des **candidats** évalués en phase 0. Le registre structuré machine est `docs/legal/third-party-registry.yaml`.
> Vérification : fichier LICENSE lu au tag de la version indiquée, le 2026-11-03 (détail : `docs/research/research-licenses.raw.md`).
> Hypothèse de licence produit : **propriétaire** (H-012) tant que Q-I01 n'est pas tranchée.

## Politique de catégories (cahier §36)

| Catégorie | Définition | Règle |
|---|---|---|
| A | Licence clairement compatible (MIT, BSD, Apache-2.0, PostgreSQL, zlib-like…) | Utilisable ; respecter notices et obligations |
| B | Licence copyleft / obligations potentiellement incompatibles (GPL, LGPL, MPL, EUPL, MS-RL pour les fichiers concernés…) | Pas d'intégration sans décision écrite sur la licence produit et analyse d'impact |
| C | Licence ambiguë ou absente | Ni copie, ni modification |
| D | Propriétaire | Jamais de copie/décompilation ; usage seulement si licence commerciale acquise et compatible |

Règle complémentaire : le module de signature de la passerelle n'embarque que des dépendances strictement nécessaires et de catégorie A (ADR-011).

## Candidats évalués

| Composant | Usage envisagé | Version vérifiée | Licence (SPDX) | Cat. | Obligations principales | Statut |
|---|---|---|---|---|---|---|
| HtmlSanitizer (mganss) | Assainissement du HTML « expert » des modèles (console) | 10.0.1120 | MIT | A | Notice | **Intégré** (18/11, dans `SignatureManager.exe`) |
| AngleSharp + AngleSharp.Css | Dépendances d'HtmlSanitizer (analyse HTML et CSS) | 1.9.0 / 1.3.1 | MIT | A | Notice | **Intégrés** (18/11) |
| MimeKit.Core | **Passerelle** : analyse et réécriture MIME, analyse d'adresses | 5.0.0 (2026-11-10) | MIT | A | Notice ; aller-retour octet pour octet **non garanti** : tests + repli sur l'original (ADR-011) | **Intégré** (dans `sigmgr-gateway`, dans `SignatureManager.exe` pour « Tester la passerelle » et dans `SignatureManagerAgent.exe` pour le contrôle à l'envoi) |
| MimeKit.Cryptography (+ BouncyCastle.Cryptography 2.7.0, System.Security.Cryptography.Pkcs 10.0.13) | Vérificateur DKIM indépendant des **tests** ; la signature DKIM du produit est implémentée d'après la RFC 6376 sur le RSA natif de .NET (15× plus rapide) | 5.0.0 | MIT | A | Notice | Intégré — **tests uniquement, jamais livré** |
| dkimpy (paquet Ubuntu `python3-dkim`) | Second vérificateur DKIM indépendant (tests de bout en bout, CI) | 1.1.6 | Zlib | A | Conserver la notice en cas de redistribution des sources | Intégré — **CI uniquement** |
| EF Core | Accès base | 10.0.14 | MIT | A | Notice | Candidat retenu |
| Npgsql + Npgsql.EntityFrameworkCore.PostgreSQL | Fournisseur PostgreSQL | 10.0.3 | PostgreSQL | A | Notice + clause de non-garantie dans toutes les copies | Candidat (si ADR-003 = PostgreSQL) |
| PostgreSQL | Base de données | 18.6 (majeure supportée la plus récente) | PostgreSQL | A | Notice + non-garantie | Candidat ; **installateur EDB non redistribué** tant que ses conditions ne sont pas vérifiées |
| Serilog | Journalisation structurée serveur | 4.4.0 | Apache-2.0 | A | Copie de licence, marquage des fichiers modifiés, NOTICE éventuel ; clause brevet | Candidat |
| React | Console web | 19.3.1 | MIT | A | Notice | Candidat |
| dnd-kit (`@dnd-kit/core`) | Glisser-déposer de l'éditeur | 6.3.1 (dernière stable : 2024-12) ; nouvelle ligne `@dnd-kit/react` en 0.x | MIT | A | Notice | Candidat **sous réserve** (activité de maintenance à surveiller) |
| TipTap (cœur) | Édition de texte riche dans un bloc | 3.32.x | MIT | A | Notice | Candidat ; **extensions « Pro » propriétaires exclues** (cat. D) |
| GrapesJS | Éditeur visuel générique | 0.23.9 (0.x) | BSD-3-Clause | A | Notice, pas d'usage du nom pour promotion | **Non retenu** : orienté pages web, sortie non conservatrice ; « Studio SDK » commercial |
| Fluid | Moteur de templates Liquid | 2.40.0 | MIT | A | Notice | **Non retenu a priori** : modèle par blocs + jetons maison plus sûr et plus simple (POC 1) |
| Scriban | Moteur de templates | 7.5.3 | BSD-2-Clause | A | Notice | **Non retenu a priori** (idem) |
| CycloneDX .NET | Génération SBOM (build) | 6.3.1 | Apache-2.0 | A | NOTICE fourni | Outil de build retenu |
| cyclonedx-npm | SBOM console (build) | 6.0.1 | Apache-2.0 | A | NOTICE fourni | Outil de build retenu |
| Syft | SBOM / inventaire des artefacts (build) | 1.56.0 | Apache-2.0 | A | Notice | Outil de build candidat |
| WiX Toolset | Création des MSI | v3 → v7.0.1 | MS-RL | **B (partiel)** | MS-RL : sources à fournir pour les fichiers contenant du code WiX distribués (ex. actions personnalisées WiX embarquées dans le MSI) ; nos propres fichiers non concernés. v6+ : EULA « Open Source Maintenance Fee » (frais de maintenance, **pas** une licence ; v7 bloque le build tant que l'EULA n'est pas acceptée ; applicable aux utilisateurs à revenus ≥ 10 000 USD/an) | **Décision requise** (ADR-007, Q-I11) |
| Inno Setup | Installateur EXE (serveur) | 7.1.1 | Licence propre de type zlib (SPDX non confirmé) | A | Conserver copyright/URL, marquer les versions modifiées ; achat de licence commerciale **demandé, non obligatoire** depuis 6.5.0 | Candidat pour l'installateur serveur (pas de MSI) |
| Set-OutlookSignatures | Référence fonctionnelle du connecteur Outlook | 4.32.0 (2026-10-08) | EUPL-1.2 **+ DLL propriétaire obligatoire** (`Set-OutlookSignatures.Common.dll`, ExplicIT Consulting GmbH) | **B + D** | Voir analyse ci-dessous | **Non intégrable** ; clean-room (CR-001) |
| DLL Exchange (`Microsoft.Exchange.Data.Transport.dll`, `…Common.dll`) | Compilation de l'agent | Selon génération | Propriétaire Microsoft | D | Référencées à la compilation, **jamais redistribuées** (présentes sur le serveur Exchange cible) | **Plus nécessaire en V1** (ADR-010) |

## Candidats passerelle (évalués le 2026-11-17, détail : `docs/research/research-gateway.raw.md`)

| Composant | Usage envisagé | Version vérifiée | Licence | Cat. | Obligations principales | Statut |
|---|---|---|---|---|---|---|
| Postfix | MTA de la passerelle (programme séparé, **non modifié**) — paquet Ubuntu 3.8.6 installé par le Dockerfile **lors de la construction de l'image chez le client** (et dans les tests) ; non redistribué par l'éditeur (Q-I20) | 3.11.7 (2026-09-07) | EPL-2.0 **ou** IPL-1.0 (au choix) | B (programme séparé) | Redistribution des binaires : sources disponibles + mention de leur obtention, notices conservées, EPL §4 (défense/indemnisation par un distributeur commercial) ; notice TLS_LICENSE. Notre module (socket milter) n'est pas une œuvre dérivée — **à valider juridiquement** | Candidat retenu (ADR-011) |
| emersion/go-milter | Repli si milter C# trop fragile | v0.5.0 (2026-11-04) | BSD-2-Clause | A | Notice | Repli |
| Sendmail libmilter | — | 8.18.1 | Licence Sendmail (redistribution « freeware / open source ») | B | Incompatible avec un bundle propriétaire | Rejeté |
| pymilter | — | 1.0.5 | GPL-2.0-or-later | B | Copyleft | Rejeté |
| Josupeit.Mail.Milter (.NET) | — | 0.5.1 | EUPL-1.2 | B | Copyleft | Rejeté |
| Nager.MtaMilter (.NET) | — | aucune release | Pas de fichier LICENSE (README « MIT ») | C | — | Rejeté (licence non établie) |
| cosullivan/SmtpServer (.NET) | — | 11.1.0 | MIT | A | Notice | Rejeté (réimplémenterait un MTA ; peu actif) |
| Haraka (Node.js) | — | 3.4.0 | MIT | A | Notice | Rejeté (second langage serveur) |
| OpenDKIM | — | 2.10.3 (2015) | BSD-3 + parties Sendmail | B | — | Rejeté (non maintenu, libmilter) ; DKIM implémenté dans la passerelle |
| Image de base Ubuntu 24.04 + `ca-certificates`, `libicu74`, `tini` | Image de la passerelle, **construite par le client** à partir du Dockerfile livré | 24.04 (épinglée par empreinte) ; tini 0.19.0 ; ICU 74.2 | divers ; MPL-2.0 + GPL-2+ (ca-certificates) ; ICU (type MIT) ; MIT (tini) | B (non redistribué) | Aucune tant que l'éditeur ne redistribue pas d'image ; sinon offre de sources (Q-I20) | Approuvé (construction chez le client) |

## Analyse : Set-OutlookSignatures

1. Le script est sous EUPL-1.2 (fichier `license.txt` au tag v4.32.0). **Ce n'est pas MIT.**
2. Il **charge obligatoirement** une DLL propriétaire (`deps/Set-OutlookSignatures.Common`), dont la licence interdit modification et rétro-ingénierie et n'autorise la redistribution « qu'en tant que partie intégrante de la distribution Set-OutlookSignatures ». Le script s'arrête si la DLL ne se charge pas.
3. Une extension payante (« Benefactor Circle ») existe ; ses conditions n'ont pas pu être vérifiées.
4. EUPL-1.2 : aucune obligation pour un usage interne ; en cas de modification et distribution, copyleft (œuvre dérivée sous EUPL, sources accessibles, marquage des modifications) ; la mise à disposition en réseau des fonctionnalités vaut distribution ; la liste de compatibilité ne contient **aucune licence permissive ni propriétaire** ; droit applicable : celui de l'État membre du concédant.

**Conclusion** : quel que soit le modèle de licence retenu pour notre produit, l'intégration est **juridiquement et techniquement indésirable** : même un produit sous EUPL ne pourrait pas modifier ni redistribuer librement la DLL propriétaire dont dépend le script. Recommandation : **ne pas intégrer, ne pas forker** ; spécification clean-room à partir de la documentation publique et implémentation indépendante (CR-001, P4.1). Le client final peut, s'il le souhaite, utiliser Set-OutlookSignatures de son côté : ce n'est pas notre distribution.

## Notices

Le fichier `THIRD_PARTY_NOTICES.txt` (textes complets des licences des composants **effectivement livrés**) sera généré au build à partir du registre et de la SBOM, et inclus dans chaque bundle.
