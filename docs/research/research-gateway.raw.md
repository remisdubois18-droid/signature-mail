> Notes de recherche brutes (2026-11-17), recherche documentaire assistée. postfix.org non joignable : faits Postfix lus dans le miroir source github.com/vdukhovni/postfix (tag v3.11.7) — à revérifier sur l'archive officielle. Les éléments NOT CONFIRMED ne sont pas des faits. Synthèse : VERIFICATIONS.md §12 et ADR-011.

# Signature gateway: technology fact check (2026-11-17)

**Access caveat:** This session's network policy blocked postfix.org, sendmail.org, ietf.org, rfc-editor.org, mimekit.net, learn.microsoft.com and support.google.com. The Postfix facts below come from the Postfix source mirror `github.com/vdukhovni/postfix` at tag **v3.11.7**, read through raw.githubusercontent.com. The mirror is not postfix.org: re-check against the official tarball.
Base URL: `https://raw.githubusercontent.com/vdukhovni/postfix/v3.11.7/postfix/` (PF below).

## 1. Postfix milter (confidence: high)

**milter_default_action** (PF `proto/postconf.proto`, the source of postconf(5)):
- Values are `accept` ("Proceed as if the mail filter was not present"), `reject`, `tempfail`, `shutdown` ("close the SMTP connection after sending a 421 SMTP reply… Available in Postfix 3.11 and later") and `quarantine` ("Like "accept", but freeze the message in the "hold" queue", Postfix 2.6 and later).
- Default: "The default action was "tempfail" with Postfix 3.10 and earlier. The default action is "shutdown" with Postfix 3.11 and later". PF `RELEASE_NOTES` agrees: "changing the default milter_default_action from "tempfail" to the new "shutdown" action".
- Doc discrepancy: MILTER_README (both 3.11.7 and master) still says "The default action is to respond with a temporary error status". It is out of date, so set the value explicitly.
- Timeouts are covered. In PF `src/milter/milter8.c`, every read/write failure calls `milter8_comm_error()`, which does `if (strcasecmp(milter->def_action, "accept") == 0) { reply = 0; }`. The stream I/O timeout is `CA_VSTREAM_CTL_TIMEOUT(milter->cmd_timeout)`.
- Per-milter settings (Postfix ≥3.0, MILTER_README): `smtpd_milters = { inet:host:port, connect_timeout=10s, default_action=accept }`.

**Timeouts** (postconf.proto / MILTER_README table):

| Parameter | Default | Stages |
|---|---|---|
| milter_connect_timeout | 30s | CONNECT |
| milter_command_timeout | 30s | HELO, MAIL, RCPT, DATA, UNKNOWN |
| milter_content_timeout | 300s | HEADER, EOH, BODY, EOM |

**Protocol:** `milter_protocol` defaults to 6 (it was 2 before 2.6). Allowed values are 2, 3, 4 and 6. "Postfix 2.8 and later will automatically turn off protocol features that the application's libmilter library does not expect."

**Body and header changes:** MILTER_README Limitations table says Postfix 2.6+ supports "All Milter requests of Sendmail 8.14.0". milter8.c advertises `SMFIF_ADDHDRS | SMFIF_CHGHDRS | SMFIF_CHGBODY | SMFIF_CHGFROM …`. So replacing the body and adding or changing headers work.

**Limitations relevant to this design:**
- REPLBODY replaces the whole body. libmilter `smfi_replacebody` says "Called only from xxfi_eom" and "Body data should be in CRLF form". (FreeBSD vendored copy, `freebsd/freebsd-src/main/contrib/sendmail/libmilter/docs/smfi_replacebody.html`.)
- REPLBODY chunks must be sent back to back. milter8.c: "body replacement requests can't currently be mixed with other requests".
- If the filter dies in the middle of a REPLBODY, the source has "Clean up after aborted message body replacement", but what `accept` then does with a half-written body is **not documented**. Build the complete new body first, send it in one burst, and test killing the milter mid-EOM.
- When the before-queue proxy (smtpd_proxy_filter) is also used, "Milter applications… have no access to the message header or body".
- There are no QUIT, NOOP or VRFY events. C filters need libmilter.

