using System.Buffers.Binary;
using System.Text;
using AssetsTools.NET.Extra.Decompressors.LZ4;

/// <summary>
/// Turns the recordings the player supplied into a bundle Android can read a
/// line at a time.
///
/// Hallownest Vocalized (https://github.com/Hallownest-Vocalized) ships its
/// recordings as one Unity asset bundle inside a .NET assembly, built for
/// Windows and packed as a single LZMA block. Such a block can only be used
/// after unpacking all of it into memory, 320 MB on every start. This finds the
/// bundle, unpacks it to storage as a stream, and stamps it for Android. The
/// sound data is not touched, and nothing in the assembly is ever loaded or run.
/// </summary>
internal static class VoiceBundle
{
    private const int MinimumFormat = 6;
    private const int MaximumFormat = 8;
    // Unity's own LZ4 blocks are 128 KB. What has to be held in memory is limited to this.
    private const int MaximumInMemory = 16 * 1024 * 1024;
    private const int MaximumDictionary = 64 * 1024 * 1024;
    private const int CompressionMask = 0x3F;
    private const int BlockInfoAtEnd = 0x80;
    private const int BlockInfoPadding = 0x200;
    private const int SerializedNode = 4;
    private const int CopyBuffer = 1 << 20;

    // Exit codes the launcher turns into its own messages.
    internal const int NoBundle = 3;
    internal const int Damaged = 4;
    internal const int TooLarge = 5;

    // What tells the recordings from any other collection of sounds: thousands of them,
    // named after the game's dialogue. Another version of the mod may miss some of these pages.
    internal const int FewestRecordings = 100;
    internal static readonly string[] KnownPages =
    [
        "ELDERBUG_INTRO_MAIN_0", "CORNIFER_MEET_0", "ISELDA_MEET_2", "QUIRREL_MEET_TEMPLE_B_0",
        "HORNET_FOUNTAIN_1_0", "ZOTE_TOWN_2_1", "SLY_GRIMM_1", "MANTIS_1_0_2",
    ];
    // The credits scene of the main mod. Its video is only told from others by coming with this scene.
    internal const string CreditsScene = "BuildPlayer-HKV_Credits";
    private const int LongestName = 256;
    private const int AudioClip = 83;
    private const int VideoClip = 329;
    private const int MonoBehaviour = 114;

    private static readonly byte[] Signature = Encoding.ASCII.GetBytes("UnityFS\0");

    internal sealed record Found(long Offset, long Size);
    private sealed class Contents
    {
        internal readonly List<string> Names = [];
        internal readonly List<string> Sounds = [];
        internal bool Video;
    }
    private sealed record Block(uint Unpacked, uint Packed, int Compression);
    private sealed record Node(long Offset, long Size, uint Flags, string Name);
    private sealed record Layout(int Format, string PlayerVersion, string Engine,
        long DataStart, List<Block> Blocks, List<Node> Nodes)
    {
        internal long Unpacked => Blocks.Sum(block => (long)block.Unpacked);
    }

