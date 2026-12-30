using System.Buffers.Binary;
using Mono.Cecil;
using Xunit;

namespace BundleSurgery.Tests;

/// <summary>The main mod's pictures lie as PNG and JPEG files among the resources of its assembly.</summary>
public sealed class VoicePicturesTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("pictures").FullName;
    private readonly StringWriter _said = new();
    private string Output => Path.Combine(_folder, "out");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Pictures_are_written_under_their_own_names_and_nothing_else_is()
    {
        var idle = Png(1698, 261);
        Assert.Equal(2, Write(
            ("HKVocals.Resources.Pale_Lurker_Flower_Idle.png", idle),
            ("HKVocals.Resources.Title_alt.png", Png(2000, 603)),
            ("HKVocals.Resources.AchievementKeys.NPCs_KEYs.json", idle),
            ("Another.Mod.Title.png", idle)));
        Assert.Equal("picture-Pale_Lurker_Flower_Idle.png picture-Title_alt.png", string.Join(' ', Written()));
        Assert.Equal(idle, File.ReadAllBytes(Path.Combine(Output, "picture-Pale_Lurker_Flower_Idle.png")));
    }

    [Fact]
    public void What_is_no_picture_or_too_large_is_left_out()
    {
        var cut = Png(10, 10)[..20];
        var large = new byte[VoicePictures.LargestFile + 1];
        Png(10, 10).CopyTo(large, 0);
        var program = Png(10, 10);
        program[0] = (byte)'M';
        Assert.Equal(1, Write(
            ("HKVocals.Resources.a.png", cut), ("HKVocals.Resources.b.png", large), ("HKVocals.Resources.c.png", program),
            ("HKVocals.Resources.d.png", Png(VoicePictures.LongestSide + 1, 10)), ("HKVocals.Resources.e.png", Png(10, 0)),
            ("HKVocals.Resources.f.png", Png(10, 10))));
        Assert.Equal("picture-f.png", Assert.Single(Written()));
    }

    // #265: Distain.png of the mod is a JPEG file.
    [Theory]
    [InlineData(0xC0)]
    [InlineData(0xC1)]
    [InlineData(0xC2)]
    public void A_jpeg_under_a_png_name_is_taken_as_it_is(int frame)
    {
        // Exif first, with a preview in it whose size must not count.
        var picture = Jpeg(Segment(0xE1, [.. "Exif\0\0"u8, .. Jpeg(Frame(0xC0, 9000, 9000))]), Segment(0xDB, new byte[65]),
            [0xFF, 0xFF], Frame(frame, VoicePictures.LongestSide, 512));
        Assert.Equal(1, Write(("HKVocals.Resources.Distain.png", picture)));
        Assert.Equal("picture-Distain.png", Assert.Single(Written()));
        Assert.Equal(picture, File.ReadAllBytes(Path.Combine(Output, "picture-Distain.png")));
        Assert.Equal("", _said.ToString());
    }

    [Fact]
    public void A_jpeg_that_is_damaged_or_too_large_is_left_out()
    {
        var exif = Segment(0xE1, new byte[40]);
        var frame = Frame(0xC0, 10, 10);
        var whole = Jpeg(exif, frame);
        // Cut short anywhere up to the last byte of the segment with the size.
        for (int length = 0; length < 2 + exif.Length + frame.Length; length++) AssertLeftOut(whole[..length]);

        AssertLeftOut(Jpeg(Frame(0xC0, VoicePictures.LongestSide + 1, 10)));
        AssertLeftOut(Jpeg(Frame(0xC2, 10, VoicePictures.LongestSide + 1)));
        AssertLeftOut(Jpeg(Frame(0xC0, 0, 10)));
        AssertLeftOut(Jpeg(Frame(0xC0, 10, 0)));
        // Lengths beyond the end, and shorter than the length itself.
        AssertLeftOut(Jpeg([0xFF, 0xE1, 0xFF, 0xFF], frame));
        AssertLeftOut(Jpeg([0xFF, 0xE1, 0, 0], frame));
        AssertLeftOut(Jpeg([0xFF, 0xE1, 0, 1], frame));
        AssertLeftOut(Jpeg([0xFF, 0xC0, 0, 7, 8, 0, 10, 0, 10]));
        // No size before the data or the end, no marker where one belongs, and FF to the end.
        AssertLeftOut(Jpeg(Segment(0xDA, new byte[10]), frame));
        AssertLeftOut(Jpeg([0xFF, 0xD9], frame));
        AssertLeftOut(Jpeg(exif, [0x12], frame));
        AssertLeftOut([0xFF, 0xD8, .. Enumerable.Repeat((byte)0xFF, 60)]);
        // Too large as a file.
        AssertLeftOut([.. whole, .. new byte[VoicePictures.LargestFile]]);
    }

    [Fact]
    public void What_is_left_out_is_named()
    {
        Assert.Equal(1, Write(
            ("HKVocals.Resources.Good.png", Png(10, 10)), ("HKVocals.Resources.Bad.png", new byte[60]),
            ("HKVocals.Resources.two words\n.png", Png(10, 10)), ("HKVocals.Resources.keys.json", new byte[60]),
            ("Another.Mod.Title.png", new byte[60])));
        Assert.Equal("  ! picture left out: HKVocals.Resources.Bad.png|  ! picture left out: HKVocals.Resources.two words?.png",
            string.Join('|', Said()));
    }

    private void AssertLeftOut(byte[] picture)
    {
        _said.GetStringBuilder().Clear();
        Assert.Equal(0, Write(("HKVocals.Resources.a.png", picture)));
        Assert.Equal("  ! picture left out: HKVocals.Resources.a.png", Assert.Single(Said()));
    }

    private string[] Said() => _said.ToString().Split(_said.NewLine, StringSplitOptions.RemoveEmptyEntries);

    [Theory]
    [InlineData("HKVocals.Resources.icon.png", "icon")]
    [InlineData("HKVocals.Resources..png", null)]
    [InlineData("HKVocals.Resources.png", null)]
    [InlineData("HKVocals.Resources.../../settings.png", null)]
    [InlineData("HKVocals.Resources.a\\b.png", null)]
    [InlineData("HKVocals.Resources.C:x.png", null)]
    [InlineData("HKVocals.Resources.a.b.png", null)]
    [InlineData("HKVocals.Resources.icon.dll", null)]
    public void Only_a_plain_name_counts(string resource, string? expected) =>
        Assert.Equal(expected, VoicePictures.PlainName(resource));

    [Fact]
    public void A_name_that_leads_out_of_the_folder_writes_nothing()
    {
        Assert.Equal(0, Write(("HKVocals.Resources./../../outside.png", Png(10, 10))));
        Assert.Equal("input.dll", Path.GetFileName(Assert.Single(Directory.GetFileSystemEntries(_folder))));
    }

    [Fact]
    public void There_is_a_limit_to_how_many_are_taken()
    {
        var many = Enumerable.Range(0, VoicePictures.Most + 5).Select(i => ($"HKVocals.Resources.p{i}.png", Png(10, 10))).ToArray();
        Assert.Equal(VoicePictures.Most, Write(many));
        Assert.Equal(VoicePictures.Most, Written().Length);
        Assert.Contains($"from HKVocals.Resources.p{VoicePictures.Most}.png on", Assert.Single(Said()));
    }

    [Fact]
    public void A_length_that_lies_is_refused_before_it_is_read()
    {
        var file = Assembly(("HKVocals.Resources.icon.png", Png(10, 10)));
        int picture = file.AsSpan().IndexOf(Png(10, 10));
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(picture - 4), int.MaxValue);
        Assert.Equal(0, WriteFile(file));
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(picture - 4), -1);
        Assert.Equal(0, WriteFile(file));
    }

    [Fact]
    public void Files_that_are_no_assembly_have_no_pictures()
    {
        Assert.Equal(0, WriteFile([]));
        Assert.Equal(0, WriteFile([.. "MZ"u8, .. new byte[4000]]));
        var file = Assembly(("HKVocals.Resources.icon.png", Png(10, 10)));
        Assert.Equal(0, WriteFile(file[..600]));
    }

    private string[] Written() =>
        [.. Directory.GetFiles(Output).Select(file => Path.GetFileName(file)).Order(StringComparer.Ordinal)];

    private int Write(params (string Name, byte[] Content)[] resources) => WriteFile(Assembly(resources));

    private int WriteFile(byte[] file)
    {
        var input = Path.Combine(_folder, "input.dll");
        File.WriteAllBytes(input, file);
        using var source = File.OpenRead(input);
        return VoicePictures.Write(source, Output, _said);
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

    // Only the segments, and some bytes where the data would be.
    private static byte[] Jpeg(params byte[][] parts) => [0xFF, 0xD8, .. parts.SelectMany(part => part), .. new byte[20]];

    private static byte[] Segment(int marker, byte[] content) =>
        [0xFF, (byte)marker, (byte)((content.Length + 2) >> 8), (byte)(content.Length + 2), .. content];

    private static byte[] Frame(int marker, int width, int height) =>
        Segment(marker, [8, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, 1, 1, 0x11, 0]);

    // Only as much of a PNG as is looked at: signature, first chunk, size.
    private static byte[] Png(int width, int height)
    {
        var file = new byte[60];
        byte[] head = [0x89, .. "PNG\r\n"u8, 0x1A, 0x0A, 0, 0, 0, 13, .. "IHDR"u8];
        head.CopyTo(file, 0);
        BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(16), width);
        BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(20), height);
        return file;
    }
}
