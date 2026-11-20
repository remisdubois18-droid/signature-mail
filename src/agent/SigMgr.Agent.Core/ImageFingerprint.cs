using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace SigMgr.Agent;

/// <summary>
/// Reconnaît une image recopiée par une personne dans sa signature (par exemple un ancien logo), même si Outlook l'a
/// réenregistrée : octets identiques, ou, pour une image PNG, même « empreinte visuelle » (différence de luminosité sur
/// une grille 9 × 8, insensible au redimensionnement et à la recompression). Aucune dépendance : décodeur PNG minimal.
/// </summary>
public static class ImageFingerprint
{
    /// <summary>Nombre maximal de bits différents (sur 64) pour considérer deux images comme identiques.</summary>
    public const int MaxDistance = 6;

    private const int MaxPixels = 4_000_000;

    /// <summary>Vrai si <paramref name="candidate"/> est la même image que <paramref name="reference"/>.</summary>
    public static bool SameImage(byte[] candidate, byte[] reference)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(reference);
        if (candidate.AsSpan().SequenceEqual(reference))
        {
            return true;
        }

        Visual? a = Compute(candidate);
        Visual? b = Compute(reference);
        if (a is null || b is null)
        {
            return false;
        }

        // Proportions voisines (une image recadrée n'est plus la même) et empreintes proches.
        double ratio = a.Value.Ratio / b.Value.Ratio;
        return ratio > 0.85 && ratio < 1.18 && ulong.PopCount(a.Value.Hash ^ b.Value.Hash) <= MaxDistance;
    }

    /// <summary>Empreinte visuelle d'une image PNG (null : format non pris en charge ou image illisible).</summary>
    public static ulong? Hash(byte[] image) => Compute(image)?.Hash;

    private readonly record struct Visual(ulong Hash, double Ratio);

    private static Visual? Compute(byte[] image)
    {
        try
        {
            return DecodePng(image) is { } gray ? new Visual(DifferenceHash(gray), gray.Width / (double)gray.Height) : null;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or ArgumentException or OverflowException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>Image en niveaux de gris (0..255), transparence posée sur fond blanc.</summary>
    internal sealed record Gray(int Width, int Height, byte[] Pixels);

    private static ulong DifferenceHash(Gray gray)
    {
        // Réduction 9 × 8 par moyenne de zones, puis comparaison de chaque point avec son voisin de droite.
        double[,] cells = new double[8, 9];
        for (int cy = 0; cy < 8; cy++)
        {
            int y0 = cy * gray.Height / 8;
            int y1 = Math.Max(y0 + 1, (cy + 1) * gray.Height / 8);
            for (int cx = 0; cx < 9; cx++)
            {
                int x0 = cx * gray.Width / 9;
                int x1 = Math.Max(x0 + 1, (cx + 1) * gray.Width / 9);
                long sum = 0;
                int count = 0;
                for (int y = y0; y < y1 && y < gray.Height; y++)
                {
                    for (int x = x0; x < x1 && x < gray.Width; x++)
                    {
                        sum += gray.Pixels[(y * gray.Width) + x];
                        count++;
                    }
                }

                cells[cy, cx] = count == 0 ? 255 : sum / (double)count;
            }
        }

        ulong hash = 0;
        int bit = 0;
        for (int cy = 0; cy < 8; cy++)
        {
            for (int cx = 0; cx < 8; cx++)
            {
                if (cells[cy, cx] > cells[cy, cx + 1])
                {
                    hash |= 1UL << bit;
                }

                bit++;
            }
        }

        return hash;
    }

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Décodeur PNG (profondeur 1 à 16 bits, couleurs indexées, gris, RVB, avec ou sans transparence, non entrelacé).</summary>
    internal static Gray? DecodePng(byte[] data)
    {
        if (data.Length < 33 || !data.AsSpan(0, 8).SequenceEqual(PngSignature))
        {
            return null;
        }

        int width = 0, height = 0, depth = 0, colorType = 0, interlace = 0;
        byte[]? palette = null;
        byte[]? paletteAlpha = null;
        using var idat = new MemoryStream();
        int position = 8;
        while (position + 12 <= data.Length)
        {
            int length = (data[position] << 24) | (data[position + 1] << 16) | (data[position + 2] << 8) | data[position + 3];
            if (length < 0 || position + 12 + length > data.Length)
            {
                return null;
            }

            string type = System.Text.Encoding.ASCII.GetString(data, position + 4, 4);
            int body = position + 8;
            switch (type)
            {
                case "IHDR":
                    width = (data[body] << 24) | (data[body + 1] << 16) | (data[body + 2] << 8) | data[body + 3];
                    height = (data[body + 4] << 24) | (data[body + 5] << 16) | (data[body + 6] << 8) | data[body + 7];
                    depth = data[body + 8];
                    colorType = data[body + 9];
                    interlace = data[body + 12];
                    break;
                case "PLTE":
                    palette = data.AsSpan(body, length).ToArray();
                    break;
                case "tRNS":
                    paletteAlpha = data.AsSpan(body, length).ToArray();
                    break;
                case "IDAT":
                    idat.Write(data, body, length);
                    break;
                case "IEND":
                    position = data.Length;
                    continue;
            }

            position = body + length + 4;
        }

        if (width <= 0 || height <= 0 || (long)width * height > MaxPixels || interlace != 0 || depth is not (1 or 2 or 4 or 8 or 16))
        {
            return null;
        }

        int channels = colorType switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4, _ => 0 };
        if (channels == 0 || (colorType == 3 && palette is null))
        {
            return null;
        }

        int bitsPerPixel = channels * depth;
        int stride = ((width * bitsPerPixel) + 7) / 8;
        int bytesPerPixel = Math.Max(1, bitsPerPixel / 8);
        byte[] raw;
        idat.Position = 0;
        using (var inflater = new ZLibStream(idat, CompressionMode.Decompress))
        using (var output = new MemoryStream())
        {
            inflater.CopyTo(output);
            raw = output.ToArray();
        }

        if (raw.Length < (long)(stride + 1) * height)
        {
            return null;
        }

        byte[] previous = new byte[stride];
        byte[] line = new byte[stride];
        byte[] pixels = new byte[width * height];
        for (int y = 0; y < height; y++)
        {
            int offset = y * (stride + 1);
            byte filter = raw[offset];
            Array.Copy(raw, offset + 1, line, 0, stride);
            Unfilter(filter, line, previous, bytesPerPixel);
            for (int x = 0; x < width; x++)
            {
                pixels[(y * width) + x] = GrayAt(line, x, depth, colorType, palette, paletteAlpha);
            }

            (previous, line) = (line, previous);
        }

        return new Gray(width, height, pixels);
    }

    private static void Unfilter(byte filter, byte[] line, byte[] previous, int bpp)
    {
        for (int i = 0; i < line.Length; i++)
        {
            int left = i >= bpp ? line[i - bpp] : 0;
            int up = previous[i];
            int upLeft = i >= bpp ? previous[i - bpp] : 0;
            line[i] = filter switch
            {
                0 => line[i],
                1 => (byte)(line[i] + left),
                2 => (byte)(line[i] + up),
                3 => (byte)(line[i] + ((left + up) / 2)),
                4 => (byte)(line[i] + Paeth(left, up, upLeft)),
                _ => throw new InvalidDataException("filtre PNG inconnu"),
            };
        }
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a);
        int pb = Math.Abs(p - b);
        int pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    private static int Sample(byte[] line, int index, int depth)
    {
        if (depth == 8)
        {
            return line[index];
        }

        if (depth == 16)
        {
            return line[index * 2];
        }

        int perByte = 8 / depth;
        int value = line[index / perByte] >> (8 - (((index % perByte) + 1) * depth)) & ((1 << depth) - 1);
        return value;
    }

    private static byte GrayAt(byte[] line, int x, int depth, int colorType, byte[]? palette, byte[]? paletteAlpha)
    {
        int r, g, b, a = 255;
        int max = depth == 16 ? 255 : (1 << Math.Min(depth, 8)) - 1;
        switch (colorType)
        {
            case 0:
                r = g = b = Sample(line, x, depth) * 255 / max;
                break;
            case 2:
                r = Sample(line, x * 3, depth);
                g = Sample(line, (x * 3) + 1, depth);
                b = Sample(line, (x * 3) + 2, depth);
                break;
            case 3:
                int index = Sample(line, x, depth);
                if (palette is null || (index * 3) + 2 >= palette.Length)
                {
                    return 255;
                }

                r = palette[index * 3];
                g = palette[(index * 3) + 1];
                b = palette[(index * 3) + 2];
                a = paletteAlpha is not null && index < paletteAlpha.Length ? paletteAlpha[index] : 255;
                break;
            case 4:
                r = g = b = Sample(line, x * 2, depth);
                a = Sample(line, (x * 2) + 1, depth);
                break;
            default:
                r = Sample(line, x * 4, depth);
                g = Sample(line, (x * 4) + 1, depth);
                b = Sample(line, (x * 4) + 2, depth);
                a = Sample(line, (x * 4) + 3, depth);
                break;
        }

        // Luminance posée sur fond blanc (une signature s'affiche sur fond blanc).
        double luminance = (0.299 * r) + (0.587 * g) + (0.114 * b);
        return (byte)Math.Clamp(Math.Round(((luminance * a) + (255.0 * (255 - a))) / 255.0), 0, 255);
    }
}
