using System.Buffers.Binary;
using System.Drawing.Imaging;
using System.Globalization;
using System.Text;
using System.Text.Json;
using FsCheck;
using FsCheck.Fluent;

namespace TinyHands.Tests;

/// Things that must hold whatever a stranger sends: a tinyhands:// link, a settings file or a picture of a hand.
/// FsCheck makes up the input, different each time. When something fails, it takes away what it can and shows what is left.
/// To try that same case again, put the three numbers after "Replay directly at failing step with" in a
/// .WithReplay(...) after the test's QuickThrowOnFailure.
public class RandomInputTests : AppFolderTests
{
    /// Tries a rule on this many random lists of parts.
    private static void Check<T>(int times, Gen<T> part, Action<T[]> rule)
    {
        var lists = Gen.Choose(0, 8).SelectMany(count => part.ArrayOf(count));
        Prop.ForAll(Arb.From(lists, WithOneLess), rule).Check(Config.QuickThrowOnFailure.WithMaxTest(times));
    }

    private static IEnumerable<T[]> WithOneLess<T>(T[] parts) => parts.Select((_, i) => parts.Where((_, j) => j != i).ToArray());

    private static readonly Gen<char> AnyChar = Gen.Choose(0, char.MaxValue).Select(c => (char)c);
    private static readonly Gen<byte> AnyByte = Gen.Choose(0, byte.MaxValue).Select(b => (byte)b);

    /// A change to one byte of a file.
    private static Gen<(int At, byte Value)> ChangeTo(byte[] file, Gen<byte> values) =>
        from at in Gen.Choose(0, file.Length - 1) from value in values select (at, value);

    private static byte[] With(byte[] file, (int At, byte Value)[] changes)
    {
        var copy = (byte[])file.Clone();
        foreach (var (at, value) in changes) copy[at] = value;
        return copy;
    }

    // ---- commands ----

    // Mostly words that mean something, or hardly any of the texts would be a command.
    private static readonly Gen<string> CommandPart = Gen.Frequency(
        (12, Gen.Elements("tinyhands://", "tinyhands:", "/", "on", "off", "/toggle", "clear", "quit", "style/", "sound/", "pen/", "line", "/hello", "debug-hang-ui")),
        (2, Gen.Elements("custom-", "..", "\\", "%00", " ", "\r", "\n", "\0", "İ", new string('a', Command.MaxLength))),
        (1, AnyChar.Select(c => c.ToString())));

    [Test]
    public void Any_text_is_one_of_the_commands_or_ignored() => Check(5000, CommandPart, parts =>
    {
        var text = string.Concat(parts);
        var command = Command.Parse(text);
        if (command.Verb == CommandVerb.Unknown)
        {
            Assert.That(command.Arg, Is.Null);
            return;
        }
        Assert.That(text.Replace("-", "").ToLowerInvariant(), Does.Contain(command.Verb.ToString().ToLowerInvariant()), "it was asked for");
        Assert.That(command.Arg != null, Is.EqualTo(command.Verb is CommandVerb.Style or CommandVerb.Sound or CommandVerb.Pen));
        Assert.That(command.Arg ?? "", Does.Not.Contain("/"));
        Assert.That(command.ToString().Any(char.IsControl), Is.False, "a line break could fake a line in the log");
    });

    // ---- settings ----

    private static string SettingsFile => InAppFolder("settings.json");

    /// Loads this as the settings file, and checks that what comes out is safe to use.
    private static void LoadsSafely(byte[] json)
    {
        File.WriteAllBytes(SettingsFile, json);
        Settings.Load();
        var s = Settings.Current;
        Assert.That(s.PointerSize, Is.InRange(Settings.MinPointerSize, Settings.MaxPointerSize));
        Assert.That(s.FadeSeconds, Is.InRange(0, 600));
        Assert.That(s.Pinned, Has.Count.LessThanOrEqualTo(64));
        Assert.That(TapSound.IsKnown(s.TapSound), Is.True, "or it could name a file anywhere");
        Assert.That(s.ChosenPointer(), Is.Not.Null);
        Assert.That(s.ChosenInk(), Is.Not.Null);
        Assert.That(s.ChosenThickness(), Is.Not.Null);
        Assert.That(s.PinnedPointers(), Is.Not.Empty.And.None.Null);
    }

