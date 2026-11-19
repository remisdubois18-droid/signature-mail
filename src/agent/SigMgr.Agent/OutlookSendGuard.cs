using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Versioning;
using SigMgr.Gateway;
using SigMgr.Signature.Core.Assets;

namespace SigMgr.Agent.Host;

/// <summary>
/// Contrôle à l'envoi dans Outlook classique (mode strict) : l'agent s'abonne à l'événement « ItemSend » de l'objet
/// Application d'Outlook par automatisation COM, depuis son propre processus — un problème de l'agent ne peut pas
/// bloquer Outlook. Si la signature officielle a été effacée ou remplacée, elle est remise juste avant l'envoi
/// (images jointes en pièces cachées « cid: »). En cas d'erreur, le message part tel quel : il n'est jamais bloqué.
/// L'interface d'événements et l'identifiant de « ItemSend » sont lus dans la bibliothèque de types d'Outlook.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed partial class OutlookSendGuard : IDisposable
{
    // Propriétés MAPI publiques : identifiant de contenu d'une pièce jointe (image « cid: ») et pièce jointe cachée.
    private const string ContentIdProperty = "http://schemas.microsoft.com/mapi/proptag/0x3712001F";
    private const string HiddenProperty = "http://schemas.microsoft.com/mapi/proptag/0x7FFE000B";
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

    /// <summary>Active ou retire le contrôle ; à appeler à chaque passage de l'agent (Outlook peut être ouvert ou fermé entre-temps).</summary>
    public void Update(bool enabled)
    {
        if (!enabled)
        {
            if (application is not null)
            {
                Detach();
                Notice("Contrôle à l'envoi arrêté (mode strict désactivé).");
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
            Notice("Contrôle à l'envoi actif : si la signature est effacée dans un message, elle est remise au moment de l'envoi.");
            Status = new AgentSendCheck(AgentSendCheckState.Active, "Outlook rejoint : signature contrôlée à chaque envoi");
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or ArgumentException)
        {
            Notice("Contrôle à l'envoi indisponible (" + ex.GetType().Name + " " + ex.HResult.ToString("X8", System.Globalization.CultureInfo.InvariantCulture) + ").");
            Status = new AgentSendCheck(AgentSendCheckState.Unavailable,
                "Outlook refuse l'abonnement à l'envoi (" + ex.GetType().Name + " " + ex.HResult.ToString("X8", System.Globalization.CultureInfo.InvariantCulture) + ")");
            Marshal.FinalReleaseComObject(app);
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
        catch (Exception ex) when (ex is COMException or InvalidComObjectException or ArgumentException)
        {
            // Outlook déjà fermé.
        }

        try
        {
            Marshal.FinalReleaseComObject(application);
        }
        catch (ArgumentException)
        {
            // déjà libéré
        }

        application = null;
        handler = null;
    }

    private bool Alive()
    {
        try
        {
            dynamic app = application!;
            return ((string)app.Name).Length > 0;
        }
        catch (Exception ex) when (ex is COMException or InvalidComObjectException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            return false;
        }
    }

    private void OnItemSend(object item, ref bool cancel)
    {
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

            string? sender = null;
            try
            {
                dynamic account = mail.SendUsingAccount;
                if (account is not null)
                {
                    sender = (string)account.SmtpAddress;
                }
            }
            catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
            {
                // compte d'envoi inconnu : premier compte d'Outlook
            }

            bool html = format == FormatHtml;
            string body = html ? (string)mail.HTMLBody : (string)mail.Body;
            OutgoingCheck? check = runner().CheckOutgoing(sender, body ?? string.Empty, html);
            if (check?.NewBody is null)
            {
                return;
            }

            string newBody = check.NewBody;
            foreach ((string name, string path) in check.Images)
            {
                dynamic attachment = mail.Attachments.Add(path, 1, 0, name);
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

            log("Message envoyé : " + check.Outcome switch
            {
                ApplyOutcome.Inserted => "la signature avait été effacée, elle a été remise.",
                ApplyOutcome.Replaced => "la signature avait été modifiée, elle a été rétablie.",
                ApplyOutcome.ReplacedOutlookSignature => "une autre signature avait été choisie, la signature officielle a été remise.",
                ApplyOutcome.ReplacedHandwritten => "la signature tapée à la main a été remplacée par la signature officielle.",
                _ => "signature vérifiée.",
            });
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException
            or IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException or ArgumentException
            or System.Collections.Generic.KeyNotFoundException or InvalidOperationException)
        {
            log("Contrôle à l'envoi : vérification impossible (" + ex.GetType().Name + ") — message envoyé tel quel.");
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
        object? app = ActiveOutlook(out string detail);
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
        catch (Exception ex) when (ex is COMException or InvalidCastException or ArgumentException)
        {
            return "erreur en lisant la bibliothèque de types d'Outlook (" + ex.GetType().Name + " " + Code(ex.HResult) + ").";
        }
        finally
        {
            Marshal.FinalReleaseComObject(app);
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
                int[] ids = new int[1];
                events.GetIDsOfNames(["ItemSend"], 1, ids);
                return (Attributes(events).guid, ids[0]);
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
