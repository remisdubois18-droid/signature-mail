> Notes de recherche brutes (2026-11-17), recherche documentaire assistée. learn.microsoft.com et les aides Google n'étant pas joignables : pages Learn lues via des miroirs Markdown (merill/exchange-docs-mirror) et les dépôts sources Microsoft ; aides Google lues en extraits de moteur de recherche (confiance moyenne). Les éléments NOT CONFIRMED ne sont pas des faits. Synthèse : VERIFICATIONS.md §13 et ADR-012.

# Platform fact-check for the signature gateway (as of 2026-11-17)

**How the sources were read.** Several hosts are blocked from this session: learn.microsoft.com, support.google.com, knowledge.workspace.google.com, developers.google.com, doc.bluemind.net, pkg.bluemind.net and wiki.zimbra.com. I worked around them as follows:
- **Exchange Online docs.** `MicrosoftDocs/OfficeDocs-Exchange` is no longer public (its source is the private `OfficeDocs-Exchange-pr`). I read the Learn pages from `merill/exchange-docs-mirror` and `merill/defender-docs-mirror`, which are Learn mirrors; the Exchange one was refreshed 2026-11-15. Dates below are Learn `updatedAt` dates.
- **Microsoft primary sources on GitHub.** `office-docs-powershell` and `OfficeDev/office-js-docs-pr` / `office-js-docs-reference` were read directly on raw GitHub.
- **Google.** The Gmail API discovery document came from gmail.googleapis.com (revision 20261109). Quotas came from Context7's cache. Admin Help was seen only as WebSearch excerpts, so **every Google Admin Help item has medium confidence**.

## 1. Microsoft 365 routing through an add-on service

**Setup.** High confidence. Source: "Scenario: Integrate Exchange Online with an email add-on service" (Learn updated 2026-08-03), https://learn.microsoft.com/en-us/exchange/mail-flow-best-practices/use-connectors-to-configure-mail-flow/integrate-office-365-with-an-email-add-on-service. Its example is literally "Contoso Signature Service". The page frames it this way: "we don't allow third-party email add-on services to be installed in Exchange Online." The steps:

1. **Outbound connector.** `New-OutboundConnector -ConnectorType OnPremises -IsTransportRuleScoped $true -UseMxRecord $false -SmartHosts <host> -TlsSettings DomainValidation -TlsDomain <host>`. In the EAC this is "Issued by a trusted certificate authority (CA)" with the subject name or SAN matching the smart host.
2. **Mail flow rule.** `-FromScope InOrganization -RouteMessageOutboundConnector … -ExceptIfHeaderContainsMessageHeader SignatureContoso -ExceptIfHeaderContainsWords true -StopRuleProcessing $true`.
3. **Accepted domain.** The service's per-customer certificate domain is added as an accepted domain ("48 characters or less").
4. **Inbound connector.** `New-InboundConnector -SenderDomains * -ConnectorType OnPremises -RequireTls $true -RestrictDomainsToCertificate $true -TlsSenderCertificateName <cert domain>`. The service returns mail to `<tenant>.mail.protection.outlook.com`.

"Retain internal Exchange email headers" must match on both connectors. If it is checked, returning messages "are treated as trusted internal messages".

**Loop prevention.** Only the header exception is documented: "The service also stamps the message with a custom header to indicate the message has been processed."

**Header-forgery or spoofing risk.** NOT CONFIRMED; the page says nothing about it.

**Return-leg relay rule.** High confidence, from https://learn.microsoft.com/en-us/exchange/mail-flow-best-practices/updated-requirements-smtp-relay (2026-08-03). Since **November 1 2023**, relaying through an OnPremises inbound connector needs an accepted domain in the certificate or in MAIL FROM; the From-header domain no longer counts. Otherwise "the relay attempt … is rejected." The gateway must keep the original envelope sender, or rely on the step-3 certificate domain.

**Several smart hosts on one connector?** Yes (high confidence). New-OutboundConnector (commit 2026-05-19): "You can specify multiple value separated by commas", `MultiValuedProperty`. Source: https://raw.githubusercontent.com/MicrosoftDocs/office-docs-powershell/main/exchange/exchange-ps/ExchangePowerShell/New-OutboundConnector.md. How it fails over or balances between them is NOT CONFIRMED.