    private static readonly Gen<string> JsonText = Gen.OneOf(
        Gen.Elements("null", "\"\"", "\"laser\""), AnyChar.ArrayOf().Select(text => JsonSerializer.Serialize(new string(text))));

    /// Values of the right type, however odd: one of the wrong type makes TinyHands ignore the whole file.
    private static Gen<string> JsonFor(Type type) =>
        type == typeof(bool) ? Gen.Elements("true", "false")
        : type == typeof(double) ? Gen.OneOf(Gen.Elements("1e999", "-1e999", "1e308", "1e-320"), Gen.Choose(-1000, 1000).Select(n => (n / 100.0).ToString(CultureInfo.InvariantCulture)))
        : type == typeof(string) ? JsonText
        : Gen.OneOf(Gen.Constant("null"), Gen.Choose(0, 100).SelectMany(count => JsonText.ArrayOf(count)).Select(items => $"[{string.Join(",", items)}]"));

    [Test]
    public void Settings_with_any_values_load_safely()
    {
        var setting = from property in Gen.Elements(typeof(Settings).GetProperties().Where(p => !p.GetMethod!.IsStatic))
                      from value in Gen.Frequency((30, JsonFor(property.PropertyType)), (1, Gen.Elements("null", "{}", "[[]]", "NaN", new string('[', 100))))
                      select $"\"{property.Name}\": {value}";
        Directory.CreateDirectory(Settings.Directory);
        Check(400, setting, settings => LoadsSafely(Encoding.UTF8.GetBytes("{" + string.Join(",", settings) + "}")));
    }

    [Test]
    public void A_damaged_settings_file_loads_safely()
    {
        Settings.Save();
        var good = File.ReadAllBytes(SettingsFile);
        Check(300, ChangeTo(good, Gen.OneOf(AnyByte, Gen.Elements("{}[]\",:0-e"u8.ToArray()))), changes => LoadsSafely(With(good, changes)));
    }

    [Test]
    public void Saved_settings_come_back_the_same()
    {
        static Gen<(string Name, object Value)> To<T>(Gen<T> values, params string[] names) =>
            from name in Gen.Elements(names) from value in values select (name, (object)value!);
        var id = Gen.Elements([.. "abcXYZ-_09 é\"\\/<&\n字"]).ArrayOf().Select(text => new string(text));
        var change = Gen.OneOf(
            To(Gen.Choose(6, 30).Select(n => n / 100.0), nameof(Settings.PointerSize)),
            To(Gen.Choose(0, 6000).Select(n => n / 10.0), nameof(Settings.FadeSeconds)),
            To(Gen.Elements(TapSound.Available.Select(s => s.id)), nameof(Settings.TapSound)),
            To(id, nameof(Settings.Style), nameof(Settings.InkColor), nameof(Settings.LineThickness), nameof(Settings.TakenShortcutsShown)),
            To(Gen.Elements(true, false), nameof(Settings.ShowShadow), nameof(Settings.Highlighter), nameof(Settings.LaserSound)),
            To(Gen.Choose(0, 64).SelectMany(count => id.ArrayOf(count)).Select(ids => ids.ToList()), nameof(Settings.Pinned)));
        Check(100, change, changes =>
        {
            var settings = new Settings();
            foreach (var (name, value) in changes) typeof(Settings).GetProperty(name)!.SetValue(settings, value);
            Settings.Current = settings;
            Settings.Save();
            Settings.Load();
            Assert.That(JsonSerializer.Serialize(Settings.Current), Is.EqualTo(JsonSerializer.Serialize(settings)));
        });
    }

    // ---- pictures ----

