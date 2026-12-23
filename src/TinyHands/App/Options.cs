namespace TinyHands;

/// Something the user can switch on or off.
internal sealed record Option(string Title, Func<bool> IsOn, Action<bool> Set)
{
    /// A shorter title for the tray menu, where there is less room.
    public string MenuTitle { get; init; } = Title;
}

/// Every on/off option. The tray menu and the settings window both show these, so an option added here appears in both.
internal static class Options
{
    /// How the pointer looks.
    public static readonly Option[] ForPointer =
    [
        InSettings("Show shadow", s => s.ShowShadow, (s, on) => s.ShowShadow = on),
        InSettings("Bamboo handle", s => s.BambooHandle, (s, on) => s.BambooHandle = on),
    ];

    private static readonly Option HandSound = InSettings("Play for hands", s => s.HandSound, (s, on) => s.HandSound = on);
    private static readonly Option LaserSound = InSettings("Play for the laser dot", s => s.LaserSound, (s, on) => s.LaserSound = on);

    /// Which pointers make the tap sound. The menu shows only the one for the pointer in use.
    public static readonly Option[] ForSound = [HandSound, LaserSound];

    public static Option SoundFor(PointerStyle style) => style.IsLaser ? LaserSound : HandSound;

    /// What the toolbar and the keys do.
    public static readonly Option[] ForUse =
    [
        InSettings("Show the toolbar while the pointer is on", s => s.ShowToolbar, (s, on) => s.ShowToolbar = on) with { MenuTitle = "Show toolbar" },
        InSettings("Hide the toolbar from screen shares and recordings", s => s.HideToolbarFromViewers, (s, on) => s.HideToolbarFromViewers = on)
            with { MenuTitle = "Hide toolbar from viewers" },
        InSettings("Hold Alt to click for real", s => s.AltClicksThrough, (s, on) => s.AltClicksThrough = on),
        InSettings("Double-tap Shift to click through", s => s.DoubleShiftClickThrough, (s, on) => s.DoubleShiftClickThrough = on),
        InSettings("Use the hand as the normal mouse, and hold Alt to draw", s => s.HandAsMouse, (s, on) => s.HandAsMouse = on)
            with { MenuTitle = "Use the hand as the mouse" },
    ];

    /// Not for an installed package, which can only open Windows Settings: see <see cref="AppPackage.OpenStartupSettings"/>.
    public static readonly Option StartWithWindows = new("Start with Windows", () => TinyHands.StartWithWindows.IsOn, on => TinyHands.StartWithWindows.IsOn = on);

    private static Option InSettings(string title, Func<Settings, bool> get, Action<Settings, bool> set) =>
        new(title, () => get(Settings.Current), on => Settings.Update(s => set(s, on)));
}
