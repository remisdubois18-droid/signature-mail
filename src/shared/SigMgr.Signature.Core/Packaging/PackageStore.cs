using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace SigMgr.Signature.Core.Packaging
{
    /// <summary>
    /// Stockage local des paquets d'un consommateur (passerelle, connecteur) avec activation atomique.
    /// Arborescence : <c>staging/</c> (téléchargements), <c>packages/&lt;version&gt;/</c> (paquets vérifiés),
    /// <c>current</c> (pointeur vers la version active, remplacé atomiquement).
    /// Un seul écrivain est supposé (le service de synchronisation) ; les lecteurs ne lisent que le pointeur.
    /// </summary>
    public sealed class PackageStore
    {
        private const string PointerFileName = "current";
        private readonly string root;

        public PackageStore(string rootDirectory)
        {
            if (string.IsNullOrWhiteSpace(rootDirectory))
            {
                throw new ArgumentException("Répertoire racine obligatoire.", nameof(rootDirectory));
            }

            root = Path.GetFullPath(rootDirectory);
            Directory.CreateDirectory(StagingRoot);
            Directory.CreateDirectory(PackagesRoot);
        }

        /// <summary>Nombre de versions valides conservées pour un retour rapide.</summary>
        public int RetainedVersions { get; set; } = 10;

        private string StagingRoot => Path.Combine(root, "staging");

        private string PackagesRoot => Path.Combine(root, "packages");

        private string PointerPath => Path.Combine(root, PointerFileName);

        /// <summary>Crée un répertoire de préparation sur le même volume que le stockage (déplacement atomique).</summary>
        public string CreateStagingDirectory()
        {
            string path = Path.Combine(StagingRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }

        /// <summary>Version active, ou <c>null</c> si aucune version n'est active ou si le pointeur est illisible.</summary>
        public long? ReadActiveVersion()
        {
            try
            {
                if (!File.Exists(PointerPath))
                {
                    return null;
                }

                string content = File.ReadAllText(PointerPath, Encoding.ASCII).Trim();
                return long.TryParse(content, NumberStyles.None, CultureInfo.InvariantCulture, out long version) && version > 0
                    ? version
                    : (long?)null;
            }
            catch (IOException)
            {
                return null;
            }
        }

        /// <summary>
        /// Vérifie puis active un paquet préparé. En cas d'échec, la version active reste inchangée
        /// et le répertoire de préparation est laissé en place pour diagnostic.
        /// </summary>
        public PackageVerificationResult Activate(string stagingDirectory, PackagePolicy policy)
        {
            if (stagingDirectory is null)
            {
                throw new ArgumentNullException(nameof(stagingDirectory));
            }

            long? active = ReadActiveVersion();
            PackageVerificationResult result = PackageVerifier.Verify(stagingDirectory, policy, active);
            if (!result.IsValid)
            {
                return result;
            }

            long version = result.Manifest!.Version;
            string target = VersionDirectory(version);
            try
            {
                if (Directory.Exists(target))
                {
                    return PackageVerificationResult.Reject(PackageRejectionReason.AlreadyInstalled, "version " + version + " déjà présente");
                }

                Directory.Move(stagingDirectory, target);
                WritePointerAtomically(version);
                Prune(version);
                return result;
            }
            catch (IOException ex)
            {
                return PackageVerificationResult.Reject(PackageRejectionReason.IoError, ex.Message);
            }
            catch (UnauthorizedAccessException ex)
            {
                return PackageVerificationResult.Reject(PackageRejectionReason.IoError, ex.Message);
            }
        }

        /// <summary>
        /// Remplace la version active par un paquet de <b>la même version</b> (paquet propre à un poste dont le périmètre a
        /// changé : compte ajouté, fiche modifiée). Toutes les vérifications d'<see cref="Activate"/> s'appliquent, sauf
        /// « strictement plus récent » : le numéro doit être exactement celui de la version active (jamais plus ancien).
        /// En cas d'échec, la version active reste en place.
        /// </summary>
        public PackageVerificationResult ReplaceActive(string stagingDirectory, PackagePolicy policy)
        {
            if (stagingDirectory is null)
            {
                throw new ArgumentNullException(nameof(stagingDirectory));
            }
            long? active = ReadActiveVersion();
            if (!active.HasValue)
            {
                return Activate(stagingDirectory, policy);
            }
            PackageVerificationResult result = PackageVerifier.Verify(stagingDirectory, policy, active.Value - 1);
            if (!result.IsValid)
            {
                return result;
            }
            if (result.Manifest!.Version != active.Value)
            {
                return PackageVerificationResult.Reject(PackageRejectionReason.NotNewerThanActive, "version " + result.Manifest.Version + " différente de la version active");
            }
            string target = VersionDirectory(active.Value);
            string previous = target + ".remplace-" + Guid.NewGuid().ToString("N");
            try
            {
                bool hadTarget = Directory.Exists(target);
                if (hadTarget)
                {
                    Directory.Move(target, previous);
                }
                try
                {
                    Directory.Move(stagingDirectory, target);
                }
                catch (Exception ex) when (hadTarget && (ex is IOException || ex is UnauthorizedAccessException))
                {
                    Directory.Move(previous, target);
                    throw;
                }
                WritePointerAtomically(active.Value);
                if (hadTarget)
                {
                    TryDelete(previous);
                }
                return result;
            }
            catch (IOException ex)
            {
                return PackageVerificationResult.Reject(PackageRejectionReason.IoError, ex.Message);
            }
            catch (UnauthorizedAccessException ex)
            {
                return PackageVerificationResult.Reject(PackageRejectionReason.IoError, ex.Message);
            }
        }

        /// <summary>
        /// Charge la version active en la re-vérifiant entièrement. Renvoie un rejet si le paquet
        /// installé a été altéré depuis son activation.
        /// </summary>
        public PackageVerificationResult LoadActive(PackagePolicy policy, out string? packageDirectory)
        {
            packageDirectory = null;
            long? active = ReadActiveVersion();
            if (!active.HasValue)
            {
                return PackageVerificationResult.Reject(PackageRejectionReason.MissingManifest, "aucune version active");
            }

            string directory = VersionDirectory(active.Value);
            PackageVerificationResult result = PackageVerifier.VerifyInstalled(directory, policy, active.Value);
            if (result.IsValid)
            {
                packageDirectory = directory;
            }

            return result;
        }

        private string VersionDirectory(long version) => Path.Combine(PackagesRoot, version.ToString(CultureInfo.InvariantCulture));

        private void WritePointerAtomically(long version)
        {
            string temp = PointerPath + ".tmp";
            byte[] content = Encoding.ASCII.GetBytes(version.ToString(CultureInfo.InvariantCulture));
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                stream.Write(content, 0, content.Length);
                stream.Flush(true);
            }

            if (File.Exists(PointerPath))
            {
                // Remplacement atomique (rename) : un lecteur voit l'ancienne ou la nouvelle version, jamais un état intermédiaire.
                File.Replace(temp, PointerPath, null);
            }
            else
            {
                File.Move(temp, PointerPath);
            }
        }

        /// <summary>
        /// Efface toutes les versions sauf l'active, et les préparations en cours ou en échec : un poste qui reçoit
        /// désormais un paquet limité à ses comptes ne garde pas d'anciennes publications complètes sur son disque.
        /// </summary>
        public void PurgeInactive()
        {
            long? active = ReadActiveVersion();
            foreach (string directory in Directory.GetDirectories(PackagesRoot))
            {
                if (!active.HasValue || !string.Equals(Path.GetFileName(directory), active.Value.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal))
                {
                    TryDelete(directory);
                }
            }
            foreach (string directory in Directory.GetDirectories(StagingRoot))
            {
                TryDelete(directory);
            }
        }

        private static void TryDelete(string directory)
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (IOException)
            {
                // Nettoyage non bloquant.
            }
            catch (UnauthorizedAccessException)
            {
                // Idem.
            }
        }

        private void Prune(long activeVersion)
        {
            // Restes d'un remplacement interrompu (ReplaceActive) : jamais une version valide, toujours effacés.
            foreach (string leftover in Directory.GetDirectories(PackagesRoot, "*.remplace-*"))
            {
                TryDelete(leftover);
            }

            List<long> versions = Directory.GetDirectories(PackagesRoot)
                .Select(Path.GetFileName)
                .Select(name => long.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out long v) ? v : -1)
                .Where(v => v > 0 && v != activeVersion)
                .OrderByDescending(v => v)
                .ToList();

            foreach (long obsolete in versions.Skip(Math.Max(0, RetainedVersions - 1)))
            {
                try
                {
                    Directory.Delete(VersionDirectory(obsolete), recursive: true);
                }
                catch (IOException)
                {
                    // Le nettoyage n'est jamais bloquant : il sera retenté à la prochaine activation.
                }
                catch (UnauthorizedAccessException)
                {
                    // Idem.
                }
            }
        }
    }

}
