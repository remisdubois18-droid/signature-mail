> Notes de recherche brutes (2026-11-03), produites par recherche documentaire assistée (fichiers LICENSE lus aux tags de release sur raw.githubusercontent.com ; certains sites officiels non joignables, marqués « snippet »). Les éléments NOT CONFIRMED ne doivent pas être utilisés comme faits. Synthèse : VERIFICATIONS.md §10 et THIRD_PARTY_COMPONENTS.md.

# License & Lifecycle Verification (2026-11-03)

**How this was checked.** LICENSE files were read at the release tags on `raw.githubusercontent.com`. Release data came from the GitHub API, NuGet, npm and proxy.golang.org. This session could not reach postgresql.org, interoperable-europe.ec.europa.eu, jrsoftware.org, wixtoolset.org, set-outlooksignatures.com, explicitconsulting.at or enterprisedb.com. Facts taken only from search snippets of those sites are marked **(snippet)**.

**Top risks**
1. Set-OutlookSignatures needs a **proprietary DLL** to run.
2. **WiX v7 enforces the OSMF EULA at build time.**
3. **.NET 8 and .NET 9 reach end of support on 2026-11-10.**

## A. Set-OutlookSignatures

- **Repository:** https://github.com/Set-OutlookSignatures/Set-OutlookSignatures (formerly GruberMarkus).
- **Latest release:** **v4.32.0, 2026-10-08**.
- **License file:** https://raw.githubusercontent.com/Set-OutlookSignatures/Set-OutlookSignatures/v4.32.0/license.txt. It reads "Copyright (c) 2021--present Markus Gruber, licensed under the EUPL", followed by the full EUPL v1.2 text.
- **SPDX: `EUPL-1.2`.** The text matches SPDX apart from formatting. There is no "only" qualifier.

**Proprietary dependency (critical)**
- `deps/LICENSE.txt`: "certain proprietary third-party components in the /deps directory … are not covered by the EUPL v1.2".
- `deps/Set-OutlookSignatures.Common/LICENSE.txt` (ExplicIT Consulting GmbH, Austrian law) says:
  - "Use, unauthorized copying, modification, distribution, or reverse engineering … is strictly prohibited."
  - "Permission to use … granted exclusively to users of the free and open-source Set-OutlookSignatures software."
  - "Redistribution … permitted only when bundled as an integral part of the Set-OutlookSignatures distribution."
- `Set-OutlookSignatures.ps1` (around lines 11644–11657) loads the DLL with `Add-Type` and **exits if it fails**.

**Benefactor Circle**
- It is ExplicIT Consulting's paid "Commercial extension". It is activated with `-BenefactorCircleLicenseFile` and `-BenefactorCircleID`, and the Outlook add-in performs a license check.
- **License terms and price: NOT CONFIRMED.** The vendor sites were unreachable, and G2 says pricing is not published.