    /// <summary>
    /// convert-voices &lt;file&gt; &lt;output folder&gt; [most bytes to write]: the mod's recordings
    /// become recordings-N, a smaller set of voice lines lines-N, the main mod's credits
    /// credits-N, a bundle with a video video-N, any other bundle-N. The main mod's pictures
    /// become picture-&lt;name&gt;.png.
    /// </summary>
    internal static int Run(string input, string outputFolder, long room = long.MaxValue)
    {
        try
        {
            using var source = File.OpenRead(input);
            var found = Find(source);
            if (found.Count == 0)
            {
                Console.Error.WriteLine("  ✗ no Unity bundle in this file");
                return NoBundle;
            }
            long bundles = found.Sum(bundle => ReadLayout(source, bundle).Unpacked);
            long picturesSize = VoicePictures.Size(source);
            if (bundles > room || picturesSize > room - bundles)
            {
                Console.Error.WriteLine("  ✗ not enough space for the unpacked file");
                return TooLarge;
            }
            Directory.CreateDirectory(outputFolder);
            for (int i = 0; i < found.Count; i++)
            {
                var part = Path.Combine(outputFolder, i + ".part");
                try
                {
                    var contents = Convert(source, found[i], part);
                    var output = Path.Combine(outputFolder, Kind(contents) + "-" + i);
                    File.Move(part, output, overwrite: true);
                    Console.Error.WriteLine($"  ✓ {Path.GetFileName(output)}: {new FileInfo(output).Length} bytes, {contents.Sounds.Count} sounds, {string.Join(", ", contents.Names)}");
                }
                finally
                {
                    if (File.Exists(part)) File.Delete(part);
                }
            }
            int pictures = VoicePictures.Write(source, outputFolder);
            if (pictures > 0) Console.Error.WriteLine($"  ✓ {pictures} pictures");
            return 0;
        }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException or OverflowException)
        {
            Console.Error.WriteLine("  ✗ damaged bundle: " + e.Message);
            return Damaged;
        }
    }

    private static string Kind(Contents contents) =>
        AreRecordings(contents.Sounds) ? "recordings"
        : contents.Names.Contains(CreditsScene) ? "credits"
        : contents.Video ? "video"
        : AreLines(contents.Sounds) ? "lines"
        : "bundle";

    // Extra recordings can be a handful of lines, or lines the mod itself does not have, so there
    // is no list to compare with. What they share is the form of a name: KEY_PART_page number.
    private static bool AreLines(List<string> sounds) =>
        sounds.Count > 0 && sounds.Count(IsLine) * 2 >= sounds.Count;

    private static bool IsLine(string name)
    {
        int key = name.IndexOf('_'), page = name.LastIndexOf('_');
        return key > 0 && key < page && page + 1 < name.Length && name.Skip(page + 1).All(char.IsAsciiDigit);
    }

    private static bool AreRecordings(List<string> sounds)
    {
        var names = sounds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return names.Count >= FewestRecordings && KnownPages.Count(names.Contains) * 2 >= KnownPages.Length;
    }

    /// <summary>Complete bundles anywhere in the file, in order, without overlaps.</summary>
    internal static List<Found> Find(Stream source)
    {
        var found = new List<Found>();
        var buffer = new byte[CopyBuffer];
        long position = 0;
        while (position + Signature.Length <= source.Length)
        {
            source.Position = position;
            int read = source.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            int at = buffer.AsSpan(0, read).IndexOf(Signature);
            if (at < 0)
            {
                if (position + read >= source.Length) break;
                position += read - (Signature.Length - 1);
                continue;
            }
            long start = position + at;
            long size = DeclaredSize(source, start);
            if (size > 0)
            {
                found.Add(new Found(start, size));
                position = start + size;
            }
            else position = start + 1;
        }
        return found;
    }

    // The signature also occurs as plain text in assemblies that load bundles,
    // so only a header that makes sense counts. One that claims more than the
    // file holds is a cut-off download, not text.
    private static long DeclaredSize(Stream source, long start)
    {
        try
        {
            source.Position = start + Signature.Length;
            using var reader = new BinaryReader(source, Encoding.ASCII, leaveOpen: true);
            uint format = BigUInt32(reader);
            if (format is < MinimumFormat or > MaximumFormat) return 0;
            ReadName(reader, 32);
            ReadName(reader, 32);
            long size = BigInt64(reader);
            if (size <= source.Position - start) return 0;
            if (size > source.Length - start) throw new InvalidDataException("the file ends before its bundle does");
            return size;
        }
        catch (EndOfStreamException) { return 0; }
    }

    private static Contents Convert(Stream source, Found bundle, string output)
    {
        var layout = ReadLayout(source, bundle);
        long total = layout.Unpacked;
        foreach (var node in layout.Nodes)
            if (node.Offset < 0 || node.Size < 0 || node.Offset > total - node.Size)
                throw new InvalidDataException("entry outside the data: " + node.Name);
        if (total > uint.MaxValue) throw new InvalidDataException("too large for one block");

        using var target = new FileStream(output, FileMode.Create, FileAccess.ReadWrite, FileShare.None, CopyBuffer);
        long dataStart = WriteHeader(target, layout, total);
        source.Position = layout.DataStart;
        long end = bundle.Offset + bundle.Size;
        foreach (var block in layout.Blocks)
        {
            long packedStart = source.Position;
            if (block.Packed > end - packedStart) throw new InvalidDataException("block outside the bundle");
            long before = target.Position;
            Unpack(source, target, block);
            if (target.Position - before != block.Unpacked) throw new InvalidDataException("a block unpacked to the wrong size");
            source.Position = packedStart + block.Packed;
        }
        var contents = new Contents();
        contents.Names.AddRange(layout.Nodes.Select(node => node.Name));
        foreach (var node in layout.Nodes.Where(node => (node.Flags & SerializedNode) != 0))
            StampAndroid(target, dataStart + node.Offset, node.Size, contents);
        target.Flush();
        return contents;
    }

    private static Layout ReadLayout(Stream source, Found bundle)
    {
        source.Position = bundle.Offset + Signature.Length;
        using var reader = new BinaryReader(source, Encoding.UTF8, leaveOpen: true);
        int format = checked((int)BigUInt32(reader));
        string player = ReadName(reader, 32);
        string engine = ReadName(reader, 32);
        BigInt64(reader);
        uint packed = BigUInt32(reader);
        uint unpacked = BigUInt32(reader);
        uint flags = BigUInt32(reader);
        if (packed > MaximumInMemory || unpacked > MaximumInMemory) throw new InvalidDataException("block list too large");
        if (format >= 7) source.Position = bundle.Offset + Align16(source.Position - bundle.Offset);
        long dataStart = source.Position;
        if ((flags & BlockInfoAtEnd) != 0) source.Position = bundle.Offset + bundle.Size - packed;
        else dataStart += packed;
        if ((flags & BlockInfoPadding) != 0) dataStart = bundle.Offset + Align16(dataStart - bundle.Offset);

        using var info = new MemoryStream();
        Unpack(source, info, new Block(unpacked, packed, (int)(flags & CompressionMask)));
        if (info.Length != unpacked) throw new InvalidDataException("block list unpacked to the wrong size");
        info.Position = 16; // hash of the data, which Unity itself does not check
        using var list = new BinaryReader(info, Encoding.UTF8);
        var blocks = new List<Block>();
        uint blockCount = BigUInt32(list);
        if (blockCount > unpacked / 10) throw new InvalidDataException("block count");
        for (uint i = 0; i < blockCount; i++)
            blocks.Add(new Block(BigUInt32(list), BigUInt32(list), BinaryPrimitives.ReverseEndianness(list.ReadUInt16()) & CompressionMask));
        var nodes = new List<Node>();
        uint nodeCount = BigUInt32(list);
        if (nodeCount > unpacked / 20) throw new InvalidDataException("entry count");
        for (uint i = 0; i < nodeCount; i++)
            nodes.Add(new Node(BigInt64(list), BigInt64(list), BigUInt32(list), ReadName(list, 1024)));
        return new Layout(format, player, engine, dataStart, blocks, nodes);
    }

    private static long WriteHeader(Stream target, Layout layout, long total)
    {
        using var info = new MemoryStream();
        using (var writer = new BinaryWriter(info, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(new byte[16]);
            Big(writer, 1u);
            Big(writer, (uint)total);
            Big(writer, (uint)total);
            writer.Write((ushort)0);
            Big(writer, (uint)layout.Nodes.Count);
            foreach (var node in layout.Nodes)
            {
                Big(writer, node.Offset);
                Big(writer, node.Size);
                Big(writer, node.Flags);
                writer.Write(Encoding.UTF8.GetBytes(node.Name + "\0"));
            }
        }
        using var header = new BinaryWriter(target, Encoding.UTF8, leaveOpen: true);
        header.Write(Signature);
        Big(header, (uint)layout.Format);
        header.Write(Encoding.UTF8.GetBytes(layout.PlayerVersion + "\0" + layout.Engine + "\0"));
        header.Flush();
        long infoStart = target.Position + 8 + 4 + 4 + 4;
        if (layout.Format >= 7) infoStart = Align16(infoStart);
        Big(header, infoStart + info.Length + total);
        Big(header, (uint)info.Length);
        Big(header, (uint)info.Length);
        Big(header, 0x40u); // block list and directory together, not packed
        header.Flush();
        while (target.Position < infoStart) target.WriteByte(0);
        info.Position = 0;
        info.CopyTo(target);
        return target.Position;
    }

    private static void Unpack(Stream source, Stream target, Block block)
    {
        switch (block.Compression)
        {
            case 0:
                if (block.Packed != block.Unpacked) throw new InvalidDataException("block sizes differ");
                Copy(source, target, block.Unpacked);
                break;
            case 1:
                UnpackLzma(source, target, block);
                break;
            case 2:
            case 3:
                if (block.Packed > MaximumInMemory || block.Unpacked > MaximumInMemory) throw new InvalidDataException("LZ4 block too large");
                var packed = new byte[block.Packed];
                source.ReadExactly(packed);
                var unpacked = new byte[block.Unpacked];
                try
                {
                    using var decoder = new Lz4DecoderStream(new MemoryStream(packed));
                    decoder.ReadExactly(unpacked);
                }
                catch (Exception e) when (e is not InvalidDataException)
                {
                    throw new InvalidDataException("LZ4: " + e.GetType().Name, e);
                }
                target.Write(unpacked);
                break;
            default:
                throw new InvalidDataException("unknown packing " + block.Compression);
        }
    }

    // Five bytes of LZMA properties, then the raw stream: no size in between.
    private static void UnpackLzma(Stream source, Stream target, Block block)
    {
        var properties = new byte[5];
        if (block.Packed < properties.Length) throw new InvalidDataException("LZMA block too small");
        source.ReadExactly(properties);
        if (BinaryPrimitives.ReadUInt32LittleEndian(properties.AsSpan(1)) > MaximumDictionary)
            throw new InvalidDataException("LZMA dictionary too large");
        var decoder = new SevenZip.Compression.LZMA.Decoder();
        try
        {
            decoder.SetDecoderProperties(properties);
            decoder.Code(source, target, block.Packed - 5, block.Unpacked, null);
        }
        catch (Exception e) when (e is not (IOException or InvalidDataException))
        {
            // The decoder has exception types of its own for bad data.
            throw new InvalidDataException("LZMA: " + e.GetType().Name, e);
        }
    }

    private static void Copy(Stream source, Stream target, long count)
    {
        var buffer = new byte[CopyBuffer];
        long done = 0;
        while (done < count)
        {
            int read = source.Read(buffer, 0, (int)Math.Min(buffer.Length, count - done));
            if (read <= 0) throw new EndOfStreamException("the file ends inside a block");
            target.Write(buffer, 0, read);
            done += read;
        }
    }

    /// <summary>
    /// Changes the one field that says which platform the file was built for.
    /// It follows the engine version text in the metadata, which starts right
    /// after the header, so nothing has to be written again around it.
    /// Adds the sounds in the file that have a length, and whether it holds a video.
    /// </summary>
    private static void StampAndroid(Stream target, long start, long size, Contents contents)
    {
        const int largeFiles = 22;
        if (size < 48) throw new InvalidDataException("serialized file too small");
        using var reader = new BinaryReader(target, Encoding.UTF8, leaveOpen: true);
        target.Position = start + 8;
        uint format = BigUInt32(reader);
        if (format is < 9 or > 99) throw new InvalidDataException("serialized file format " + format);
        target.Position = start + 16;
        bool bigEndian = reader.ReadByte() != 0;
        target.Position = start + (format >= largeFiles ? 48 : 20);
        ReadName(reader, 64);
        long field = target.Position;
        if (field + 4 > start + size) throw new InvalidDataException("serialized file metadata");
        var platform = new byte[4];
        if (bigEndian) BinaryPrimitives.WriteInt32BigEndian(platform, SerializedFileTransformer.AndroidBuildTarget);
        else BinaryPrimitives.WriteInt32LittleEndian(platform, SerializedFileTransformer.AndroidBuildTarget);
        target.Position = field;
        target.Write(platform);
        ReadObjects(target, start, size, (int)format, bigEndian, contents);
    }

    // The metadata after the platform: the types with their layouts, then the list of objects.
    private static void ReadObjects(Stream file, long start, long size, int format, bool bigEndian, Contents contents)
    {
        const int unity2017 = 17;
        if (format < unity2017) return;
        using var reader = new BinaryReader(file, Encoding.UTF8, leaveOpen: true);
        int Number(int each)
        {
            int count = Raw();
            if (count < 0 || (long)count * each > start + size - file.Position) throw new InvalidDataException("serialized file metadata");
            return count;
        }
        int Raw() => bigEndian ? BinaryPrimitives.ReverseEndianness(reader.ReadInt32()) : reader.ReadInt32();
        long Raw64() => bigEndian ? BinaryPrimitives.ReverseEndianness(reader.ReadInt64()) : reader.ReadInt64();
        void Skip(long count)
        {
            if (count > start + size - file.Position) throw new InvalidDataException("serialized file metadata");
            file.Position += count;
        }

        bool layouts = reader.ReadByte() != 0;
        var types = new int[Number(23)];
        for (int i = 0; i < types.Length; i++)
        {
            types[i] = Raw();
            Skip(1 + 2 + (types[i] == MonoBehaviour ? 16 : 0) + 16);
            if (!layouts) continue;
            int fields = Number(24), names = Number(1);
            Skip((long)fields * (format >= 19 ? 32 : 24) + names);
            if (format >= 21) Skip((long)Number(4) * 4);
        }
        int entry = format >= 22 ? 24 : 20;
        var places = new List<(long Offset, long Size)>();
        for (int left = Number(entry); left > 0; left--)
        {
            Skip((4 - (file.Position - start) % 4) % 4 + 8);
            long offset = format >= 22 ? Raw64() : (uint)Raw();
            long length = (uint)Raw();
            int type = Raw();
            if (type < 0 || type >= types.Length) throw new InvalidDataException("object of an unknown type");
            if (types[type] == AudioClip) places.Add((offset, length));
            if (types[type] == VideoClip) contents.Video = true;
        }

        file.Position = start + (format >= 22 ? 32 : 12);
        long data = format >= 22 ? BigInt64(reader) : BigUInt32(reader);
        if (data < 0 || data > size) throw new InvalidDataException("serialized file metadata");
        foreach (var (offset, length) in places.Order())
        {
            if (offset < 0 || offset > size - data - length) throw new InvalidDataException("sound outside its file");
            if (Sound(start + data + offset, length) is { } name) contents.Sounds.Add(name);
        }
        return;

        // Name, how it is loaded, channels, frequency, bits, then the length in seconds.
        string? Sound(long at, long length)
        {
            const int fields = 5 * 4;
            if (length < 4 + fields) return null;
            file.Position = at;
            int letters = Raw();
            if (letters is <= 0 or > LongestName || 4 + letters + 3 + fields > length) return null;
            string name = Encoding.UTF8.GetString(reader.ReadBytes(letters));
            file.Position = at + 4 + (letters + 3) / 4 * 4 + fields - 4;
            return BitConverter.Int32BitsToSingle(Raw()) > 0 ? name : null;
        }
    }

    private static long Align16(long value) => (value + 15) & ~15L;

    private static string ReadName(BinaryReader reader, int limit)
    {
        var bytes = new List<byte>();
        for (byte b; (b = reader.ReadByte()) != 0;)
        {
            if (bytes.Count == limit) throw new InvalidDataException("text too long");
            bytes.Add(b);
        }
        return Encoding.UTF8.GetString(bytes.ToArray());
    }

    private static uint BigUInt32(BinaryReader reader) => BinaryPrimitives.ReverseEndianness(reader.ReadUInt32());
    private static long BigInt64(BinaryReader reader) => BinaryPrimitives.ReverseEndianness(reader.ReadInt64());
    private static void Big(BinaryWriter writer, uint value) => writer.Write(BinaryPrimitives.ReverseEndianness(value));
    private static void Big(BinaryWriter writer, long value) => writer.Write(BinaryPrimitives.ReverseEndianness(value));
}
