using System.Buffers.Binary;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

/// <summary>
/// Takes the pictures out of the main mod of Hallownest Vocalized
/// (https://github.com/Hallownest-Vocalized/Hallownest-Vocalized, MIT). They are
/// among the resources of its assembly, all named .png, although some are JPEG files;
/// the game reads both by their content. The assembly comes from outside: its table of
/// resources is read as data, and nothing in it is loaded or run.
/// </summary>
internal static class VoicePictures
{
    internal const string Prefix = "HKVocals.Resources.";
    private const string Ending = ".png";
    internal const int Most = 32;
    internal const int LargestFile = 4 * 1024 * 1024;
    // Unpacked, a picture takes four bytes of memory for every pixel.
    internal const int LongestSide = 4096;
    private const int LongestName = 64;
    private static readonly byte[] Signature = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];
    // Up to here a PNG file says how large the picture is.
    private const int Head = 24;

    /// <summary>Total bytes of the valid pictures that <see cref="Write"/> would emit.</summary>
    internal static long Size(Stream source)
    {
        long total = 0;
        ForEach(source, TextWriter.Null, (_, picture) => total += picture.Length);
        return total;
    }

    /// <summary>
    /// Writes them as picture-&lt;name&gt;.png and says how many there were. A file without any, or
    /// one that cannot be read as an assembly, gives none: the recordings do not depend on them.
    /// What is named like a picture of the mod and left out is said, on stderr by default.
    /// </summary>
    internal static int Write(Stream source, string outputFolder, TextWriter? report = null) =>
        ForEach(source, report ?? Console.Error, (name, picture) =>
        {
            Directory.CreateDirectory(outputFolder);
            File.WriteAllBytes(Path.Combine(outputFolder, "picture-" + name + Ending), picture);
        });

    private static int ForEach(Stream source, TextWriter report, Action<string, byte[]> take)
    {
        int count = 0;
        try
        {
            source.Position = 0;
            if (source.ReadByte() != 'M' || source.ReadByte() != 'Z') return 0;
            source.Position = 0;
            using var assembly = new PEReader(source, PEStreamOptions.LeaveOpen | PEStreamOptions.PrefetchMetadata);
            if (assembly.PEHeaders.CorHeader is not { } header || !assembly.HasMetadata) return 0;
            if (!assembly.PEHeaders.TryGetDirectoryOffset(header.ResourcesDirectory, out int start)) return 0;
            long end = Math.Min(source.Length, start + (long)header.ResourcesDirectory.Size);
            var metadata = assembly.GetMetadataReader();
            foreach (var handle in metadata.ManifestResources)
            {
                var resource = metadata.GetManifestResource(handle);
                string full = metadata.GetString(resource.Name);
                if (!full.StartsWith(Prefix, StringComparison.Ordinal) || !full.EndsWith(Ending, StringComparison.Ordinal)) continue;
                // With an implementation it lies in another file.
                if (!resource.Implementation.IsNil || PlainName(full) is not { } name ||
                    Read(source, start + resource.Offset, end) is not { } picture)
                {
                    report.WriteLine("  ! picture left out: " + Printable(full));
                    continue;
                }
                if (++count > Most) throw new InvalidDataException("too many, left out from " + Printable(full) + " on");
                take(name, picture);
            }
        }
        catch (Exception e) when (e is BadImageFormatException or InvalidDataException or EndOfStreamException
            or OverflowException or ArgumentException or InvalidOperationException)
        {
            report.WriteLine("  ! pictures: " + e.Message);
            return Math.Min(count, Most);
        }
        return count;
    }

    /// <summary>The name without the mod's prefix, or null when it could be more than the name of a file.</summary>
    internal static string? PlainName(string resource)
    {
        if (!resource.StartsWith(Prefix, StringComparison.Ordinal) || !resource.EndsWith(Ending, StringComparison.Ordinal)) return null;
        if (resource.Length <= Prefix.Length + Ending.Length) return null;
        string name = resource[Prefix.Length..^Ending.Length];
        return name.Length <= LongestName && name.All(letter => char.IsAsciiLetterOrDigit(letter) || letter == '_') ? name : null;
    }

    // The name comes from outside too: one line, and not a long one.
    private static string Printable(string name) =>
        string.Concat(name.Take(Prefix.Length + LongestName).Select(letter => letter is >= ' ' and <= '~' ? letter : '?'));

    // Four bytes of length, then the file itself. The length is checked before anything is set aside for it.
    private static byte[]? Read(Stream source, long at, long end)
    {
        if (at < 0 || at > end - 4) return null;
        source.Position = at;
        var number = new byte[4];
        source.ReadExactly(number);
        int length = BinaryPrimitives.ReadInt32LittleEndian(number);
        if (length < Head || length > LargestFile || length > end - at - 4) return null;
        var picture = new byte[length];
        source.ReadExactly(picture);
        return IsPicture(picture) ? picture : null;
    }

    private static bool IsPicture(byte[] file) => IsPng(file) || IsJpeg(file);

    private static bool IsPng(byte[] file)
    {
        if (!file.AsSpan(0, Signature.Length).SequenceEqual(Signature) || !file.AsSpan(12, 4).SequenceEqual("IHDR"u8)) return false;
        uint width = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(16)), height = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(20));
        return width is > 0 and <= LongestSide && height is > 0 and <= LongestSide;
    }

    // Goes from segment to segment up to the one that says how large the picture is. Exif comes before it and
    // can hold a small picture of its own, so its content is stepped over and never searched.
    private static bool IsJpeg(byte[] file)
    {
        if (file[0] != 0xFF || file[1] != 0xD8) return false;
        int at = 2;
        while (at < file.Length && file[at] == 0xFF)
        {
            // A marker may have more than one FF in front of it.
            while (at < file.Length && file[at] == 0xFF) at++;
            // Its number, and two bytes of length that count themselves.
            if (at > file.Length - 3) return false;
            byte marker = file[at++];
            // Without a length, or the start of the data: no size came before it.
            if (marker is 0x00 or 0x01 or (>= 0xD0 and <= 0xDA)) return false;
            int length = BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(at));
            if (length < 2 || length > file.Length - at) return false;
            // SOF0 to SOF2, baseline to progressive. The other kinds are hardly ever used.
            if (marker is >= 0xC0 and <= 0xC2)
            {
                if (length < 8) return false;
                int height = BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(at + 3)), width = BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(at + 5));
                return width is > 0 and <= LongestSide && height is > 0 and <= LongestSide;
            }
            at += length;
        }
        return false;
    }
}
