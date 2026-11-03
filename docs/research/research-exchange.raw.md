> Notes de recherche brutes (2026-11-03), produites par recherche documentaire assistée. Sources consultées via les dépôts GitHub publics de la documentation Microsoft et le Download Center (learn.microsoft.com non joignable depuis l'environnement de travail). Les éléments marqués NOT CONFIRMED ne doivent pas être utilisés comme faits. Synthèse validée : VERIFICATIONS.md.

# Exchange Server facts for the transport-agent signature product (checked 2026-11-03)

**How this was sourced.** The session's network policy blocked `learn.microsoft.com`, `techcommunity.microsoft.com` and `support.microsoft.com`, so I could not open those pages. I used three routes instead:

- **[DC]**: Microsoft Download Center pages, fetched directly.
- **[GH]**: Microsoft's official doc sources on GitHub, read verbatim. These are `MicrosoftDocs/office-docs-powershell` (commit dated 2026-10-30), which publishes to learn.microsoft.com/powershell/module/exchangepowershell/*, and `MicrosoftDocs/office-developer-exchange-docs` (commit dated 2026-10-07), which publishes to learn.microsoft.com/exchange/client-developer/*.
- **[WS]**: text pulled from the Microsoft pages by web search. These excerpts are close to the original wording but are not checked word for word.

To open these pages directly, add `learn.microsoft.com` and `techcommunity.microsoft.com` to the environment's allowed domains.

---

## 1. Lifecycle
**Answer**
- **Exchange 2013:** end of support was 11 April 2023 (Fixed Lifecycle; mainstream support ended 2018-04-11).
- **Exchange 2016 and 2019:** end of support was 14 October 2025. Microsoft did not extend these dates.
- **Extended Security Update (ESU) program:** yes, but it was paid, and Microsoft said it "is not an extension of the support lifecycle". It covered only 2016 CU23 and 2019 CU14/CU15.
  - Period 1 ran from October 2025 to April 2026.
  - Period 2 ran from May to October 2026 and had to be bought again.
  - The final ESU security updates came out on 13 October 2026. Microsoft: "There will be no more updates released for Exchange 2016/2019."
- **Exchange SE:**
  - It follows the Modern Lifecycle Policy. It became available on 1 July 2025 and has no fixed end date.
  - Microsoft says the earliest possible end of support is 31 December 2035.
  - RTM build 15.2.2562.17 (KB5047155).
  - **No SE cumulative update (CU) has been released yet.** CU1 has slipped from "H1 CY26" to H2 2026, and the Exchange Team blog post "Where is Exchange SE CU1 anyway?" says "we do not have a date to give you".
  - The latest build is SE RTM SU11 (Oct26SU), 15.2.2562.56, released 13 October 2026.
- **How current SE must be to stay supported:** Modern Lifecycle requires customers to "stay current as per the servicing and system requirements". The Exchange update FAQ defines current as "the latest CU or the one immediately preceding it (N or N-1)", with a one-year currency window. That FAQ predates SE and does not state the rule for SE specifically.

**Confidence:** high for the dates and SE RTM; medium for the N-1 rule as it applies to SE.

**Sources**
- [WS] https://learn.microsoft.com/en-us/lifecycle/products/exchange-server-2013 (extended end 4/12/2023 6:59:59 AM PT, which is 11 April Pacific time)
- [WS] https://learn.microsoft.com/en-us/lifecycle/products/exchange-server-2019
- [WS] https://learn.microsoft.com/en-us/lifecycle/products/exchange-server-subscription-edition ("follows the Modern Lifecycle Policy", start 7/1/2025)
- [WS] https://learn.microsoft.com/en-us/lifecycle/additional-support-server-modern-lifecycle-policy (2035)
- [WS] https://techcommunity.microsoft.com/blog/exchange/announcing-exchange-2016--2019-extended-security-update-program/4433495
- [WS] https://techcommunity.microsoft.com/blog/exchange/announcing-period-2-exchange-20162019-extended-security-update-esu-program/4511603
- [WS] https://techcommunity.microsoft.com/blog/exchange/released-october-2026-exchange-server-security-updates/4563014 (13 Oct 2026)
- [WS] https://techcommunity.microsoft.com/blog/exchange/where-is-exchange-se-cu1-anyway/4546837
- [WS] https://learn.microsoft.com/en-us/exchange/plan-and-deploy/post-installation-tasks/security-best-practices/exchange-server-update-faq
- [DC] https://www.microsoft.com/en-us/download/details.aspx?id=108244 ("Version 15.02.2562.017", "Date Published 7/1/2025")

## 2. Latest CU and security update (SU) builds
| Product | CU build | Latest SU (build, date) | Confidence |
|---|---|---|---|
| 2013 CU23 | 15.0.1497.2 (18 Jun 2019) | Mar23SU 15.0.1497.48 (14 Mar 2023) | High [WS build page] |
| 2016 CU23 | 15.1.2507.6 ([DC] id=104132 "15.01.2507.006") | Oct26SU KB5128898, 15.1.2507.77 (13 Oct 2026; ESU only) | KB: medium; build: low (third-party sources only) |
| 2019 CU14 | 15.2.1544.4 ([DC] id=105878 "15.02.1544.004") | Oct26SU KB5128897, 15.2.1544.50 (13 Oct 2026; ESU only) | Medium / low |
| 2019 CU15 | 15.2.1748.10 ([DC] id=106402 "15.02.1748.010", published 2/10/2025) | Oct26SU 15.2.1748.55 (13 Oct 2026; KB5128896 per third parties) | Low: NOT CONFIRMED on a Microsoft page |
| SE | RTM 15.2.2562.17 (1 Jul 2025) | RTM Oct26SU (SU11, KB5128895) 15.2.2562.56 (13 Oct 2026) | High ([DC] id=108875 "Version 15.02.2562.056", "Date Published 10/13/2026") |

Source page: https://learn.microsoft.com/en-us/exchange/new-features/build-numbers-and-release-dates [WS]. A search excerpt confirms these SE rows on that page: "RTM Oct26SU | October 13, 2026 | 15.2.2562.56". Since October 2025, 2016 and 2019 SUs have not been published on the public Download Center.

## 3. .NET Framework and Windows Server support
**.NET Framework** (supportability matrix [WS])

| Exchange version | Windows Server | .NET Framework |
|---|---|---|
| SE | 2025, 2022 | 4.8.1 (recommended) or 4.8 |
| 2019 CU14/CU15 | 2025, 2022 | 4.8.1 (recommended) or 4.8 |
| 2019 CU14/CU15 | 2019 | 4.8 |
| 2016 CU23 | any supported OS | 4.8 |
| 2013 CU23 | any supported OS | 4.8 or 4.7.2 |

The SE row for Windows Server 2019 was not in the extract: NOT CONFIRMED (probably 4.8). The matrix also says: "Versions of .NET Framework that aren't listed … are not supported on any version of Exchange Server."

**Windows Server**
- **SE:** 2019, 2022, 2025 ([DC] id=108244: "Windows Server 2019, Windows Server 2022, Windows Server 2025").
- **2019 CU15:** 2019, 2022, 2025 ([DC] id=106402).
- **2019 CU14:** the Download Center page lists only 2019 and 2022, but a CU15-era Exchange Team post says CU14 also supports 2025. The two sources conflict; treat 2025 as supported only with CU15.
- **2016:** 2012, 2012 R2, 2016 (2016 needs CU3 or later).
- **2013:** 2008 R2 SP1, 2012, 2012 R2.

**Confidence:** high for SE and 2019; medium for 2016 and 2013.

**Sources**
- https://learn.microsoft.com/en-us/exchange/plan-and-deploy/supportability-matrix
- https://learn.microsoft.com/en-us/exchange/exchange-2013-system-requirements-exchange-2013-help
- https://learn.microsoft.com/en-us/exchange/plan-and-deploy/prerequisites-2016

## 4. Coexistence
**Answer**
- **SE with 2013: no.** "Exchange Server SE RTM setup blocks coexistence with Exchange 2013" (Upgrading to Exchange SE, Learn).
- **Exchange 2019 coexists with:**
  - 2016 CU11 or later. Official wording: "Supported with Exchange 2016 CU11 or later on all Exchange 2016 servers in the organization, including Edge Transport servers."
  - 2013 CU21 or later, on 2019 CU14 and earlier only. This requirement is quoted in Microsoft Q&A; I could not see the official table row.
  - **2019 CU15 setup blocks 2013:** "Exchange 2013 servers can't coexist with Exchange Server 2019 CU15 [E19E15CoexistenceRequirement]".
- **SE coexists with:** 2016 CU23 and 2019 CU14/CU15. Microsoft does not support an in-place upgrade from anything earlier than 2019 CU14.
- **Conflict over when SE stops allowing older versions:**
  - The Learn page says "the setup procedure for Exchange Server SE CU2 will prohibit coexistence with any version … not supported at the time of release".
  - The Exchange Team blog "Upgrading your organization…", updated 27 Oct 2026 to add CU3, says CU1 and CU2 make no coexistence changes and CU3 blocks 2013, 2016 and 2019.
  - An older roadmap post said the CU1 block would apply to anything earlier than SE RTM.
  - All of these releases are still unshipped. Since 14 October 2025, 2016 and 2019 have been out of support even while they coexist with SE.

**Confidence:** high for the 2013 blocks; medium for the timing of future SE CU blocks.

**Sources**
- [WS] https://learn.microsoft.com/en-us/exchange/plan-and-deploy/deploy-new-installations/upgrade-to-exchange-server-se
- [WS] https://learn.microsoft.com/en-us/exchange/plan-and-deploy/system-requirements
- [WS] https://learn.microsoft.com/en-us/exchange/plan-and-deploy/deployment-ref/ms-exch-setupreadiness-e19e15coexistencerequirement
- [WS] https://techcommunity.microsoft.com/blog/exchange/upgrading-your-organization-from-current-versions-to-exchange-server-se/4241305
- [WS] https://techcommunity.microsoft.com/blog/exchange/exchange-server-roadmap-update/4132742

## 5. Transport agents
**Which services can host agents**
- From "Transport agents in Exchange Server" [WS]:
  - "The Transport service on Mailbox servers and Edge Transport servers fully supports all the predefined classes in the SDK."
  - "The Front End Transport service only supports the SmtpReceiveAgent class … third-party agents can't operate on the OnEndOfData SMTP event."
  - The Mailbox Transport services (Submission and Delivery) do not support the SDK.
- The 2013 developer concept page [GH] gives the same split:
  - Front End Transport: SmtpReceiveAgent only.
  - Transport: SmtpReceiveAgent, RoutingAgent and DeliveryAgent.
  - Mailbox Transport: "None."

**Agent classes [GH]:** each agent type has a factory class and an agent class: SmtpReceiveAgentFactory/SmtpReceiveAgent, RoutingAgentFactory/RoutingAgent, and DeliveryAgentFactory<Manager>/DeliveryAgent.

**Cmdlets [GH]**
- Install-, Enable-, Disable-, Uninstall-, Get- and Set-TransportAgent all exist. Each is marked "Applicable: Exchange Server 2010, 2013, 2016, 2019, Exchange Server SE" and is "available only in on-premises Exchange".
- Valid values for `-TransportService` (2013 and later):
  - `Hub`: the Transport service on Mailbox servers
  - `MailboxSubmission`
  - `MailboxDelivery`
  - `FrontEnd`
  - `Edge`
- The cmdlets accept MailboxSubmission and MailboxDelivery even though the concept page says those services don't support third-party agents.
- Install-TransportAgent warns: "Exchange puts no restrictions on a transport agent's behavior. Transport agents that are unstable or contain security flaws might affect the stability and security of Exchange."

**.NET target and cross-version compatibility**
- The only explicit .NET target is in the 2013 developer docs [GH]: "These classes require the .NET Framework 4.5", referencing Microsoft.Exchange.Data.Transport from the GAC.
- Exchange 2013 runs agents built for .NET 4.0 by default. Agents built for older .NET versions need `useLegacyV2RuntimeActivationPolicy` in EdgeTransport.exe.config, and a CU overwrites that setting ("Enable support for legacy transport agents", Learn [WS]).
- **NOT CONFIRMED:** no Microsoft page I found says whether an agent compiled against one version's Microsoft.Exchange.Data.Transport.dll (2013 = 15.0, 2016 = 15.1, 2019/SE = 15.2) works on another version.
- The developer docs have not been updated since 2015 (ms.date 09/17/2015) and do not cover 2016, 2019 or SE.

**Crashes and the poison message queue**
- Queues page [WS]: poison messages may be "victims of a poorly written transport agent or a software bug that crashed the Exchange server while it was processing otherwise valid messages". They stay in the queue until an administrator resumes or removes them.
- Set-TransportService [GH]: "PoisonThreshold … The default value is 2."
- The 2013 developer docs [GH] say agents must handle a mail item with zero recipients "to avoid unhandled errors".
- **NOT CONFIRMED:** no explicit statement that an unhandled agent exception terminates EdgeTransport.exe.

**Confidence:** high, except for the two NOT CONFIRMED items.

**Sources**
- https://learn.microsoft.com/en-us/exchange/mail-flow/transport-agents/transport-agents
- https://learn.microsoft.com/en-us/exchange/client-developer/transport-agents/transport-agent-concepts-in-exchange-2013
- https://learn.microsoft.com/en-us/exchange/client-developer/transport-agents/creating-transport-agents-for-exchange-2013
- https://learn.microsoft.com/powershell/module/exchangepowershell/install-transportagent (and the matching -transportagent pages)
- https://learn.microsoft.com/en-us/exchange/enable-support-for-legacy-transport-agents-exchange-2013-help
- https://learn.microsoft.com/en-us/exchange/mail-flow/queues/queues

## 6. Native alternative: the "Apply a disclaimer" transport rule action
All quotes are from New-TransportRule [GH]. The parameters are "Applicable: Exchange Server 2010, 2013, 2016, 2019, Exchange Server SE, Exchange Online". On-premises, the action "is available only on Mailbox servers".

**ApplyHtmlDisclaimerText**
- "Disclaimer text can include HTML tags and inline cascading style sheet (CSS) tags. You can add images using the IMG tag."
- Tokens "use values from the sender": %%DisplayName%%, %%FirstName%%, %%LastName%%, %%Title%%, %%Department%%, %%Company%%, %%Phone%%, %%MobilePhone%%, %%Fax%%, %%StreetAddress%%, %%City%%, %%PostalCode%%, %%CountryOrRegion%%, %%Manager%%, %%UserPrincipalName%%, %%WindowsEmailAddress%% and others (23 in total).
- "The maximum number of characters is 5000."

**ApplyHtmlDisclaimerLocation**
- "Append: The disclaimer is added to the end of the message body" (the default), or Prepend.
- In a reply, the disclaimer therefore goes at the end of the whole body, below the quoted thread. The Exchange Server signatures page [WS] lists as something the rule can't do: "Insert the signature directly under the latest email reply or forward". It also recommends an exception on unique disclaimer text so the disclaimer isn't added again on every reply.

**ApplyHtmlDisclaimerFallbackAction** applies "if the HTML disclaimer can't be applied … (for example, encrypted or signed messages where the contents can't be altered)":
- **Wrap** (default): the original message is attached to a new message. If wrapping fails, the sender gets a non-delivery report (NDR).
- **Ignore**
- **Reject**

**Encrypted messages**
- S/MIME-encrypted: rules can only read envelope headers, so actions that change the content can't run (mail flow rules page [WS]).
- IRM: rules can inspect the content only when transport decryption is enabled, and only for the organization's own AD RMS.

**Rule size limit:** a Microsoft limits table [WS] gives 40 KB per rule for Exchange Server, compared with 8 KB in Exchange Online. **Confidence low:** I could not see the table.

**Confidence:** high, except for the size limit.

**Sources**
- https://learn.microsoft.com/powershell/module/exchangepowershell/new-transportrule
- https://learn.microsoft.com/en-us/exchange/policy-and-compliance/mail-flow-rules/signatures
- https://learn.microsoft.com/en-us/exchange/policy-and-compliance/mail-flow-rules/mail-flow-rules
- https://learn.microsoft.com/en-us/office365/servicedescriptions/exchange-online-service-description/exchange-online-limits

## 7. Exchange SE compared with 2019
**What SE RTM changes**
- SE RTM is "code equivalent to Exchange Server 2019 CU15". The only differences are the license agreement, the product name and the build number. "No features removed or added" (What's new in SE; SE availability blog [WS]).
- The transport agent API and cmdlets are therefore unchanged in RTM, and the cmdlet docs list SE as applicable.

**Changes announced for CU1 and later (none shipped yet)**
- Kerberos becomes the default for traffic between Exchange servers: "Setup will enable Kerberos (auth = Negotiate:Kerberos) on all Exchange server virtual directories".
- Remote PowerShell (RPS) "will be supported in CU1 but deprecated in future CUs". Microsoft says this is "not about deprecating the PowerShell management", only the protocol, and an Admin API is planned.
- Removal of Outlook Anywhere has been "temporarily delayed".
- Source: roadmap blog [WS], https://techcommunity.microsoft.com/blog/exchange/exchange-server-roadmap-update/4132742

**Remote PowerShell and the Exchange Management Shell today:** supported. Remote PowerShell is how the Exchange Management Shell works ("remote PowerShell does the work"). Source: https://learn.microsoft.com/en-us/powershell/exchange/exchange-management-shell [WS]

**EWS**
- Exchange Online: disabled by default from 1 October 2026 and permanently retired on 1 April 2027.
- On-premises: "on-premises Exchange Server continues to support EWS".
- Sources [WS]:
  - https://techcommunity.microsoft.com/blog/exchange/exchange-online-ews-your-time-is-almost-up/4492361
  - https://techcommunity.microsoft.com/blog/exchange/retirement-of-exchange-web-services-in-exchange-online/3924440

**Hybrid only:** the May 2026 SE Hotfix Update (HU) moves rich coexistence (Free/Busy, MailTips) from EWS to Microsoft Graph. Exchange 2016 and 2019 will not get this change.

**OWA signatures:** **NOT CONFIRMED.** I found no SE-specific change to OWA signatures.

**Operational note:** the October 2026 Windows updates caused OWA "MapiExceptionMdbOffline" errors and growing mail queues. Microsoft's fix is a registry mitigation, and it says not to uninstall the Windows updates ([WS] Exchange Team blog, Oct 2026).

**Confidence:** high for RTM being the same as 2019 CU15 and for EWS; medium for the CU1 roadmap items.

## 8. Send connector when every smart host is down
**Answer**
- Messages stay in that connector's delivery queue in **Retry** status and are retried. Retry settings on the Transport service on Mailbox servers, from Set-TransportService [GH]:
  - TransientFailureRetryCount: default 6 immediate retries
  - TransientFailureRetryInterval: default 5 minutes
  - OutboundConnectionFailureRetryInterval: default 10 minutes
  - MessageRetryInterval: default 5 minutes
- If a message is still undelivered after MessageExpirationTimeout (default **2 days**), "the message is returned to the sender as a permanent failure".
- `DNSRoutingEnabled` must be `$false` whenever smart hosts are set, so a smart-host connector never falls back to MX lookup.
- Connector selection [WS] picks a single connector by most specific address space, then cost.
- **NOT CONFIRMED:** I found no Microsoft documentation of automatic failover to another Send connector when the chosen one's smart hosts are down.
- Redundancy that is documented: several smart hosts on one connector, and several source servers per connector "for load balancing and fault tolerance".

**Confidence:** high for the retry and expiry defaults; medium for "no failover".

**Sources**
- https://learn.microsoft.com/powershell/module/exchangepowershell/set-transportservice
- https://learn.microsoft.com/powershell/module/exchangepowershell/new-sendconnector
- https://learn.microsoft.com/en-us/exchange/mail-flow/mail-routing/connector-selection
- https://learn.microsoft.com/en-us/exchange/mail-flow/queues/message-intervals
