using System;
using System.Drawing;
using System.IO;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using SigMgr.Agent;

namespace SigMgr.Agent.Host;

/// <summary>
/// Icône de l'agent dans la zone de notification (à côté de l'horloge), quand il tourne en arrière-plan : « Mes coordonnées… »
/// (aussi au double-clic), « Ouvrir la console de signatures » (console de ce PC seulement), une ligne d'état, et
/// « Masquer cette icône… ». Pas de « Quitter » : l'agent est relancé automatiquement de toute façon.
/// L'icône vit sur son propre fil (STA, boucle de messages Windows) : elle ne bloque jamais la boucle de vérification, et
/// une erreur de l'icône est seulement notée dans le journal (l'agent continue sans elle).
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class TrayIcon : IDisposable
{
    private static readonly TimeSpan Debounce = TimeSpan.FromSeconds(3);

    private readonly Action openDetails;
    private readonly Action openConsole;
    private readonly Action<string> log;
    private readonly Thread thread;
    private readonly ManualResetEventSlim ready = new(false);
    private volatile SynchronizationContext? ui;
    private volatile string status = TrayStatus.Starting;
    private volatile bool consoleOffered;
    private NotifyIcon? icon;
    private ToolStripMenuItem? statusItem;
    private ToolStripMenuItem? consoleItem;
    private DateTime lastDetails = DateTime.MinValue;
    private int disposed;

    private TrayIcon(bool consoleOffered, Action openDetails, Action openConsole, Action<string> log)
    {
        this.consoleOffered = consoleOffered;
        this.openDetails = openDetails;
        this.openConsole = openConsole;
        this.log = log;
        thread = new Thread(Run) { IsBackground = true, Name = "Icône de la zone de notification" };
        thread.SetApartmentState(ApartmentState.STA);
    }

    /// <summary>Affiche l'icône ; <c>null</c> (et une ligne dans le journal) si c'est impossible.</summary>
    /// <param name="consoleOffered">Proposer « Ouvrir la console de signatures » (console de ce PC).</param>
    /// <param name="openDetails">Ouvre « Mes coordonnées » (appelé hors du fil de l'icône).</param>
    /// <param name="openConsole">Ouvre la console (appelé hors du fil de l'icône).</param>
    public static TrayIcon? Start(bool consoleOffered, Action openDetails, Action openConsole, Action<string> log)
    {
        ArgumentNullException.ThrowIfNull(log);
        TrayIcon? tray = null;
        try
        {
            tray = new TrayIcon(consoleOffered, openDetails, openConsole, log);
            tray.thread.Start();
            if (!tray.ready.Wait(TimeSpan.FromSeconds(10)))
            {
                log("Icône de la zone de notification : démarrage lent, l'agent continue sans l'attendre.");
            }

            return tray;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            log("Icône de la zone de notification indisponible (" + ex.Message + ") : l'agent continue sans elle.");
            tray?.ready.Dispose();
            return null;
        }
    }

    /// <summary>Nouvelle ligne d'état (appelable depuis n'importe quel fil).</summary>
    public void SetStatus(string text)
    {
        if (text == status)
        {
            return;
        }

        status = text;
        Post(ApplyStatus);
    }

    /// <summary>Affiche ou masque « Ouvrir la console de signatures » (la console de l'agent peut changer d'adresse).</summary>
    public void OfferConsole(bool offered)
    {
        if (offered == consoleOffered)
        {
            return;
        }

        consoleOffered = offered;
        Post(() =>
        {
            if (consoleItem is not null)
            {
                consoleItem.Visible = consoleOffered;
            }
        });
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
        {
            return;
        }

        // L'icône est retirée sur son fil (sinon elle resterait affichée jusqu'au passage de la souris).
        Post(Application.ExitThread);
        if (thread.IsAlive && !thread.Join(TimeSpan.FromSeconds(5)))
        {
            log("Icône de la zone de notification : arrêt lent, ignoré.");
        }

        ready.Dispose();
    }

    private void Run()
    {
        ContextMenuStrip? menu = null;
        Font? bold = null;
        try
        {
            try
            {
                // Icône nette aux échelles d'affichage 125 % et 150 % ; avant toute fenêtre du programme.
                Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException, threadScope: true);
            }
            catch (InvalidOperationException)
            {
                // réglage déjà fixé : sans conséquence
            }

            Application.ThreadException += (_, e) => log("Icône de la zone de notification : erreur ignorée (" + e.Exception.Message + ").");
            Application.EnableVisualStyles();
            var context = new WindowsFormsSynchronizationContext();
            SynchronizationContext.SetSynchronizationContext(context);

            menu = new ContextMenuStrip();
            statusItem = new ToolStripMenuItem(status) { Enabled = false };
            var details = new ToolStripMenuItem("Mes coordonnées…");
            bold = new Font(details.Font, FontStyle.Bold);
            details.Font = bold; // action du double-clic
            details.Click += (_, _) => OpenDetails();
            consoleItem = new ToolStripMenuItem("Ouvrir la console de signatures") { Visible = consoleOffered };
            consoleItem.Click += (_, _) => Launch(openConsole, "ouverture de la console");
            var hide = new ToolStripMenuItem("Masquer cette icône jusqu'à la prochaine ouverture de session");
            hide.Click += (_, _) =>
            {
                if (icon is not null)
                {
                    icon.Visible = false;
                    log("Icône de la zone de notification masquée jusqu'à la prochaine ouverture de session.");
                }
            };
            menu.Items.AddRange([statusItem, new ToolStripSeparator(), details, consoleItem, new ToolStripSeparator(), hide]);

            icon = new NotifyIcon
            {
                Icon = LoadIcon(),
                Text = TrayStatus.Tooltip(status),
                ContextMenuStrip = menu,
            };
            icon.MouseDoubleClick += (_, e) =>
            {
                if (e.Button == MouseButtons.Left)
                {
                    OpenDetails();
                }
            };
            icon.Visible = true;
            ui = context;
            ApplyStatus(); // état reçu pendant la création
            ready.Set();
            Application.Run();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            log("Icône de la zone de notification indisponible (" + ex.GetType().Name + " : " + ex.Message + ") : l'agent continue sans elle.");
        }
        finally
        {
            ui = null;
            if (icon is not null)
            {
                icon.Visible = false;
                icon.Icon?.Dispose();
                icon.Dispose();
            }

            menu?.Dispose();
            bold?.Dispose();
            try
            {
                ready.Set();
            }
            catch (ObjectDisposedException)
            {
                // arrêt de l'agent pendant le démarrage de l'icône
            }
        }
    }

    private void ApplyStatus()
    {
        string text = status;
        if (statusItem is not null)
        {
            statusItem.Text = text;
        }

        if (icon is not null)
        {
            icon.Text = TrayStatus.Tooltip(text);
        }
    }

    /// <summary>Double-clic ou menu : une seule fenêtre « Mes coordonnées » même si l'on clique plusieurs fois.</summary>
    private void OpenDetails()
    {
        DateTime now = DateTime.UtcNow;
        if (now - lastDetails < Debounce)
        {
            return;
        }

        lastDetails = now;
        Launch(openDetails, "ouverture de « Mes coordonnées »");
    }

    /// <summary>Action longue (démarrage d'un programme, attente de la console) : hors du fil de l'icône, erreurs notées.</summary>
    private void Launch(Action action, string what) =>
        _ = Task.Run(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                log("Icône de la zone de notification : " + what + " impossible (" + ex.Message + ").");
            }
        });

    private void Post(Action action)
    {
        SynchronizationContext? context = ui;
        if (context is null)
        {
            return;
        }

        try
        {
            context.Post(_ =>
            {
                try
                {
                    action();
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    log("Icône de la zone de notification : mise à jour impossible (" + ex.Message + ").");
                }
            }, null);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException or System.ComponentModel.InvalidAsynchronousStateException)
        {
            // fil de l'icône déjà arrêté
        }
    }

    /// <summary>Icône du programme (toutes tailles), à la taille des petites icônes de l'écran (16 px à 100 %, 24 px à 150 %).</summary>
    private static Icon LoadIcon()
    {
        using Stream? stream = typeof(TrayIcon).Assembly.GetManifestResourceStream("SignatureManager.ico");
        return stream is null ? (Icon)SystemIcons.Application.Clone() : new Icon(stream, SystemInformation.SmallIconSize);
    }
}
