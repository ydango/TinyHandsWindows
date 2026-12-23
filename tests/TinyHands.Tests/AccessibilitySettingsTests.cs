namespace TinyHands.Tests;

public class AccessibilitySettingsTests
{
    [Test]
    public void The_text_size_is_one_that_Windows_offers() =>
        Assert.That(AccessibilitySettings.TextSize(), Is.InRange(1f, 2.25f));

    [Test]
    public void Agrees_with_Windows_Forms_about_a_contrast_theme() =>
        Assert.That(AccessibilitySettings.HasContrastTheme(), Is.EqualTo(SystemInformation.HighContrast));
}
