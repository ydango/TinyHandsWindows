namespace TinyHands.Tests;

public class CommandTests
{
    // The verb is passed by name: CommandVerb is internal, and a public test method can't take it.
    [TestCase("on", nameof(CommandVerb.On))]
    [TestCase("off", nameof(CommandVerb.Off))]
    [TestCase("toggle", nameof(CommandVerb.Toggle))]
    [TestCase("clear", nameof(CommandVerb.Clear))]
    [TestCase("quit", nameof(CommandVerb.Quit))]
    [TestCase("hello", nameof(CommandVerb.Hello))]
    [TestCase("tinyhands://on", nameof(CommandVerb.On))]
    [TestCase("tinyhands://on/", nameof(CommandVerb.On))]
    [TestCase("tinyhands:off", nameof(CommandVerb.Off))]
    [TestCase("TINYHANDS://TOGGLE", nameof(CommandVerb.Toggle))]
    [TestCase("  clear  ", nameof(CommandVerb.Clear))]
    [TestCase("/quit/", nameof(CommandVerb.Quit))]
    public void Simple_verbs(string raw, string verb)
    {
        Assert.That(Command.Parse(raw), Is.EqualTo(new Command(Enum.Parse<CommandVerb>(verb))));
    }

    [TestCase("tinyhands://style/robot", "robot")]
    [TestCase("style/Custom-My-Hand", "custom-my-hand")]
    [TestCase("tinyhands://style//laser", "laser")]
    public void Style_takes_the_lower_cased_id(string raw, string id)
    {
        Assert.That(Command.Parse(raw), Is.EqualTo(new Command(CommandVerb.Style, id)));
    }

    [TestCase("sound/on", "on")]
    [TestCase("sound/off", "off")]
    [TestCase("tinyhands://sound/toggle", "toggle")]
    public void Sound(string raw, string arg)
    {
        Assert.That(Command.Parse(raw), Is.EqualTo(new Command(CommandVerb.Sound, arg)));
    }

    [TestCase("pen/line", "line")]
    [TestCase("pen/highlighter", "highlighter")]
    [TestCase("tinyhands://pen/toggle", "toggle")]
    public void Pen(string raw, string arg)
    {
        Assert.That(Command.Parse(raw), Is.EqualTo(new Command(CommandVerb.Pen, arg)));
    }

    [Test]
    public void An_unknown_pen_is_ignored() =>
        Assert.That(Command.Parse("pen/crayon").Verb, Is.EqualTo(CommandVerb.Unknown));

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("tinyhands://")]
    [TestCase("style")]          // no id
    [TestCase("sound")]          // no setting
    [TestCase("sound/loud")]     // unknown setting
    [TestCase("format/c")]
    [TestCase("onx")]
    [TestCase("http://on")]
    [TestCase("tinyhands://../../quit")]
    [TestCase("style/robot\nquit")] // a line break could fake a line in the log
    public void Anything_else_is_unknown(string? raw)
    {
        Assert.That(Command.Parse(raw).Verb, Is.EqualTo(CommandVerb.Unknown));
    }

    [Test]
    public void Overlong_input_is_ignored_rather_than_parsed()
    {
        Assert.That(Command.Parse("on" + new string(' ', Command.MaxLength)).Verb, Is.EqualTo(CommandVerb.Unknown));
        Assert.That(Command.Parse("on" + new string(' ', Command.MaxLength - 2)).Verb, Is.EqualTo(CommandVerb.On));
    }

    [Test]
    public void Extra_path_segments_after_a_simple_verb_are_ignored()
    {
        Assert.That(Command.Parse("tinyhands://on/whatever").Verb, Is.EqualTo(CommandVerb.On));
    }

    [Test]
    public void Logs_as_a_short_name()
    {
        Assert.That(Command.Parse("style/robot").ToString(), Is.EqualTo("Style/robot"));
        Assert.That(Command.Parse("on").ToString(), Is.EqualTo("On"));
    }

    [Test]
    public void Debug_commands_are_recognised()
    {
        Assert.That(Command.Parse("debug-hang-render").Verb, Is.EqualTo(CommandVerb.DebugHangRender));
        Assert.That(Command.Parse("debug-hang-ui").Verb, Is.EqualTo(CommandVerb.DebugHangUi));
    }
}
