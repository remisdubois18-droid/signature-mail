using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using SigMgr.Gateway.Milter;
using SigMgr.Signature.Core.Packaging;

namespace SigMgr.Gateway;

/// <summary>
/// Fournit la politique active, rechargée <b>hors du chemin des messages</b> quand une nouvelle version est
/// activée dans le stockage local. Un paquet invalide est refusé : la dernière politique valide reste en place.
/// </summary>
public sealed class PolicyProvider : IDisposable
{
    private readonly PackageStore store;
    private readonly PackagePolicy packagePolicy;
    private readonly Action<GatewayEvent> log;
    private readonly string? assetBaseUrl;
    private readonly object reloadGate = new();
    private Timer? timer;
    private volatile GatewayPolicy? current;

    /// <param name="assetBaseUrl">Adresse d'hébergement des images envoyées depuis le PC ; sans elle, ces images sont retirées.</param>
    public PolicyProvider(PackageStore store, PackagePolicy packagePolicy, Action<GatewayEvent> log, string? assetBaseUrl = null)
    {
        if (assetBaseUrl is not null && !GatewayPolicy.IsValidAssetBaseUrl(assetBaseUrl))
        {
            throw new ArgumentException("Adresse d'hébergement des images invalide (https://… attendu) : " + assetBaseUrl, nameof(assetBaseUrl));
        }

        this.assetBaseUrl = assetBaseUrl;
        this.store = store ?? throw new ArgumentNullException(nameof(store));
        this.packagePolicy = packagePolicy ?? throw new ArgumentNullException(nameof(packagePolicy));
        this.log = log ?? throw new ArgumentNullException(nameof(log));
    }

    public GatewayPolicy? Current => current;

    /// <returns>Vrai si une nouvelle politique a été chargée.</returns>
    public bool Reload()
    {
        lock (reloadGate)
        {
            long? active = store.ReadActiveVersion();
            if (active is null || (current is not null && current.Version == active.Value))
            {
                return false;
            }

            PackageVerificationResult verification = store.LoadActive(packagePolicy, out string? directory);
            if (!verification.IsValid || directory is null)
            {
                log(new GatewayEvent("critical", "policy", "Rejected", 0, active, null, "paquet actif refusé (" + verification.Reason + ") : la politique précédente reste en vigueur"));
                return false;
            }

            try
            {
                current = GatewayPolicy.Load(directory, assetBaseUrl);
                log(new GatewayEvent("info", "policy", "Loaded", 0, current.Version, null, current.AddressCount + " adresses"));
                return true;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException or KeyNotFoundException)
            {
                log(new GatewayEvent("critical", "policy", "Rejected", 0, active, null, "politique illisible : " + ex.Message));
                return false;
            }
        }
    }

    public void StartWatching(TimeSpan interval)
    {
        timer = new Timer(_ =>
        {
            try
            {
                Reload();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                log(new GatewayEvent("critical", "policy", "Error", 0, null, null, ex.GetType().Name + " : " + ex.Message));
            }
        }, null, interval, interval);
    }

    public void Dispose() => timer?.Dispose();
}

/// <summary>Processeur de messages adossé à la politique courante (une instance d'applicateur par version).</summary>
public sealed class PolicyMessageProcessor : IMessageProcessor
{
    private readonly Func<GatewayPolicy?> policy;
    private readonly ProcessedStamp stamp;
    private readonly SignatureApplierOptions options;
    private readonly Func<DkimSigningService?> dkim;
    private SignatureApplier? applier;
    private DkimSigningService? applierDkim;

    /// <param name="dkim">Signature DKIM courante (rechargée à chaud par <see cref="DkimProvider"/>) ; <c>null</c> = sans DKIM.</param>
    public PolicyMessageProcessor(Func<GatewayPolicy?> policy, ProcessedStamp stamp, SignatureApplierOptions options, Func<DkimSigningService?>? dkim = null)
    {
        this.dkim = dkim ?? (static () => null);
        this.policy = policy ?? throw new ArgumentNullException(nameof(policy));
        this.stamp = stamp ?? throw new ArgumentNullException(nameof(stamp));
        this.options = options ?? throw new ArgumentNullException(nameof(options));
    }

    public bool IsAuthorized(IReadOnlyList<HeaderField> headers) => options.SubmissionToken?.IsValid(headers) ?? true;

    public ApplyResult Process(IReadOnlyList<HeaderField> headers, byte[] body, MessageEnvelope envelope)
    {
        GatewayPolicy? currentPolicy = policy();
        if (currentPolicy is null)
        {
            List<HeaderChange> changes = options.SubmissionToken is null ? [] : SubmissionToken.Removals(headers);
            HeaderChange? stampOnly = FailureStamp(headers);
            if (stampOnly is not null)
            {
                changes.Add(stampOnly);
            }

            return new ApplyResult(ApplyOutcome.SkippedNoAssignment, "aucune politique active : message transmis inchangé", null, changes, null);
        }

        // Une instance d'applicateur par couple (politique, clés DKIM) ; remplacée quand l'un des deux change.
        DkimSigningService? currentDkim = dkim();
        SignatureApplier? current = applier;
        if (current is null || current.PolicyVersion != currentPolicy.Version || !ReferenceEquals(applierDkim, currentDkim))
        {
            current = new SignatureApplier(currentPolicy, stamp, options, currentDkim);
            applierDkim = currentDkim;
            applier = current;
        }

        return current.ApplyForDelivery(headers, body, envelope);
    }

    public HeaderChange? FailureStamp(IReadOnlyList<HeaderField> headers)
    {
        ArgumentNullException.ThrowIfNull(headers);
        string messageId = string.Empty;
        foreach (HeaderField header in headers)
        {
            if (header.Name.Equals("Message-ID", StringComparison.OrdinalIgnoreCase))
            {
                messageId = header.Value.Trim();
                break;
            }
        }

        return new HeaderChange(ProcessedStamp.HeaderName, 0, stamp.Create(messageId, policy()?.Version ?? 0, "FailOpen"));
    }
}