    /// Loads these bytes as a custom hand. It is either refused, or can be measured and drawn.
    private void LoadsOrIsRefused(byte[] png)
    {
        var path = Path.Combine(Dir, "hand.png");
        File.WriteAllBytes(path, png);
        using var hand = HandAsset.Load(new PointerStyle("custom-test", "Test", Color.Red, StyleKind.Custom, path));
        if (hand == null) return;
        var s = hand.Shape;
        Assert.That(s.Aspect, Is.GreaterThan(0).And.LessThan(double.PositiveInfinity));
        Assert.That(new[] { s.HandTop, s.Tip, s.Wrist, s.StickEnd, s.TipX, s.StickX, s.HandMinX, s.HandMaxX, s.StickMinX, s.StickMaxX, hand.StickInCuff },
            Is.All.InRange(0, 1));
        Assert.That(s.Tip <= s.Wrist && s.HandMinX <= s.HandMaxX && s.StickMinX <= s.StickMaxX, Is.True, $"{s}");
        hand.Thumbnail(64).Dispose();
        hand.Display(130);
    }

    private static byte[] Png(int width, int height, IEnumerable<Rectangle> solid)
    {
        using var picture = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(picture))
        {
            foreach (var r in solid) g.FillRectangle(Brushes.Black, r);
        }
        using var stream = new MemoryStream();
        picture.Save(stream, ImageFormat.Png);
        return stream.ToArray();
    }

    /// A small hand on a stick, which loads.
    private static byte[] Hand() => Png(40, 200, [new(8, 20, 24, 60), new(18, 80, 4, 80), new(15, 160, 10, 38)]);

    [Test]
    public void A_picture_of_anything_loads_or_is_refused()
    {
        var side = Gen.OneOf(Gen.Choose(1, 4), Gen.Choose(5, 300));
        var block = from x in Gen.Choose(0, 99) from y in Gen.Choose(0, 99) from w in Gen.Choose(1, 100) from h in Gen.Choose(1, 100) select new Rectangle(x, y, w, h);
        var picture = from width in side from height in side from count in Gen.Choose(0, 5) from blocks in block.ArrayOf(count) select (width, height, blocks);
        // The blocks are percentages, so that they fit any picture.
        Prop.ForAll(Arb.From(picture), p => LoadsOrIsRefused(Png(p.width, p.height, p.blocks.Select(b => Rectangle.FromLTRB(
            b.Left * p.width / 100, b.Top * p.height / 100, (b.Right * p.width / 100) + 1, (b.Bottom * p.height / 100) + 1)))))
            .Check(Config.QuickThrowOnFailure.WithMaxTest(300));
    }

    [Test]
    public void A_damaged_picture_loads_or_is_refused()
    {
        var good = Hand();
        LoadsOrIsRefused(good);
        Check(300, ChangeTo(good, AnyByte), changes => LoadsOrIsRefused(With(good, changes)));
    }

    [Test]
    public void A_picture_cut_short_loads_or_is_refused()
    {
        var good = Hand();
        Prop.ForAll(Arb.From(Gen.Choose(0, good.Length)), length => LoadsOrIsRefused(good[..length])).Check(Config.QuickThrowOnFailure.WithMaxTest(200));
    }

    [Test]
    public void A_picture_that_lies_about_its_size_loads_or_is_refused()
    {
        var side = Gen.OneOf(Gen.Elements(int.MinValue, -1, 0, 1, 2, 8193, 65536, int.MaxValue), Gen.Choose(1, 1000));
        Prop.ForAll(Arb.From(side), Arb.From(side), (width, height) =>
        {
            var png = Hand();
            BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(16), width);
            BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(20), height);
            BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(29), Crc(png.AsSpan(12, 17))); // or it would be refused for that
            LoadsOrIsRefused(png);
        }).Check(Config.QuickThrowOnFailure.WithMaxTest(200));
    }

    /// The checksum that ends each part of a PNG file.
    private static uint Crc(ReadOnlySpan<byte> bytes)
    {
        uint crc = uint.MaxValue;
        foreach (byte b in bytes)
        {
            crc ^= b;
            for (int bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? 0xEDB88320 ^ (crc >> 1) : crc >> 1;
        }
        return ~crc;
    }
}
