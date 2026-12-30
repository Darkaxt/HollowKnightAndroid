using System.Buffers.Binary;
using System.Text;
using Mono.Cecil;
using Xunit;

namespace BundleSurgery.Tests;

/// <summary>The recordings arrive as a bundle somewhere inside a file the player chose.</summary>
public sealed class VoiceBundleTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("voices").FullName;
    private static readonly byte[] Sound = Noise(300_000);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void Bundle_inside_another_file_is_unpacked_and_stamped_for_android(int packing)
    {
        // The signature as text, as in an assembly that loads bundles, must not confuse the search.
        byte[] before = [.. Encoding.ASCII.GetBytes("MZ UnityFS\0 is only text here"), .. new byte[5000]];
        var input = Write([.. before, .. Bundle(packing), .. new byte[77]]);

        Assert.Equal(0, VoiceBundle.Run(input, _folder));

        var output = File.ReadAllBytes(Path.Combine(_folder, "bundle-0"));
        using var stream = new MemoryStream(output);
        var again = Assert.Single(VoiceBundle.Find(stream));
        Assert.Equal((0L, (long)output.Length), (again.Offset, again.Size));
        Assert.Equal(Sound, output[^Sound.Length..]);
        var file = SerializedFile();
        var stamped = output[^(Sound.Length + file.Length)..^Sound.Length];
        Assert.Equal(13, BinaryPrimitives.ReadInt32LittleEndian(stamped.AsSpan(59)));
        BinaryPrimitives.WriteInt32LittleEndian(stamped.AsSpan(59), 5);
        Assert.Equal(file, stamped);
        Assert.Empty(Directory.GetFiles(_folder, "*.part"));
    }

    [Fact]
    public void Converting_a_converted_bundle_changes_nothing()
    {
        Assert.Equal(0, VoiceBundle.Run(Write(Bundle(1)), _folder));
        var first = File.ReadAllBytes(Path.Combine(_folder, "bundle-0"));
        var second = Path.Combine(_folder, "again");
        Assert.Equal(0, VoiceBundle.Run(Path.Combine(_folder, "bundle-0"), second));
        Assert.Equal(first, File.ReadAllBytes(Path.Combine(second, "bundle-0")));
    }

    [Fact]
    public void File_without_a_bundle_has_its_own_result() =>
        Assert.Equal(VoiceBundle.NoBundle, VoiceBundle.Run(Write(new byte[2_500_000]), _folder));

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void Cut_or_corrupted_file_is_refused_and_keeps_the_earlier_recordings(int packing)
    {
        var kept = Path.Combine(_folder, "bundle-0");
        File.WriteAllText(kept, "earlier");
        var bundle = Bundle(packing);
        Assert.Equal(VoiceBundle.Damaged, VoiceBundle.Run(Write(bundle[..^1000]), _folder));
        var corrupted = (byte[])bundle.Clone();
        for (int i = 64; i < 100; i++) corrupted[i] = 0xFF;
        Assert.Equal(VoiceBundle.Damaged, VoiceBundle.Run(Write(corrupted), _folder));
        Assert.Equal("earlier", File.ReadAllText(kept));
        Assert.Empty(Directory.GetFiles(_folder, "*.part"));
    }

    [Theory]
    [InlineData(4, 96, 1f, "recordings-0")]
    [InlineData(1, 0, 1f, "lines-0")] // one line, recorded again
    [InlineData(4, 4, 1f, "lines-0")] // half of them are lines of dialogue
    [InlineData(4, 5, 1f, "bundle-0")]
    [InlineData(3, 500, 1f, "bundle-0")] // some other collection of sounds
    [InlineData(8, 500, 0f, "bundle-0")] // the right names without any sound
    public void Only_the_games_dialogue_counts_as_recordings(int known, int others, float seconds, string expected)
    {
        string[] names = [.. VoiceBundle.KnownPages.Take(known).Select(name => name.ToLowerInvariant()), .. Enumerable.Range(0, others).Select(i => "footstep_" + i)];
        Assert.Equal(0, VoiceBundle.Run(Write(Bundle(1, WithSounds(seconds, names))), _folder));
        Assert.True(File.Exists(Path.Combine(_folder, expected)));
    }

    [Fact]
    public void The_main_mods_credits_and_video_are_told_from_other_bundles()
    {
        Assert.Equal(0, VoiceBundle.Run(Write([
            .. Bundle(1, scene: VoiceBundle.CreditsScene), .. Bundle(0, scene: "BuildPlayer-Other"),
            .. Bundle(1, WithSounds(329, 1, "SEQUENCE_03_1")), .. Bundle(1),
        ]), _folder));
        var written = Directory.GetFiles(_folder, "*-*").Select(file => Path.GetFileName(file)).Order(StringComparer.Ordinal);
        Assert.Equal("bundle-1 bundle-3 credits-0 video-2", string.Join(' ', written));
    }

    [Theory]
    [InlineData("HU_TALK_0", "lines-0")]
    [InlineData("$oro$_oro_2_0_1", "lines-0")]
    [InlineData("footstep_1", "bundle-0")]
    [InlineData("__1", "bundle-0")]
    [InlineData("DOOR_OPEN_", "bundle-0")]
    [InlineData("HV_title_card_music", "bundle-0")]
    public void A_voice_line_is_named_after_a_page_of_text(string name, string expected)
    {
        Assert.Equal(0, VoiceBundle.Run(Write(Bundle(1, WithSounds(1, name))), _folder));
        Assert.True(File.Exists(Path.Combine(_folder, expected)));
    }

    [Fact]
    public void Object_list_that_lies_about_its_length_is_refused()
    {
        var file = WithSounds(1, "a", "b", "c");
        int list = (int)BinaryPrimitives.ReadInt64BigEndian(file.AsSpan(32)) - 3 * 24;
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(list - 4), int.MaxValue);
        Assert.Equal(VoiceBundle.Damaged, VoiceBundle.Run(Write(Bundle(0, file)), _folder));
    }

    [Fact]
    public void Sound_outside_its_file_is_refused()
    {
        var file = WithSounds(1, "a");
        int entry = (int)BinaryPrimitives.ReadInt64BigEndian(file.AsSpan(32)) - 24;
        BinaryPrimitives.WriteInt64LittleEndian(file.AsSpan(entry + 8), long.MaxValue);
        Assert.Equal(VoiceBundle.Damaged, VoiceBundle.Run(Write(Bundle(0, file)), _folder));
    }

    [Fact]
    public void Nothing_is_written_when_the_unpacked_file_would_not_fit()
    {
        var output = Path.Combine(_folder, "small");
        long unpacked = 400 + Sound.Length;
        Assert.Equal(VoiceBundle.TooLarge, VoiceBundle.Run(Write(Bundle(1)), output, unpacked - 1));
        Assert.False(Directory.Exists(output));
        Assert.Equal(0, VoiceBundle.Run(Write(Bundle(1)), output, unpacked));
    }

    [Fact]
    public void Pictures_count_against_the_space_limit_and_keep_earlier_recordings()
    {
        var picture = Png(10, 10);
        var input = Write(Assembly(
            ("HKVocals.Resources.Title.png", picture),
            ("HKVocals.Resources.voices.bundle", Bundle(1))));
        var output = Path.Combine(_folder, "tight");
        Directory.CreateDirectory(output);
        var kept = Path.Combine(output, "recordings-0");
        File.WriteAllText(kept, "earlier");

        long unpacked = 400 + Sound.Length;
        Assert.Equal(VoiceBundle.TooLarge, VoiceBundle.Run(input, output, unpacked));
        Assert.Equal(VoiceBundle.TooLarge, VoiceBundle.Run(input, output, unpacked + picture.Length - 1));
        Assert.Equal("earlier", File.ReadAllText(kept));
        Assert.False(File.Exists(Path.Combine(output, "bundle-0")));
        Assert.False(File.Exists(Path.Combine(output, "picture-Title.png")));

        Assert.Equal(0, VoiceBundle.Run(input, output, unpacked + picture.Length));
        Assert.True(File.Exists(Path.Combine(output, "bundle-0")));
        Assert.Equal(picture, File.ReadAllBytes(Path.Combine(output, "picture-Title.png")));
    }

    [Fact]
    public void Dictionary_that_would_fill_the_memory_is_refused()
    {
        var bundle = Bundle(1);
        int packed = bundle.Length - Pack([.. SerializedFile(), .. Sound], 1).Length;
        BinaryPrimitives.WriteUInt32LittleEndian(bundle.AsSpan(packed + 1), uint.MaxValue);
        Assert.Equal(VoiceBundle.Damaged, VoiceBundle.Run(Write(bundle), _folder));
    }

    [Fact]
    public void Signature_across_a_read_boundary_is_found()
    {
        var input = Write([.. new byte[(1 << 20) - 3], .. Bundle(0)]);
        Assert.Equal(0, VoiceBundle.Run(input, _folder));
    }

    // Like real sound data, it hardly packs, so a cut always takes some of it.
    private static byte[] Noise(int size)
    {
        var bytes = new byte[size];
        new Random(1).NextBytes(bytes);
        return bytes;
    }

    private string Write(byte[] content)
    {
        var path = Path.Combine(_folder, "input.dll");
        File.WriteAllBytes(path, content);
        return path;
    }

    // Header, engine version text, platform 5 (Windows), some metadata.
    private static byte[] SerializedFile()
    {
        var file = new byte[400];
        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(8), 22);
        Encoding.ASCII.GetBytes("2020.2.2f1\0").CopyTo(file, 48);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(59), 5);
        return file;
    }

    // The same, with a list of objects: a MonoBehaviour type with fields, then sounds.
    private static byte[] WithSounds(float seconds, params string[] names) => WithSounds(83, seconds, names);

    private static byte[] WithSounds(int type, float seconds, params string[] names)
    {
        using var file = new MemoryStream();
        file.Write(SerializedFile().AsSpan(0, 63));
        using var writer = new BinaryWriter(file);
        writer.Write(true);
        writer.Write(2);
        writer.Write(114); writer.Write(new byte[1 + 2 + 16 + 16]);
        writer.Write(1); writer.Write(5); writer.Write(new byte[32 + 5]);
        writer.Write(1); writer.Write(0);
        writer.Write(type); writer.Write(new byte[1 + 2 + 16]);
        writer.Write(0); writer.Write(0); writer.Write(0);
        writer.Write(names.Length);
        while (file.Position % 4 != 0) writer.Write((byte)0);
        long data = file.Position + names.Length * 24, next = 0;
        var clips = names.Select(name => Clip(name, seconds)).ToList();
        for (int i = 0; i < clips.Count; next += clips[i++].Length)
        {
            writer.Write((long)i); writer.Write(next); writer.Write(clips[i].Length); writer.Write(1);
        }
        clips.ForEach(writer.Write);
        var result = file.ToArray();
        BinaryPrimitives.WriteInt64BigEndian(result.AsSpan(32), data);
        return result;
    }

    private static byte[] Clip(string name, float seconds)
    {
        using var clip = new MemoryStream();
        using var writer = new BinaryWriter(clip);
        writer.Write(name.Length); writer.Write(Encoding.ASCII.GetBytes(name));
        while (clip.Position % 4 != 0) writer.Write((byte)0);
        writer.Write(0); writer.Write(1); writer.Write(48000); writer.Write(16); writer.Write(seconds);
        writer.Write(new byte[40]);
        return clip.ToArray();
    }

    private static byte[] Bundle(int packing, byte[]? serialized = null, string scene = "CAB-voices")
    {
        serialized ??= SerializedFile();
        byte[] data = [.. serialized, .. Sound];
        byte[] packed = Pack(data, packing);
        using var info = new MemoryStream();
        info.Write(new byte[16]);
        Big(info, 1u); Big(info, (uint)data.Length); Big(info, (uint)packed.Length);
        info.Write([0, (byte)packing]);
        Big(info, 2u);
        Big(info, 0L); Big(info, (long)serialized.Length); Big(info, 4u); info.Write(Encoding.UTF8.GetBytes(scene + "\0"));
        Big(info, (long)serialized.Length); Big(info, (long)Sound.Length); Big(info, 0u); info.Write("CAB-voices.resource\0"u8);
        using var bundle = new MemoryStream();
        bundle.Write("UnityFS\0"u8);
        Big(bundle, 7u);
        bundle.Write("5.x.x\02020.2.2f1\0"u8);
        long header = (bundle.Position + 20 + 15) & ~15L;
        Big(bundle, header + info.Length + packed.Length);
        Big(bundle, (uint)info.Length); Big(bundle, (uint)info.Length); Big(bundle, 0x40u);
        bundle.Write(new byte[header - bundle.Position]);
        bundle.Write(info.ToArray());
        bundle.Write(packed);
        return bundle.ToArray();
    }

    private static byte[] Pack(byte[] data, int packing)
    {
        using var output = new MemoryStream();
        if (packing == 0) return data;
        if (packing == 1)
        {
            var encoder = new SevenZip.Compression.LZMA.Encoder();
            encoder.WriteCoderProperties(output);
            encoder.Code(new MemoryStream(data), output, -1, -1, null);
            return output.ToArray();
        }
        // LZ4 with literals only: one sequence.
        output.WriteByte(0xF0);
        int rest = data.Length - 15;
        for (; rest >= 255; rest -= 255) output.WriteByte(255);
        output.WriteByte((byte)rest);
        output.Write(data);
        return output.ToArray();
    }

    private static void Big(Stream stream, uint value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        stream.Write(bytes);
    }

    private static byte[] Assembly(params (string Name, byte[] Content)[] resources)
    {
        using var assembly = AssemblyDefinition.CreateAssembly(new AssemblyNameDefinition("Mod", new Version(1, 0)), "Mod", ModuleKind.Dll);
        foreach (var (name, content) in resources)
            assembly.MainModule.Resources.Add(new EmbeddedResource(name, ManifestResourceAttributes.Public, content));
        using var file = new MemoryStream();
        assembly.Write(file);
        return file.ToArray();
    }

    private static byte[] Png(int width, int height)
    {
        var file = new byte[60];
        byte[] head = [0x89, .. "PNG\r\n"u8, 0x1A, 0x0A, 0, 0, 0, 13, .. "IHDR"u8];
        head.CopyTo(file, 0);
        BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(16), width);
        BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(20), height);
        return file;
    }

    private static void Big(Stream stream, long value)
    {
        var bytes = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(bytes, value);
        stream.Write(bytes);
    }
}
