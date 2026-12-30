using System.Buffers.Binary;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

/// <summary>
/// Takes the pictures out of the main mod of Hallownest Vocalized
/// (https://github.com/Hallownest-Vocalized/Hallownest-Vocalized, MIT). They are
/// PNG files among the resources of its assembly. The assembly comes from outside:
/// its table of resources is read as data, and nothing in it is loaded or run.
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

    /// <summary>
    /// Writes them as picture-&lt;name&gt;.png and says how many there were. A file without any, or
    /// one that cannot be read as an assembly, gives none: the recordings do not depend on them.
    /// </summary>
    internal static int Write(Stream source, string outputFolder)
    {
        int written = 0;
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
                // Anything else lies in another file.
                if (!resource.Implementation.IsNil) continue;
                if (PlainName(metadata.GetString(resource.Name)) is not { } name) continue;
                if (Read(source, start + resource.Offset, end) is not { } picture) continue;
                if (++written > Most) throw new InvalidDataException("too many pictures");
                Directory.CreateDirectory(outputFolder);
                File.WriteAllBytes(Path.Combine(outputFolder, "picture-" + name + Ending), picture);
            }
        }
        catch (Exception e) when (e is BadImageFormatException or InvalidDataException or EndOfStreamException
            or OverflowException or ArgumentException or InvalidOperationException)
        {
            Console.Error.WriteLine("  ! pictures: " + e.Message);
            return Math.Min(written, Most);
        }
        return written;
    }

    /// <summary>The name without the mod's prefix, or null when it could be more than the name of a file.</summary>
    internal static string? PlainName(string resource)
    {
        if (!resource.StartsWith(Prefix, StringComparison.Ordinal) || !resource.EndsWith(Ending, StringComparison.Ordinal)) return null;
        if (resource.Length <= Prefix.Length + Ending.Length) return null;
        string name = resource[Prefix.Length..^Ending.Length];
        return name.Length <= LongestName && name.All(letter => char.IsAsciiLetterOrDigit(letter) || letter == '_') ? name : null;
    }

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

    private static bool IsPicture(byte[] file)
    {
        if (!file.AsSpan(0, Signature.Length).SequenceEqual(Signature) || !file.AsSpan(12, 4).SequenceEqual("IHDR"u8)) return false;
        uint width = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(16)), height = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(20));
        return width is > 0 and <= LongestSide && height is > 0 and <= LongestSide;
    }
}
