> Notes de recherche brutes (2026-11-03), produites par recherche documentaire assistée. Sources consultées via les dépôts GitHub publics de la documentation Microsoft et le Download Center (learn.microsoft.com non joignable depuis l'environnement de travail). Les éléments marqués NOT CONFIRMED ne doivent pas être utilisés comme faits. Synthèse validée : VERIFICATIONS.md.

# Outlook / OWA signature facts for Exchange on-premises (verified 2026-11-03)

**How this was checked:** WebFetch could not reach learn.microsoft.com, support.microsoft.com or techcommunity.microsoft.com from this session because DNS for those hosts was blocked. To work around that:
- Learn pages were read from their public GitHub source (MicrosoftDocs/office-docs-powershell, OfficeDev/office-js-docs-pr, office-js-docs-reference, MicrosoftDocs/VBA-Docs), which is the text Learn publishes. Marked **[src]**.
- Other facts come from WebSearch summaries of the official pages. Marked **[search]**; lower confidence.

## 1. Set-MailboxMessageConfiguration (on-premises)

| Parameter | Applies to (from the doc's "Applicable" line) |
|---|---|
| SignatureHtml | Exchange 2010, 2013, 2016, 2019, SE, Exchange Online |
| SignatureText | 2010, 2013, 2016, 2019, SE, EXO |
| AutoAddSignature | 2010, 2013, 2016, 2019, SE, EXO |
| AutoAddSignatureOnReply | **2016, 2019, SE, EXO (not 2013)** |
| AutoAddSignatureOnMobile | 2013, 2016, 2019, SE, EXO |
| SignatureTextOnMobile | 2013, 2016, 2019, SE, EXO |
| UseDefaultSignatureOnMobile | 2013, 2016, 2019, SE, EXO |
| SignatureName, DefaultSignature, DefaultSignatureOnReply, DeleteSignatureName | **Exchange Online only**: "This parameter is available only in the cloud-based service." |

- Quote: "These settings are not used in Outlook, Exchange ActiveSync, or other email clients. These settings are applied in Outlook on the web only… Settings that contain the word Mobile are applied in Outlook on the web for devices only."
- On SignatureHtml: "You can use plain text or text with HTML tags. However, any JavaScript code is removed."
- **Permissions:** The doc only says "You need to be assigned permissions…" and points to *Find the permissions required to run any Exchange cmdlet* (ms.date 06/06/2024). That page says to run `Get-ManagementRole -Cmdlet <Cmdlet> [-CmdletParameters …]`.
  - The exact role is **NOT CONFIRMED** by any Microsoft text.
  - Likely, but unverified: *Mail Recipients* (held by Recipient Management and Organization Management) for admins; *MyBaseOptions* for a user's own mailbox; possibly *User Options* (Help Desk).
  - Run `Get-ManagementRole -Cmdlet Set-MailboxMessageConfiguration -CmdletParameters SignatureHtml` on the target server to confirm.
- **Multiple signatures in OWA on-premises:** No. The on-premises cmdlet supports one HTML signature, one text signature and one mobile text signature. The named or multi-signature parameters exist in Exchange Online only. Confidence is high for the API and medium-high for the UI, which no doc describes.
- Related: `Set-OwaMailboxPolicy -SignaturesEnabled` (2010 through SE, plus EXO). Quote: "$false: Signatures aren't available in Outlook on the web."
- Confidence: **High** [src]
- URLs:
  - https://learn.microsoft.com/powershell/module/exchangepowershell/set-mailboxmessageconfiguration (no ms.date in source; read 2026-11-03)
  - https://learn.microsoft.com/powershell/exchange/find-exchange-cmdlet-permissions

## 2. New Outlook and classic Outlook lifecycle

- **New Outlook with on-premises Exchange: not supported.**
  - Quote from *Develop Outlook add-ins for the new Outlook on Windows* (ms.date 06/23/2026) [src]: "Have a Microsoft 365 work or school account connected to Exchange Online. The new client doesn't currently support on-premises, hybrid, or sovereign Exchange accounts."
  - *Supported accounts in new Outlook for Windows* [search] lists Exchange Online, Outlook.com, Gmail, Yahoo, iCloud and IMAP/POP. Adding an unsupported account gives the error "We couldn't reach the email server. Please try again."
  - No Microsoft roadmap date found.
- **Classic Outlook:**
  - *Stages of migration to new Outlook for Windows* [search]: "Existing installations of classic Outlook through perpetual and subscription licensing will continue to be supported until at least 2029." Admins get "at least 12 months of notice" before cutover.
- **End-of-support dates [search, Microsoft Lifecycle pages]:**
  - Office 2016 and Office 2019: **Oct 14, 2025** (already ended)
  - Office LTSC 2021: **Oct 13, 2026** (already ended; Lifecycle announcement and Tech Community post "Office LTSC 2021 support ends today")
  - Office/Outlook LTSC 2024: **Oct 9, 2029**. The product page shows the end time as 10/10/2029 6:59:59 AM PT.
  - Microsoft 365 Apps follows the Modern Lifecycle Policy, so it has no fixed date.
- Confidence: **High** for new Outlook. **High** for the dates, but they were not fetched directly.
- URLs:
  - https://learn.microsoft.com/office/dev/add-ins/outlook/one-outlook
  - https://learn.microsoft.com/microsoft-365-apps/outlook/get-started/supported-account-types
  - https://learn.microsoft.com/microsoft-365-apps/outlook/get-started/guide-product-availability
  - https://learn.microsoft.com/microsoft-365-apps/end-of-support/resources
  - https://learn.microsoft.com/lifecycle/announcements/office-ltsc-2021-end-of-support
  - https://learn.microsoft.com/lifecycle/products/office-ltsc-2024

## 3. Classic Outlook signature storage, policies and roaming

- **Folder:** The support.microsoft.com article *Find and transfer Outlook data files* gives `drive:\Users\<username>\AppData\Roaming\Microsoft\Signatures` [search]. Confidence: high.
- **File formats:** Each signature is saved as .htm, .rtf and .txt, plus a `<name>_files` folder. Only Microsoft Q&A moderator answers say this, so it is **NOT CONFIRMED** officially.
- **Default New/Reply signature:**
  - `HKCU\Software\Microsoft\Office\16.0\Common\MailSettings` holds `NewSignature` and `ReplySignature` as REG_EXPAND_SZ.
  - Q&A and vendors note a user's existing default overrides these values, and the `Outlook\Setup\First-Run` value interacts with them.
  - **NOT CONFIRMED** in any Microsoft doc.
- **Preventing changes:**
  - The GPO "Do not allow signatures for e-mail messages" sits under Microsoft Outlook 2016 > Outlook Options > Mail Format.
  - It sets `HKCU\Software\Policies\Microsoft\Office\16.0\Common\MailSettings\DisableSignatures` = 1. This comes from DISA STIG V-17673, CIS guidance and vendors.
  - Confidence: medium. Office ADMX files were unreachable.
- **Roaming (cloud) signatures:**
  - Official text [src], Set-OrganizationConfig `PostponeRoamingSignaturesUntilLater` (Exchange Online only): "For Windows clients, the registry setting to disable roaming signatures still works. For more information, see [Outlook roaming signatures](https://support.microsoft.com/office/420c2995-1f57-4291-9004-8f6f97c54d15)."
  - It also recommends ISVs onboard to `setSignatureAsync` with event-based hooks.
  - Roaming covers Microsoft 365 and Outlook.com mailboxes only. On-premises mailboxes don't roam. This comes from secondary sources citing that support article, and support.microsoft.com was unreachable, so it is **likely but NOT CONFIRMED directly**.
  - Registry value: `HKCU\Software\Microsoft\Office\16.0\Outlook\Setup\DisableRoamingSignaturesTemporaryToggle` (DWORD) = 1. Many vendors document this exact name, and Microsoft refers to "the registry setting". `DisableRoamingSignatures` appears only in Q&A, so it is **NOT CONFIRMED**.
- **Localized folder name:** **NOT CONFIRMED** by Microsoft. I found no official list of localized names. A German guide says the folder is "Signatures". One file-location reference says the name is variable and stored in the registry. Don't hardcode it.

## 4. Office web add-ins on Exchange on-premises

- **Server-side maximum Mailbox requirement set** (*Outlook JavaScript API requirement sets*, ms.date 09/10/2026 [src]):
  - Exchange SE: 1.1–1.5
  - Exchange 2019: 1.1–1.5
  - Exchange 2016: 1.1–1.5
  - Exchange 2013: not listed. *Requirements for running Office Add-ins* (ms.date 11/06/2025) says "The server must be Exchange 2016 or later."
- **OWA:** "classic Outlook UI when connected to Exchange on-premises" supports 1.1–1.6.
- Quote: "a signature add-in that specifies 1.5 in its manifest will be installed and loaded in the Exchange 2019 on-premises environment. However, its call to Body.setSignatureAsync… introduced in requirement set 1.10, will only run if the Outlook client where the add-in is installed supports 1.10."
- **Event-based activation (OnNewMessageCompose, requirement set 1.10):**
  - The event table (ms.date 09/01/2026) lists web, Windows (new and classic), Mac and mobile, with no on-premises column.
  - Microsoft does publish on-premises tables for other event-based features: Smart Alerts `OnMessageSend` (04/03/2026) and `OnMessageFromChanged` (02/27/2026). In both, **classic Outlook on Windows = Supported on Exchange SE, 2019 CU12+, 2016 CU22+**, while modern web and new Outlook are "Not applicable".
  - Conclusion: classic Windows Outlook against on-premises Exchange can run event-based signature add-ins. This is explicit for those two events and inferred for OnNewMessageCompose.
  - OWA on-premises (max 1.6) cannot. Mobile cannot: "Add-ins aren't supported in Outlook on Android, on iOS, and modern mobile web with on-premises Exchange accounts."
  - Deployment docs describe only the Microsoft 365 admin center; auto-launch after deployment through the on-premises Exchange admin center is **NOT CONFIRMED**.
  - Confidence: medium.
- **On-send (ItemSend):** Supported (*On-send feature*, ms.date 11/02/2026). The matrix covers Exchange SE, 2019 CU1+ and 2016 CU6+:
  - Classic OWA: Yes
  - Classic Windows Outlook, build 1910 or later: Yes
  - Mac 16.47 or later: Yes
  - `OnSendAddinsEnabled` applies to "Exchange Server 2016, Exchange Server 2019, Exchange Server SE, Exchange Online".
  - On-send add-ins "aren't allowed in Microsoft Marketplace."
  - Confidence: high.
- URLs:
  - https://learn.microsoft.com/javascript/api/requirement-sets/outlook/outlook-api-requirement-sets
  - https://learn.microsoft.com/office/dev/add-ins/develop/event-based-activation
  - https://learn.microsoft.com/office/dev/add-ins/outlook/onmessagesend-onappointmentsend-events
  - https://learn.microsoft.com/office/dev/add-ins/outlook/onmessagefromchanged-onappointmentfromchanged-events
  - https://learn.microsoft.com/office/dev/add-ins/outlook/outlook-on-send-addins
  - https://learn.microsoft.com/office/dev/add-ins/concepts/requirements-for-running-office-add-ins

## 5. Outlook mobile and ActiveSync

- **Hybrid Modern Authentication is not strictly required** [search].
  - Without hybrid or HMA, Outlook for iOS/Android uses Basic authentication over Exchange ActiveSync (*Outlook for iOS and Android*, Exchange Server docs).
  - HMA needs 2019 CU1+/2016 CU8+, full classic hybrid, Entra Connect and Intune.
  - New since **Sep 8, 2026**, from the Tech Community post *Exchange Server AD FS Modern Authentication: Expanded Outlook client support*: "Outlook for iOS and Outlook for Android can now use AD FS Modern Authentication to access mailboxes in supported pure on-premises Exchange Server deployments."
- **OWA signature on mobile:** Not synced.
  - The cmdlet doc says these settings are "not used in Outlook, Exchange ActiveSync, or other email clients" [src].
  - Mobile signatures are set in the app or through Intune app config `com.microsoft.outlook.Mail.DefaultSignatureEnabled`.
  - Confidence: medium-high.
- **Native ActiveSync clients:** There is no per-user server-side signature. The only server-side option is mail-flow-rule disclaimers (`ApplyHtmlDisclaimer`, AD tokens such as `%%DisplayName%%`, fallback Wrap/Ignore/Reject).
- URLs:
  - https://learn.microsoft.com/exchange/clients/outlook-for-ios-and-android/outlook-for-ios-and-android
  - https://learn.microsoft.com/exchange/clients/outlook-for-ios-and-android/use-hybrid-modern-auth
  - https://techcommunity.microsoft.com/blog/exchange/exchange-server-ad-fs-modern-authentication-expanded-outlook-client-support/4554410
  - https://learn.microsoft.com/exchange/policy-and-compliance/mail-flow-rules/signatures

## 6. COM/VSTO add-ins

- **Future** [src, one-outlook, 06/23/2026]:
  - "VSTO and COM add-ins aren't supported in the new Outlook on Windows… you must migrate your VSTO or COM add-in to an Outlook web add-in."
  - "VSTO and COM add-ins are still supported in classic Outlook on Windows."
  - I found no retirement date for COM in classic Outlook, so a deprecation date is **NOT CONFIRMED**. Classic Outlook is supported until at least 2029.
- **Resiliency** [src, VBA-Docs *Support for keeping add-ins enabled*, ms.date 11/12/2018]:
  - "Programs in Office 2013 and later versions provide add-in resiliency, meaning that apps will disable an add-in if it performs slowly."
  - Admin control: the GPO "List of Managed Add-ins" sets `HKCU\Software\Microsoft\Office\16.0\Outlook\Resiliency\AddinList` (0 = blocked, 1 = always enabled, 2 = user-configurable). There is also the `DoNotDisableAddinList` key.
  - You cannot prevent disabling if "The add-in crashes Outlook" or "cannot be loaded".
  - Startup threshold [search, *Performance criteria for keeping add-ins enabled*]: a median above 1000 ms over 5 successive startups disables the add-in.
- URL: https://learn.microsoft.com/office/vba/outlook/concepts/getting-started/support-for-keeping-add-ins-enabled

## 7. `_MailAutoSig` marker

**NOT CONFIRMED** in Microsoft documentation. Community-documented (Slipstick Systems, an MVP site, and VBA forums): the auto-signature is a hidden Word bookmark `_MailAutoSig` in the WordEditor; one forum shows it in HTML as an element with `name="_MailAutoSig"`. Treat as undocumented.
- https://www.slipstick.com/developer/code-samples/insert-signature-vba/