**After-queue content_filter vs milter** (PF `README_FILES/FILTER_README`):
- With content_filter, mail is queued first: "Content filter requests are stored in queue files… the queue manager will deliver the mail to the specified content filter regardless of its final destination."
- When the filter fails, mail is deferred and retried: "Postfix ends up deferring mail destined for the content filter because processes fail"; "Postfix places the message in the deferred mail queue and tries again later."
- content_filter has no option like `default_action=accept`. Mail is delayed but not lost, so it is not fail-open.
- A milter with `default_action=accept` is the only native fail-open path.

## 2. Postfix license and release (confidence: high on the text, medium on the interpretation; not legal advice)

**License:** PF `LICENSE` (identical on master): "This software is dual-licensed under both the Eclipse Public License version 2.0 and the IBM Public License version 1.0… Recipients can choose to take the software under the license of their choice."

**Other notices:**
- PF `TLS_LICENSE` asks: "kindly ask you to acknowledge the use of this package".
- PF `COPYRIGHT` holds the BSD license with an advertising clause from UC Berkeley, which applies only to `fix_strcasecmp.c` (a Solaris workaround).

**Latest stable:** **3.11.7**, `MAIL_RELEASE_DATE "20260907"` (PF `src/global/mail_version.h`). It is the highest stable tag in the mirror. Master is the experimental "3.12" snapshot dated "20261113".

**Obligations when you ship unmodified binaries under EPL-2.0** (anyone who "Distributes" is a "Contributor"):
- **3.1(a):** "the Program must also be made available as Source Code… and the Contributor must accompany the Program with a statement that the Source Code… is available under this Agreement, and informs Recipients how to obtain it".
- **3.3:** you may not "remove or alter any copyright… notices".
- **§4:** a "Commercial Contributor" agrees "to defend and indemnify every other Contributor".

**If you choose IPL-1.0 instead:** §3 requires your license to state "that source code for the Program is available from such Contributor". You must also include "Copyright (c) 1997,1998,1999, International Business Machines Corporation and others. All Rights Reserved."

**Separate programs that talk over the milter socket:**
- EPL: "Contributions do not include changes or additions to the Program that are not Modified Works". Modified Works "shall not include works that contain only declarations, interfaces… solely… to link to, bind by name, or subclass the Program".
- IPL: Contributions exclude "separate modules of software distributed in conjunction with the Program under their own license agreement, and… not derivative works".
- Reading: a separate process that speaks the milter protocol is outside the copyleft scope. Medium-high confidence; get a legal opinion.

## 3. Milter libraries and specification

| Library | Latest | License (file at tag) | Notes |
|---|---|---|---|
| emersion/go-milter | v0.5.0, 2026-11-04 (proxy.golang.org) | BSD-2-Clause ("Copyright (c) 2017 Bozhin Zafirov") | Pure Go. `Modifier.ReplaceBody / AddHeader / ChangeHeader / InsertHeader` |
| d--j/go-milter | v0.10.3, 2026-09-23 | BSD-2-Clause (LICENSE on main) | Pure-Go alternative |
| Sendmail libmilter | Sendmail 8.18.1 (FreeBSD vendored) | **Sendmail License** | See the risk below |
| pymilter | PyPI 1.0.5, 2021-12-31 (git tag 1.0.6 exists, not on PyPI) | GPL (COPYING = GPLv2; miltermodule.c: "version 2… or (at your option) any later") | C extension on top of libmilter |
| Josupeit.Mail.Milter (.NET) | 0.5.1, 2026-11-13 (NuGet) | **EUPL-1.2** (nuspec `<license type="expression">EUPL-1.2`) | 0.x, hosted on Codeberg, copyleft |
| nager/Nager.MtaMilter (.NET) | no releases or NuGet; last commit 2025-03-21 | README says "MIT License", **no LICENSE file** | — |