**Smart host unreachable.** High confidence. From "Queued messages report" (2026-08-03, https://learn.microsoft.com/en-us/exchange/monitoring/mail-flow-reports/mfr-queued-messages-report): "Microsoft 365 continues to retry to delivery for 24 hours. After 24 hours, the messages will expire and will be returned to the senders in non-delivery reports." An alert fires at 2000 queued messages. The page covers connectors in general (on-premises or partner); I am assuming it applies to an add-on connector.

**DKIM signing after the message returns.** NOT CONFIRMED explicitly. Neither the add-on page nor the DKIM page (2026-07-03) addresses this path.

## 2. Microsoft 365 client-side fill (Outlook add-in)

**Support matrix.** High confidence. Sources: event-based-activation.md (ms.date 09/01/2026), mobile-event-based.md (05/28/2026) and outlook-api-requirement-sets.md (09/10/2026) in OfficeDev repos.

| Exchange Online client | OnNewMessageCompose | OnNewAppointmentOrganizer | setSignatureAsync |
|---|---|---|---|
| Classic Outlook for Windows | Yes (Mailbox 1.10, Version 2104 or later, Windows 10 1903 or later) | Yes | Yes |
| New Outlook for Windows / Outlook on the web | Yes | Yes | Messages only |
| Mac, new UI | Yes (add-in-only manifest) | Yes | Yes |
| iOS / Android | Yes, from 4.2352.0 (add-in-only manifest) | **No** | Yes, from 4.2352.0 |

Other caveats:
- The unified manifest "isn't supported in Outlook on Mac and on mobile devices".
- Add-ins don't run on mobile with on-premises Exchange accounts.
- Exchange Server SE supports Mailbox requirement sets only up to 1.5.
- From the `setSignatureAsync` reference: no SVG and no inline CSS.

**Deployment.** High confidence. "Event-based add-ins work only when deployed by an administrator": Microsoft 365 admin center > **Settings > Integrated apps > Upload custom apps**. A restricted Marketplace listing still needs admin deployment; an unrestricted Outlook listing does not (autolaunch-store-options, 10/28/2025).

**Microsoft's recommendation to ISVs.** Yes, high confidence. Set-OrganizationConfig, `PostponeRoamingSignaturesUntilLater` (commit 2026-10-29): "We recommend that independent software vendors (ISVs) onboard to the signature API based on event-based hooks." The same text adds: "**We have no plans to support roaming signature management in the Microsoft Graph API.**"

**-SignatureHtml.** It does **not** work with roaming signatures on (high confidence; Set-MailboxMessageConfiguration, commit 2026-05-16): "This parameter doesn't work if the Outlook roaming signatures feature is enabled." Setting `PostponeRoamingSignaturesUntilLater $true` turns roaming off for Outlook on the web and new Outlook, and the SignatureHtml and AutoAddSignature parameters then work again. **Graph API for signatures:** none, and none planned.

## 3. Google Workspace routing (all medium confidence)

**Two ways to route through a gateway.** From https://support.google.com/a/answer/178333:
- The **Outbound gateway** setting covers the top-level OU only.
- A **Routing** rule (more flexible, per OU) needs the destination defined under **Hosts** ("Add route"), then "Change route" in the rule (https://support.google.com/a/answer/6297084).
- Warnings on the gateway page: a gateway that modifies messages means they "will likely fail DKIM authentication", and the SPF record must include the gateway.

**Sending mail back through smtp-relay.gmail.com.** From https://support.google.com/a/answer/2956491: "**SMTP relay should not be used as a relay for email that originates from Gmail**". Google gives only "best effort" support because it "can result in mail loops, excessive email quota use, and increased security risk". The page explicitly describes security services that send Gmail mail through a third-party gateway "then back to Google servers". The limit is 10,000 recipients per user per day.

**Whether Google DKIM-signs relayed mail.** NOT CONFIRMED by any explicit statement.

**Gateway unreachable.** From https://support.google.com/a/answer/2685650: on a timeout, refusal or 4xx, "Gmail tries to resend the message every few minutes, for up to 7 days", then returns it to the sender. A 5xx is rejected at once. Low-to-medium confidence that this applies to gateway hosts; the excerpt may be old.

**Loop-prevention guidance for routing rules.** NOT CONFIRMED beyond the relay warning above.

**Compliance > Append footer.** From https://support.google.com/a/answer/2364576:
- Set per OU, and children inherit it.
- Up to 10,000 characters. The editor doesn't support HTML; images must be at a public URL.
- "By default, the footer is added only to messages sent to recipients outside your organization", with an optional checkbox for internal mail.
- Plain-text mail gets a plain-text footer. Not supported with client-side encryption (CSE).
- It is a static text, not per user.

## 4. Google Workspace client-side fill (Gmail API)

**Scopes and delegation.** High confidence, from the discovery doc (https://gmail.googleapis.com/$discovery/rest?version=v1, rev. 20261109). `sendAs.patch` and `update` accept `gmail.settings.basic` or `gmail.settings.sharing`. "Addresses other than the primary address for the account can only be updated by service account clients that have been delegated domain-wide authority." Updating thousands of users therefore means a service account with domain-wide delegation impersonating each user.

**Sanitization.** Yes, high confidence: "If a signature is provided, Gmail will sanitize the HTML before saving it with the alias." The field is "included in messages composed with this alias in the Gmail web UI … added to new emails only." Behaviour in the Gmail mobile apps is NOT CONFIRMED.

**Quotas.** Medium confidence (Context7 cache of https://developers.google.com/workspace/gmail/api/reference/quota): 1,200,000 units per minute per project and 6,000 units per minute per user. `settings.sendAs.update` costs 100 units; `patch` is not listed separately. That allows about 12,000 updates per minute per project.

**Admin lock on user signatures.** No such setting was found; NOT CONFIRMED. The Help page says users "can edit it if they wish" (medium confidence). The only mandatory admin-controlled text is Append footer.

## 5. Exchange Server on-premises

**Several smart hosts on one Send connector.** Yes, high confidence. New-SendConnector (commit 2026-05-16; Exchange 2010–2019 and SE): "takes one or more FQDNs … or one or more IP addresses … You can enter multiple values separated by commas", `MultiValuedProperty`. It is required with `-DNSRoutingEnabled $false`.
Source: https://raw.githubusercontent.com/MicrosoftDocs/office-docs-powershell/main/exchange/exchange-ps/ExchangePowerShell/New-SendConnector.md

## 6. Zimbra and BlueMind

**Zimbra signatures.** Yes, high confidence. Sources are `github.com/Zimbra/adminguide` (2020-era) and `Zimbra/zm-mailbox` (develop, 2026-10-23).
- zmprov has `createSignature (csig) {name@domain} {signature-name} [attr value…]`, plus `msig`, `gsig` and `dsig`.
- SOAP has `CreateSignatureRequest`, `ModifySignatureRequest` and `GetSignaturesRequest`, with `text/plain` and `text/html` content ("at most one text/plain … and one text/html signature").
- Attributes: `zimbraPrefMailSignatureHTML` (domainAdminModifiable), `zimbraPrefDefaultSignatureId`, `zimbraFeatureSignaturesEnabled`, and `zimbraMailSignatureMaxLength` (default 10240).

**Zimbra smart host.** Yes, high confidence. "configure Postfix to send nonlocal mail to a different SMTP server, commonly referred to as a relay or smart host"; "To prevent mail loops, use caution when setting the relay host." `zimbraMtaRelayHost` allows "only one value".

**BlueMind API for signatures.** Medium confidence (search excerpt of pkg.bluemind.net javadoc 5.4). `IUserMailIdentities` is at `/users/{domainUid}/{userUid}/identity`; "An UserMailIdentity can be used by a user to set the from header in a mail and add a signature". It includes `SignatureFormat` PLAIN or HTML. The field names and admin authentication are NOT CONFIRMED. BlueMind also ships its own server-side corporate signatures plugin (doc.bluemind.net/release/5.4/en/guide_de_l_administrateur/signatures_d_entreprise), which competes with this product.

**BlueMind smart host.** Medium-low confidence; only the official forum confirmed it (forum.bluemind.net/t/resolu-relais-smtp/955). It is set under Gestion du système > Configuration système > Messagerie > "Relais", for example `host:587`. SMTP AUTH requires editing Postfix by hand.
