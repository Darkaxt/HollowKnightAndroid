using System.Buffers.Binary;
using Mono.Cecil;
using Xunit;

namespace BundleSurgery.Tests;

/// <summary>The main mod's pictures lie as PNG files among the resources of its assembly.</summary>
public sealed class VoicePicturesTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("pictures").FullName;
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
        return VoicePictures.Write(source, Output);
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