**libmilter risk:** the Sendmail LICENSE (FreeBSD `contrib/sendmail/LICENSE`) says: "Redistributions qualify as "freeware" or "Open Source Software"… (a) …no charge… (b) …accompanied by a copy of the Source Code". That is awkward for a proprietary bundle. A pure Go or C# implementation avoids libmilter entirely.

**No mature, permissively licensed .NET milter library was found.** Implementing the protocol yourself in C# is realistic.

**Specification:**
- No official wire-protocol spec was found. The libmilter docs describe an API ("Sendmail's Content Management API (milter)") and carry the disclaimer "This preliminary API description is provided for review only".
- Unofficial: Todd Vierling, "THE SENDMAIL MILTER PROTOCOL, VERSION 2" (2004), "based on the publicly available C-language source code to Sendmail, version 8.11.6". It ships in go-milter as `milter-protocol.txt`, together with `milter-protocol-extras.txt` ("believed to be milter protocol version 6").
- An IETF draft, `draft-adams-milter-protocol-00` (26 Oct 2026), appeared in search results only: **NOT CONFIRMED** (ietf.org blocked).
- Postfix itself is an independent implementation ("Postfix is not built with the Sendmail libmilter library").

## 4. Alternatives and DKIM

- **cosullivan/SmtpServer:** 11.1.0, NuGet 2025-11-17. MIT (LICENSE at v11.1.0). Targets netstandard2.1. The last commit on the default branch is also 2025-11-17, so it has been **quiet for 12 months**.
- **Haraka:** 3.4.0, npm 2026-11-05. MIT (LICENSE at v3.4.0, "Copyright (c) 2011 - 2026 Matt Sergeant"). Last commit 2026-11-12, so it is active.
- **DKIM:** if the gateway changes the body after M365 or Google has signed the message, the original DKIM body hash (`bh=`) breaks. This is standard DKIM behaviour, but **the RFC 6376 text was NOT fetched** (rfc-editor.org blocked).
- If the gateway delivers straight to the internet, it has to sign the mail itself (SPF must also cover its IPs). DKIM signer options:
  - **OpenDKIM:** BSD-3 plus "Portions… covered by the Sendmail Open Source License". Last stable tag 2.10.3 (2015-05-12), 2.11.0-Beta2 (2018-11-14); the develop branch has commits through 2026-07-23. It links libmilter.
  - **MimeKit DkimSigner:** MIT, in-process (README, "Signing Messages with DKIM").
  - **emersion/go-msgauth:** v0.7.0, MIT.
  - **haraka-plugin-dkim:** 1.3.1, MIT.
- Whether M365 or Google re-sign mail that is sent back through a connector: **NOT CONFIRMED** (vendor docs blocked).

## 5. MimeKit (confidence: medium)

- **Release and license:** 5.0.0, NuGet 2026-11-10, MIT (LICENSE at the 5.0.0 tag).
- **Parse and re-serialize:** FAQ: "The MimeKit API was designed to use the existing MIME format for serialization… serialize a MimeMessage… using the WriteTo methods".
- **No official byte-for-byte or round-trip statement exists** in FAQ.md or README.md at 5.0.0, so a byte-for-byte guarantee is **NOT CONFIRMED**.
- What the 5.0.0 source does:
  - `HeaderList.WriteTo` writes `header.GetRawValue(options)`, which is the raw value unless `FormatOptions.International` is set. That option reformats address headers; `Received` is "never reformatted".
  - For untouched parts, `MimePart.WriteContent` copies `Content` without re-encoding when `Content.Encoding == ContentTransferEncoding` ("Do not alter binary content"). Text content still goes through a **newline filter**.
  - Multipart keeps the raw end boundary and epilogue.
- **Linux trap:** `FormatOptions` defaults to `NewLineFormat.Unix` when `Environment.NewLine.Length == 1`. Clone the options and set `NewLineFormat.Dos`.
- Run golden-file round-trip tests, and fall back to the original bytes whenever the output of an untouched part differs.
