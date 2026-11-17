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

        private void Prune(long activeVersion)
        {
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
