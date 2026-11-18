using System;
using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;
using SigMgr.Rendering;

namespace SigMgr.Server.Workspace;

/// <summary>Image envoyée depuis le PC : nom (référence <c>asset:</c>) et dimensions lues dans le fichier.</summary>
public sealed record StoredAsset(string Name, string Source, int Width, int Height);

/// <summary>Images des signatures, conservées dans l'espace de travail (nom = empreinte du contenu).</summary>
public sealed partial class WorkspaceStore
{
    public const int MaxAssetBytes = 1024 * 1024;

    private string AssetsRoot => Path.Combine(Root, "assets");

    /// <exception cref="ArgumentException">Fichier qui n'est pas une image PNG, JPEG ou GIF, ou trop volumineux.</exception>
    public async Task<StoredAsset> SaveAssetAsync(byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Length > MaxAssetBytes)
        {
            throw new ArgumentException("Image trop volumineuse (1 Mo au plus) : réduisez-la avant de l'envoyer.");
        }

        (string extension, int width, int height) = Inspect(content)
            ?? throw new ArgumentException("Format non reconnu : choisissez une image PNG, JPG ou GIF.");
        string name = Convert.ToHexStringLower(SHA256.HashData(content))[..32] + "." + extension;
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(AssetsRoot);
            string path = Path.Combine(AssetsRoot, name);
            if (!File.Exists(path))
            {
                string temporary = path + ".tmp";
                await File.WriteAllBytesAsync(temporary, content).ConfigureAwait(false);
                File.Move(temporary, path, overwrite: true);
            }
        }
        finally
        {
            gate.Release();
        }

        return new StoredAsset(name, AssetReference.Scheme + name, width, height);
    }

    /// <summary>Contenu d'une image, ou <c>null</c> (nom invalide ou absent).</summary>
    public byte[]? GetAsset(string name)
    {
        if (!AssetReference.IsValidName(name))
        {
            return null;
        }

        string path = Path.Combine(AssetsRoot, name);
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    public static string AssetContentType(string name) => Path.GetExtension(name) switch
    {
        ".png" => "image/png",
        ".jpg" => "image/jpeg",
        ".gif" => "image/gif",
        _ => "application/octet-stream",
    };

    /// <summary>Type et dimensions d'après les octets eux-mêmes (l'extension du fichier envoyé n'est pas crue).</summary>
    internal static (string Extension, int Width, int Height)? Inspect(byte[] data)
    {
        ReadOnlySpan<byte> d = data;
        if (d.Length >= 24 && d[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }) && d.Slice(12, 4).SequenceEqual("IHDR"u8))
        {
            return ("png", BinaryPrimitives.ReadInt32BigEndian(d.Slice(16, 4)), BinaryPrimitives.ReadInt32BigEndian(d.Slice(20, 4)));
        }

        if (d.Length >= 10 && (d[..6].SequenceEqual("GIF87a"u8) || d[..6].SequenceEqual("GIF89a"u8)))
        {
            return ("gif", BinaryPrimitives.ReadUInt16LittleEndian(d.Slice(6, 2)), BinaryPrimitives.ReadUInt16LittleEndian(d.Slice(8, 2)));
        }

        if (d.Length >= 4 && d[0] == 0xFF && d[1] == 0xD8 && d[2] == 0xFF)
        {
            // Segments JPEG : la taille est dans le premier marqueur SOFn (hors DHT, JPG et DAC).
            int i = 2;
            while (i + 9 < d.Length)
            {
                if (d[i] != 0xFF)
                {
                    i++;
                    continue;
                }

                byte marker = d[i + 1];
                if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
                {
                    return ("jpg", BinaryPrimitives.ReadUInt16BigEndian(d.Slice(i + 7, 2)), BinaryPrimitives.ReadUInt16BigEndian(d.Slice(i + 5, 2)));
                }

                if (marker is 0xD8 or 0x01 or (>= 0xD0 and <= 0xD7))
                {
                    i += 2;
                    continue;
                }

                i += 2 + BinaryPrimitives.ReadUInt16BigEndian(d.Slice(i + 2, 2));
            }
        }

        return null;
    }
}