**EUPL-1.2 obligations** (quoted from the shipped text; the official EC page was unreachable)
- **(a) Internal use.** Art. 2 allows you to "use the Work in any circumstance and for all usage". The Art. 5 duties apply only on "Distribution or Communication", so purely internal use carries no copyleft duties.
- **(b) Modify and distribute.** You must:
  - keep the notices and include a copy of the Licence;
  - mark modifications with their date;
  - license derivatives under the EUPL, with no "additional terms or conditions … that alter or restrict" it;
  - provide the source, or "indicate a repository where this Source will be easily and freely available".
  - **Your own code:** EC guidance says linking for interoperability does not create a derivative (snippet, https://interoperable-europe.ec.europa.eu/collection/eupl/licence-compatibility-permissivity-reciprocity-and-interoperability). That is guidance, not case law.
  - **Forks:** a modified fork may break the DLL's "integral part" condition.
- **(c) Network/SaaS.** Art. 1 counts "providing access to its essential functionalities" as distribution. The EC portal says this covers "SaaS … and the ASP activity" (snippet).
- **(d) Compatibility list and governing law.**
  - The Appendix lists GPL-2/3, AGPL-3, OSL-2.1/3.0, EPL-1.0, CeCILL-2.0/2.1, MPL-2, LGPL-2.1/3, CC BY-SA 3.0 (non-software only), EUPL-1.1/1.2 and LiLiQ-R/R+. "The obligations of the Compatible Licence shall prevail." **No permissive or proprietary licence is listed.**
  - **Art. 15:** the law of the Licensor's EU Member State applies, or Belgian law if the Licensor has no EU seat.
  - **Art. 14:** courts "where the Licensor resides or conducts its primary business".
  - The Licensor's seat is **NOT CONFIRMED**.
  - **Art. 2** also grants a patent licence "to the extent necessary".

## B. Libraries

"LICENSE checked" is the file I read at `raw.githubusercontent.com/<repo>/<tag>/…`. None of the MIT, BSD or PostgreSQL-licensed items has an express patent grant. Apache-2.0 adds a patent grant that ends if you sue over patents (§3), and §4 requires a license copy, marking changed files, and carrying the NOTICE.

| Component | Repo (github.com/) | Latest stable (date) | LICENSE checked | SPDX | Notes |
|---|---|---|---|---|---|
| MimeKit | jstedfast/MimeKit | 4.18.2 (NuGet 2026-10-21) | `4.18.1/LICENSE` (no 4.18.2 tag; same as master) | MIT | notice |
| HtmlSanitizer | mganss/HtmlSanitizer | 10.0.1120 (2026-11-02) | `v10.0.1120/LICENSE.md` | MIT | NuGet also lists an odd "10.0.2" from the same day |
| AngleSharp | AngleSharp/AngleSharp | 1.9.1 (2026-11-02) | `v1.9.1/LICENSE` | MIT | notice |
| Npgsql | npgsql/npgsql | 10.0.3 (2026-05-27) | `v10.0.3/LICENSE` | PostgreSQL | notice and disclaimer in all copies |
| Npgsql.EFCore.PG | npgsql/efcore.pg | 10.0.3 (NuGet 2026-07-10) | `v10.0.3/LICENSE` | PostgreSQL | same |
| EF Core | dotnet/efcore | 10.0.14 (2026-10-25) | `v10.0.14/LICENSE.txt` | MIT | 11.0 still RC |
| PostgreSQL | postgres/postgres (mirror) | 18.6 | `REL_18_6/COPYRIGHT` | PostgreSQL | notice and two disclaimer paragraphs |
| Fluid | sebastienros/fluid | 2.40.0 (2026-08-20) | `v2.40.0/LICENSE` | MIT | notice |
| Scriban | scriban/scriban | 7.5.3 (2026-10-24) | `7.5.3/license.txt` | BSD-2-Clause | notice in binary docs |
| React | react/react (was facebook/react) | 19.3.1 (2026-10-14) | `v19.3.1/LICENSE` | MIT | notice |
| dnd-kit | clauderic/dnd-kit | core 6.3.1 (2024-12-05). New `@dnd-kit/react` is 0.5.3 (2026-10-31, still 0.x) | `@dnd-kit/core@6.3.1/LICENSE` | MIT | legacy line looks inactive |
| TipTap | ueberdosis/tiptap | npm 3.32.2 (2026-10-30); GitHub release v3.32.0 | `v3.32.0/LICENSE.md` | MIT | **"Pro Extensions need a valid subscription"**. These are proprietary `@tiptap-pro/*` packages (collaboration, comments, versioning, AI). Their terms are **NOT CONFIRMED** |
| GrapesJS | GrapesJS/grapesjs | 0.23.9 (2026-11-03, still 0.x) | `v0.23.9/packages/core/LICENSE` | BSD-3-Clause | no endorsement using the names. **Studio SDK is commercial** |
| Serilog | serilog/serilog | 4.4.0 (2026-07-10) | `v4.4.0/LICENSE` | Apache-2.0 | no NOTICE file |
| CycloneDX .NET | CycloneDX/cyclonedx-dotnet | 6.3.1 (2026-10-12) | `v6.3.1/LICENSE` and `NOTICE` | Apache-2.0 | has a NOTICE. Build-time tool |
| cyclonedx-npm | CycloneDX/cyclonedx-node-npm | 6.0.1 (2026-08-11) | `v6.0.1/LICENSE` and `NOTICE` | Apache-2.0 | has a NOTICE. Build-time tool |
| Syft | anchore/syft | 1.56.0 (2026-11-02) | `v1.56.0/LICENSE` | Apache-2.0 | Build-time tool |

## C. Installer tooling

**WiX Toolset** (github.com/wixtoolset/wix and /wix3)
- `LICENSE.TXT` is byte-identical from v4.0.5 through v7.0.1, and v3 is the same. Every version is **MS-RL**.
- MS-RL §3(A): for files containing WiX code that you distribute, "you must provide recipients the source code to that file". It also says "other files that are entirely your own work … under any terms you choose."
- This applies to WiX custom-action binaries embedded in your MSI. Your own files are unaffected.

| Version | Latest | OSMF EULA at tag | Notes |
|---|---|---|---|
| v3 | 3.14.1 (2024-03-23) | no | Community support ended 2025-02-06 (FireGiant blog, snippet) |
| v4 | 4.0.6 | no | Out of community support (same blog) |
| v5 | 5.0.2 | no | End of community support "Feb 6, 2026" (snippet, **NOT CONFIRMED**) |
| v6 | 6.0.2; 6.0.0 released 2025-04-08 | **yes**. Fee for "Users that generate revenue by the Software" | Not enforced in the build |
| v7 | 7.0.1 (2026-10-26); 7.0.0 released 2026-04-06 | **yes, revised**. Revenue-generating use **and** annual gross revenue ≥ US$10,000 | **Build fails with WIX7015** ("You must accept the … OSMF EULA") until `%USERPROFILE%\.wix\wix7-osmf-eula.txt` exists or `AcceptEula` is set |

**OSMF details**
- **When introduced:** it first ships with v6.0.0. The README says downloading releases and opening issues "require adherence to the Maintenance Fee".
- **Who pays:** revenue-generating users, as set out in the table. Customers who already pay FireGiant for support are exempt.
- **How:** through GitHub Sponsors. The amount is **NOT CONFIRMED**; a mirror shows $40 or $60 per month tiers.
- **Is commercial use restricted? No.** The EULA says:
  - "The Fee is not a license fee."
  - Non-payment can mean "suspending access to the Binary Release. However, this does not restrict the User from obtaining or redistributing binaries from other sources or self-compiling them."
  - "the OSI License shall govern" where the two conflict.

**Inno Setup** (github.com/jrsoftware/issrc)
- Latest is **7.1.1 (2026-10-28)**. The `license.txt` at `is-7_1_1` matches the one at 6.7.4.
- It says: "Permission is granted to anyone to use this software for any purpose, including commercial applications". The conditions are to keep the copyright notice and URLs in binaries and to mark modified versions.
- **SPDX id: NOT CONFIRMED.** It is a custom zlib-style licence.
- **Commercial licences were introduced in 6.5.0 (2025-08-12):** "we kindly ask that you purchase a license". They are perpetual, paid once, and include two years of updates.
- The licence text did not change, so buying one is **requested, not legally required**.

**Permissive MSI alternatives**
- WixSharp (MIT) still wraps WiX, so WiX's MS-RL and OSMF terms apply.
- rust-msi (MIT) is only a low-level MSI database library.
- The licence for GNOME msitools/wixl is **NOT CONFIRMED**.
- I found **no confirmed full MSI toolchain with a fully permissive licence**.

## D. .NET lifecycle

Source: https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core (fetched). It says "LTS … three years", "STS … two years".

| Version | Type | Released | Latest patch | End of support |
|---|---|---|---|---|
| .NET 10 | LTS | **2025-11-11** | 10.0.14 | **2028-11-14** |
| .NET 9 | STS | 2024-11-12 | 9.0.22 | **2026-11-10** |
| .NET 8 | LTS | 2023-11-14 | 8.0.33 | **2026-11-10** |

**.NET Framework** (https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-framework)
- "4.5.2 and later follows the lifecycle policy of the underlying Windows OS". 4.8.1 "will continue to be distributed with future releases of Windows".
- Neither 4.8 nor 4.8.1 has a fixed end-of-support date. For comparison, 4.6.2 ends 2027-01-12.

## E. PostgreSQL

**Versioning policy**
- Source: https://www.postgresql.org/support/versioning/ (snippet): "supports a major version for 5 years after its initial release".
- **Supported majors and latest minors** (tags confirmed): **18.6, 17.11, 16.15, 15.19, 14.24**. 18.5 was skipped "due to a regression" (postgresql.org news, snippet).
- **PG 19** is only at RC1. GA is **NOT CONFIRMED**.

**EOL dates**
- **PG 14: 2026-11-12**, from the postgresql.org banner (snippet).
- PG 15 (2027-11-11), 16 (2028-11-09), 17 (2029-11-08) and 18 (2030-11-14) come only from third parties: **NOT CONFIRMED**.

**EDB Windows installers**
- EDB builds them. https://github.com/EnterpriseDB/edb-installers says: "These installers are released under the PostgreSQL License."
- They are packaged with **BitRock InstallBuilder**, whose runtime terms are **NOT CONFIRMED**.
- They bundle StackBuilder and, for PG 14–18, **pgAdmin 4**.
- **Any EDB redistribution or download-terms restriction on bundling: NOT CONFIRMED** (enterprisedb.com was unreachable).
- Lower-risk options are EDB's plain binaries ZIP or a build from source.
