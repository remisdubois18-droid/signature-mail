using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Versioning;
using SigMgr.Gateway;
using SigMgr.Signature.Core.Assets;

namespace SigMgr.Agent.Host;

/// <summary>
/// Contrôle à l'envoi dans Outlook classique : l'agent s'abonne à l'événement « ItemSend » de l'objet Application
/// d'Outlook par automatisation COM, depuis son propre processus — un problème de l'agent ne peut pas bloquer Outlook.
/// Dès qu'une signature de l'agent est en place : un message envoyé au nom d'une boîte partagée (champ « De » changé, même
/// compte) prend la signature de cette boîte (<see cref="AgentRunner.ForSender"/>). En mode strict, en plus : si la
/// signature officielle de l'adresse d'envoi a été effacée ou remplacée, elle est remise juste avant l'envoi
/// (images jointes en pièces cachées « cid: »). En cas d'erreur, le message part tel quel : il n'est jamais bloqué.
/// L'interface d'événements et l'identifiant de « ItemSend » sont lus dans la bibliothèque de types d'Outlook (en
/// parcourant ses membres : la recherche par nom, GetIDsOfNames, n'est pas disponible d'un processus à l'autre).
/// Aucune erreur du contrôle ne doit arrêter l'agent : au pire, il est signalé « indisponible ».
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed partial class OutlookSendGuard : IDisposable
{
    // Propriétés MAPI publiques : identifiant de contenu d'une pièce jointe (image « cid: ») et pièce jointe cachée.
    private const string ContentIdProperty = "http://schemas.microsoft.com/mapi/proptag/0x3712001F";
    private const string HiddenProperty = "http://schemas.microsoft.com/mapi/proptag/0x7FFE000B";

    // Propriété MAPI publique : adresse SMTP de l'adresse représentée (« De » changé pour une boîte partagée).
    private const string SentRepresentingSmtpProperty = "http://schemas.microsoft.com/mapi/proptag/0x5D02001F";

    // Propriété MAPI publique : adresse SMTP d'un destinataire (quand Outlook donne une adresse Exchange).
    private const string SmtpAddressProperty = "http://schemas.microsoft.com/mapi/proptag/0x39FE001F";
    private const int MailItemClass = 43;
    private const int FormatPlain = 1;
    private const int FormatHtml = 2;

    private readonly Func<AgentRunner> runner;
    private readonly Action<string> log;
    private object? application;
    private Guid eventsInterface;
    private int itemSendId;
    private ItemSendHandler? handler;
    private string? lastNotice;

    public OutlookSendGuard(Func<AgentRunner> runner, Action<string> log)
    {
        this.runner = runner ?? throw new ArgumentNullException(nameof(runner));
        this.log = log ?? throw new ArgumentNullException(nameof(log));
    }

    private delegate void ItemSendHandler(object item, ref bool cancel);

    [ComImport]
    [Guid("00020400-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDispatchTypeInfo
    {
        [PreserveSig]
        int GetTypeInfoCount(out uint count);

        [PreserveSig]
        int GetTypeInfo(uint index, uint lcid, out ITypeInfo? typeInfo);
    }

    /// <summary>
    /// Active ou retire le contrôle ; à appeler à chaque passage de l'agent (Outlook peut être ouvert ou fermé entre-temps).
    /// Ne lève jamais d'exception : en cas de problème, le contrôle est « indisponible » et sera retenté au passage suivant.
    /// </summary>
    public void Update(bool enabled)
    {
        try
        {
            UpdateCore(enabled);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Notice("Contrôle à l'envoi indisponible (" + ex.GetType().Name + " " + Code(ex.HResult) + ") : nouvel essai au prochain passage ; la signature reste installée et surveillée.");
            Status = new AgentSendCheck(AgentSendCheckState.Unavailable, "erreur inattendue en rejoignant Outlook (" + ex.GetType().Name + " " + Code(ex.HResult) + ")");
            application = null;
            handler = null;
        }
    }

    private void UpdateCore(bool enabled)
    {
        if (!enabled)
        {
            if (application is not null)
            {
                Detach();
                Notice("Contrôle à l'envoi arrêté (aucune signature de l'agent en place).");
            }

            Status = new AgentSendCheck(AgentSendCheckState.Inactive, "mode strict non demandé");
            return;
        }

        if (application is not null && Alive())
        {
            return;
        }

        Detach();
        Attach();
    }

    public void Dispose() => Detach();

    /// <summary>Vrai quand l'agent est abonné à l'envoi dans Outlook.</summary>
    public bool Attached => application is not null;

    /// <summary>État du contrôle, transmis à la console dans le compte rendu de l'agent.</summary>
    public AgentSendCheck Status { get; private set; } = new(AgentSendCheckState.Inactive, "mode strict non demandé");

    private void Attach()
    {
        object? app = ActiveOutlook(out string detail, out bool retry);
        if (app is null)
        {
            Notice("Contrôle à l'envoi en attente : " + detail);
            Status = new AgentSendCheck(retry ? AgentSendCheckState.Waiting : AgentSendCheckState.Unavailable,
                retry ? "en attente d'Outlook : " + detail : detail);
            return;
        }

        try
        {
            if (FindItemSend(app) is not (Guid iid, int dispid))
            {
                Notice("Contrôle à l'envoi indisponible : événement d'envoi introuvable dans cette version d'Outlook.");
                Status = new AgentSendCheck(AgentSendCheckState.Unavailable, "événement d'envoi introuvable dans cette version d'Outlook");
                Marshal.FinalReleaseComObject(app);
                return;
            }

            handler = OnItemSend;
            ComEventsHelper.Combine(app, iid, dispid, handler);
            application = app;
            eventsInterface = iid;
            itemSendId = dispid;
            Notice(StrictMode()
                ? "Contrôle à l'envoi actif : si la signature est effacée dans un message, elle est remise au moment de l'envoi."
                : "Outlook rejoint : un message envoyé au nom d'une boîte partagée (champ « De ») prend la signature de cette boîte ; "
                    + "un message dont tous les destinataires sont internes prend la signature des messages internes, s'il y en a une.");
            Status = new AgentSendCheck(AgentSendCheckState.Active, "Outlook rejoint : signature contrôlée à chaque envoi");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Notice("Contrôle à l'envoi indisponible (" + ex.GetType().Name + " " + Code(ex.HResult) + ") : la signature reste installée et surveillée.");
            Status = new AgentSendCheck(AgentSendCheckState.Unavailable,
                "Outlook refuse l'abonnement à l'envoi (" + ex.GetType().Name + " " + Code(ex.HResult) + ")");
            handler = null;
            Release(app);
        }
    }

    private void Detach()
    {
        if (application is null)
        {
            return;
        }

        try
        {
            if (handler is not null)
            {
                ComEventsHelper.Remove(application, eventsInterface, itemSendId, handler);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Outlook déjà fermé.
        }

        Release(application);
        application = null;
        handler = null;
    }

    private static void Release(object app)
    {
        try
        {
            Marshal.FinalReleaseComObject(app);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidComObjectException)
        {
            // déjà libéré
        }
    }

    private bool Alive()
    {
        try
        {
            dynamic app = application!;
            return ((string)app.Name).Length > 0;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }

    private void OnItemSend(object item, ref bool cancel)
    {
        // Images jointes pendant ce passage : retirées si la suite échoue, pour ne pas envoyer de pièces jointes cachées
        // sans la signature qui les affiche (le message part alors tel qu'il était).
        var added = new System.Collections.Generic.List<dynamic>();
        bool committed = false;
        try
        {
            dynamic mail = item;
            if ((int)mail.Class != MailItemClass)
            {
                return;
            }

            int format = (int)mail.BodyFormat;
            if (format is not (FormatPlain or FormatHtml))
            {
                return;
            }

            string? account = Read(() => (string?)mail.SendUsingAccount?.SmtpAddress); // inconnu : premier compte d'Outlook

            // « De » changé pour une boîte partagée (même compte) : adresse d'envoi réelle.
            string? onBehalf = Read(() => (string?)mail.SentOnBehalfOfName);
            string? sender = SignatureSwap.EffectiveSender(onBehalf,
                () => Read(() => (string?)mail.Sender?.GetExchangeUser()?.PrimarySmtpAddress),
                () => Read(() => (string?)mail.PropertyAccessor.GetProperty(SentRepresentingSmtpProperty)));
            bool otherSender = sender is not null && !string.Equals(sender, account, StringComparison.OrdinalIgnoreCase);
            AgentRunner current = runner();
            bool byKind = otherSender ? current.InternalSignaturesPublished : current.InternalSignaturesForAccounts;
            if (!otherSender && !current.SendCheckEnabled && !byKind)
            {
                return; // ni boîte partagée, ni mode strict, ni signature des messages internes : le corps n'est même pas lu
            }

            // Tous les destinataires internes ? Au moindre doute : message externe (signature habituelle).
            AudienceKind kind = byKind ? MessageAudience.Decide(Recipients(mail, current.InternalDomains), current.InternalDomains) : AudienceKind.External;
            bool html = format == FormatHtml;
            string body = (html ? (string)mail.HTMLBody : (string)mail.Body) ?? string.Empty;
            string newBody = body;
            var images = new System.Collections.Generic.Dictionary<string, string>(StringComparer.Ordinal);
            string? message = null;
            if (otherSender || byKind)
            {
                // Signature de l'adresse d'envoi et du type de message à la place de celle mise par Outlook (avec ou sans mode strict).
                SenderSwap? swap = current.ForMessage(account, otherSender ? sender : null, body, html, kind);
                if (swap?.NewBody is not null)
                {
                    newBody = swap.NewBody;
                    Merge(images, swap.Images);
                    message = Describe(swap, otherSender, kind);
                }
            }

            // Mode strict : contrôle de la signature de l'adresse d'envoi réelle, pour ce type de message.
            OutgoingCheck? check = current.CheckOutgoing(otherSender ? sender : account, newBody, html, kind);
            if (check?.NewBody is not null)
            {
                newBody = check.NewBody;
                Merge(images, check.Images);
                message = check.Outcome switch
                {
                    ApplyOutcome.Inserted => "la signature avait été effacée, elle a été remise.",
                    ApplyOutcome.Replaced => "la signature avait été modifiée, elle a été rétablie.",
                    ApplyOutcome.ReplacedOutlookSignature => "une autre signature avait été choisie, la signature officielle a été remise.",
                    ApplyOutcome.ReplacedHandwritten => "la signature tapée à la main a été remplacée par la signature officielle.",
                    _ => "signature vérifiée.",
                };
            }

            if (message is null || string.Equals(newBody, body, StringComparison.Ordinal))
            {
                return;
            }

            foreach ((string name, string path) in images)
            {
                if (!newBody.Contains(SignatureAssets.Scheme + name, StringComparison.Ordinal))
                {
                    continue;
                }

                dynamic attachment = mail.Attachments.Add(path, 1, 0, name);
                added.Add(attachment);
                attachment.PropertyAccessor.SetProperty(ContentIdProperty, name);
                attachment.PropertyAccessor.SetProperty(HiddenProperty, true);
                newBody = newBody.Replace(SignatureAssets.Scheme + name, "cid:" + name, StringComparison.Ordinal);
            }

            if (html)
            {
                mail.HTMLBody = SignatureAssets.RemoveImages(newBody);
            }
            else
            {
                mail.Body = newBody;
            }

            committed = true; // le corps renvoie désormais aux images jointes : elles restent
            log("Message envoyé : " + message);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Appelé par Outlook : aucune exception ne doit remonter (le message part tel quel).
            int removed = committed ? 0 : RemoveAttachments(added);
            log("Contrôle à l'envoi : vérification impossible (" + ex.GetType().Name + ") — message envoyé tel quel"
                + (removed > 0 ? " (" + removed.ToString(System.Globalization.CultureInfo.InvariantCulture) + " image(s) jointe(s) retirée(s))." : "."));
        }
    }

    /// <summary>Retire les pièces jointes ajoutées ; chacune indépendamment (une erreur n'empêche pas les autres).</summary>
    private static int RemoveAttachments(System.Collections.Generic.List<dynamic> added)
    {
        int removed = 0;
        foreach (dynamic attachment in added)
        {
            try
            {
                attachment.Delete();
                removed++;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Pièce jointe déjà retirée ou objet libéré : rien d'autre à faire (aucune exception ne doit remonter à Outlook).
            }
        }

        return removed;
    }

    /// <summary>Ligne du journal après un changement de signature à l'envoi (sans contenu du message ni destinataire).</summary>
    private static string Describe(SenderSwap swap, bool otherSender, AudienceKind kind)
    {
        string who = otherSender ? "envoyé au nom de " + swap.Sender : kind == AudienceKind.Internal ? "message interne" : "destinataire extérieur";
        return swap.Outcome switch
        {
            SwapOutcome.Removed => who + " (règle « aucune signature ») : signature retirée.",
            _ when otherSender => who + (kind == AudienceKind.Internal ? " (message interne)" : string.Empty) + " : sa signature a été mise à la place de celle du compte.",
            _ when kind == AudienceKind.Internal => who + " : la signature des messages internes a été mise.",
            _ => who + " : la signature habituelle a été remise à la place de celle des messages internes.",
        };
    }

    /// <summary>
    /// Destinataires du message (À, Cc, Cci), lus un par un tant qu'ils sont internes (<see cref="MessageAudience.Decide"/>
    /// s'arrête au premier externe). Adresse e-mail d'un domaine interne : rien d'autre n'est lu ; sinon l'annuaire
    /// Exchange (utilisateur ou liste de l'organisation) est consulté. Toute erreur : destinataire inconnu (externe).
    /// </summary>
    private static System.Collections.Generic.IEnumerable<MessageRecipient> Recipients(dynamic mail, System.Collections.Generic.IReadOnlyList<string> domains)
    {
        int count = ReadCount(mail);
        if (count <= 0)
        {
            yield return new MessageRecipient(null, false); // destinataires illisibles : message externe
            yield break;
        }

        for (int i = 1; i <= count; i++)
        {
            yield return ReadRecipient(mail, i, domains);
        }
    }

    private static int ReadCount(dynamic mail)
    {
        try
        {
            return (int)mail.Recipients.Count;
        }
        catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or InvalidCastException or InvalidComObjectException)
        {
            return -1;
        }
    }

    private static MessageRecipient ReadRecipient(dynamic mail, int index, System.Collections.Generic.IReadOnlyList<string> domains)
    {
        try
        {
            dynamic recipient = mail.Recipients.Item(index);
            string? address = Read(() => (string?)recipient.Address);
            if (address is not null && address.Contains('@', StringComparison.Ordinal))
            {
                return new MessageRecipient(address, false); // adresse e-mail : le domaine suffit
            }

            string? smtp = Read(() => (string?)recipient.PropertyAccessor.GetProperty(SmtpAddressProperty));
            if (smtp is not null && MessageAudience.IsInternalDomain(smtp, domains))
            {
                return new MessageRecipient(smtp, false);
            }

            // Adresse Exchange : utilisateur ou liste de distribution de l'organisation ?
            dynamic? entry = recipient.AddressEntry;
            if (entry is not null)
            {
                dynamic? user = entry.GetExchangeUser();
                if (user is not null)
                {
                    return new MessageRecipient(Read(() => (string?)user.PrimarySmtpAddress) ?? smtp, true);
                }

                dynamic? list = entry.GetExchangeDistributionList();
                if (list is not null)
                {
                    return new MessageRecipient(Read(() => (string?)list.PrimarySmtpAddress) ?? smtp, true);
                }
            }

            return new MessageRecipient(smtp ?? address, false);
        }
        catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or InvalidCastException
            or ArgumentException or NotSupportedException or UnauthorizedAccessException or InvalidComObjectException)
        {
            return new MessageRecipient(null, false); // au moindre doute : externe
        }
    }

    /// <summary>Lecture d'une propriété d'Outlook : une erreur (propriété absente, refus, compte non Exchange) donne <c>null</c>.</summary>
    private static string? Read(Func<string?> read)
    {
        try
        {
            string? value = read();
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }
        catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or InvalidCastException
            or ArgumentException or NotSupportedException or UnauthorizedAccessException or InvalidComObjectException)
        {
            return null;
        }
    }

    private static void Merge(System.Collections.Generic.Dictionary<string, string> images, System.Collections.Generic.IReadOnlyDictionary<string, string> more)
    {
        foreach ((string name, string path) in more)
        {
            images[name] = path;
        }
    }

    private bool StrictMode()
    {
        try
        {
            return runner().SendCheckEnabled;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }

    private void Notice(string message)
    {
        if (message != lastNotice)
        {
            lastNotice = message;
            log(message);
        }
    }

    /// <summary>
    /// Outlook en cours d'exécution, ou <c>null</c> (avec la raison). Jamais démarré par l'agent. Les applications Office
    /// ne s'inscrivent pas toujours tout de suite dans la table des objets actifs de Windows : si Outlook tourne dans la
    /// session sans y être inscrit, on le rejoint par création COM (Outlook n'a qu'une instance : c'est celle qui est ouverte).
    /// </summary>
    private static object? ActiveOutlook(out string detail) => ActiveOutlook(out detail, out _);

    /// <param name="retry">Vrai quand il suffit d'attendre (Outlook fermé) ; faux pour un refus à examiner.</param>
    private static object? ActiveOutlook(out string detail, out bool retry)
    {
        retry = false;
        int hr = CLSIDFromProgID("Outlook.Application", out Guid clsid);
        if (hr != 0)
        {
            detail = "Outlook n'est pas enregistré sur ce PC (code " + Code(hr) + ").";
            return null;
        }

        hr = GetActiveObject(in clsid, IntPtr.Zero, out IntPtr unknown);
        if (hr == 0 && unknown != IntPtr.Zero)
        {
            try
            {
                detail = "Outlook rejoint.";
                return Marshal.GetObjectForIUnknown(unknown);
            }
            finally
            {
                Marshal.Release(unknown);
            }
        }

        if (!OutlookRunning())
        {
            detail = "il démarrera dès qu'Outlook sera ouvert.";
            retry = true;
            return null;
        }

        try
        {
            Type type = Type.GetTypeFromProgID("Outlook.Application", throwOnError: true)!;
            detail = "Outlook rejoint (création COM).";
            return Activator.CreateInstance(type);
        }
        catch (Exception ex) when (ex is COMException or UnauthorizedAccessException or TypeLoadException or InvalidOperationException)
        {
            detail = "Outlook est ouvert mais refuse la connexion de l'agent (codes " + Code(hr) + " / " + Code(ex.HResult)
                + ") — Outlook ou l'agent est-il lancé « en tant qu'administrateur » ?";
            return null;
        }
    }

    /// <summary>Outlook ouvert dans la session de l'utilisateur (même session que l'agent).</summary>
    private static bool OutlookRunning()
    {
        int session = System.Diagnostics.Process.GetCurrentProcess().SessionId;
        foreach (System.Diagnostics.Process process in System.Diagnostics.Process.GetProcessesByName("OUTLOOK"))
        {
            using (process)
            {
                if (process.SessionId == session)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static string Code(int hr) => "0x" + hr.ToString("X8", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Diagnostic : Outlook joignable et événement d'envoi trouvé ? (sans s'abonner).</summary>
    public static string Probe()
    {
        object? app;
        string detail;
        try
        {
            app = ActiveOutlook(out detail);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return "erreur en rejoignant Outlook (" + ex.GetType().Name + " " + Code(ex.HResult) + ").";
        }

        if (app is null)
        {
            return "non connecté — " + detail;
        }

        try
        {
            return FindItemSend(app) is (Guid iid, int dispid)
                ? "prêt — " + detail + " Événement d'envoi trouvé (interface " + iid.ToString("B") + ", n° " + dispid.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")."
                : "événement d'envoi introuvable dans la bibliothèque de types d'Outlook.";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return "erreur en lisant la bibliothèque de types d'Outlook (" + ex.GetType().Name + " " + Code(ex.HResult) + ").";
        }
        finally
        {
            Release(app);
        }
    }

    /// <summary>Interface d'événements par défaut de la classe « Application » et identifiant de « ItemSend », d'après la bibliothèque de types.</summary>
    private static (Guid Interface, int DispId)? FindItemSend(object app)
    {
        if (((IDispatchTypeInfo)app).GetTypeInfo(0, 0, out ITypeInfo? info) != 0 || info is null)
        {
            return null;
        }

        info.GetContainingTypeLib(out ITypeLib library, out _);
        for (int i = 0; i < library.GetTypeInfoCount(); i++)
        {
            library.GetTypeInfoType(i, out TYPEKIND kind);
            library.GetDocumentation(i, out string name, out _, out _, out _);
            if (kind != TYPEKIND.TKIND_COCLASS || name != "Application")
            {
                continue;
            }

            library.GetTypeInfo(i, out ITypeInfo coclass);
            TYPEATTR attributes = Attributes(coclass);
            for (int j = 0; j < attributes.cImplTypes; j++)
            {
                coclass.GetImplTypeFlags(j, out IMPLTYPEFLAGS flags);
                if (!flags.HasFlag(IMPLTYPEFLAGS.IMPLTYPEFLAG_FDEFAULT) || !flags.HasFlag(IMPLTYPEFLAGS.IMPLTYPEFLAG_FSOURCE))
                {
                    continue;
                }

                coclass.GetRefTypeOfImplType(j, out int reference);
                coclass.GetRefTypeInfo(reference, out ITypeInfo events);
                TYPEATTR eventsAttributes = Attributes(events);
                return FindMember(events, eventsAttributes.cFuncs, "ItemSend") is int dispid ? (eventsAttributes.guid, dispid) : null;
            }
        }

        return null;
    }

    /// <summary>
    /// Identifiant d'un membre d'après son nom, en parcourant les fonctions de l'interface. ITypeInfo.GetIDsOfNames n'est pas
    /// utilisable ici : la bibliothèque de types vient du processus d'Outlook et cette méthode n'est pas transmise d'un
    /// processus à l'autre (E_NOTIMPL).
    /// </summary>
    private static int? FindMember(ITypeInfo info, int count, string name)
    {
        for (int k = 0; k < count; k++)
        {
            info.GetFuncDesc(k, out IntPtr pointer);
            int memberId;
            try
            {
                memberId = Marshal.PtrToStructure<FUNCDESC>(pointer).memid;
            }
            finally
            {
                info.ReleaseFuncDesc(pointer);
            }

            info.GetDocumentation(memberId, out string member, out _, out _, out _);
            if (string.Equals(member, name, StringComparison.OrdinalIgnoreCase))
            {
                return memberId;
            }
        }

        return null;
    }

    private static TYPEATTR Attributes(ITypeInfo info)
    {
        info.GetTypeAttr(out IntPtr pointer);
        try
        {
            return Marshal.PtrToStructure<TYPEATTR>(pointer);
        }
        finally
        {
            info.ReleaseTypeAttr(pointer);
        }
    }

    [LibraryImport("ole32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int CLSIDFromProgID(string progId, out Guid clsid);

    [LibraryImport("oleaut32.dll")]
    private static partial int GetActiveObject(in Guid clsid, IntPtr reserved, out IntPtr unknown);
}
