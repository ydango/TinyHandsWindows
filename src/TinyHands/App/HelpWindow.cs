namespace TinyHands;

/// "How to use". A window of its own rather than a message box, so that it can stay open while the user tries things out.
internal sealed class HelpWindow : Form
{
    private const string Instructions =
        "Click the tray icon, or press Ctrl+Alt+H, to turn the pointer on or off.\n\n" +
        "Click — tap (nothing underneath gets clicked)\n" +
        "Hold and drag — draw on the screen\n" +
        "Hold and drag with the right button — draw a rectangle around something\n" +
        "Hold Ctrl while drawing a line — add an arrowhead\n" +
        "Hold Shift while drawing — use the highlighter this time (or a line, if the highlighter is on)\n" +
        "Pen button on the toolbar — switch between a line and a yellow highlighter\n" +
        "Color button on the toolbar — choose the line's color\n" +
        "Hold Alt while clicking — click for real\n" +
        "Double-tap Shift — let every click through, until you double-tap again. Meanwhile, hold Alt to draw\n" +
        "To use the hand as your normal mouse — turn on Use the hand as the mouse, under Options in the tray menu. " +
        "Clicks and drags then work in your apps, and you hold Alt to draw (Ctrl+Alt for an arrow, or the right button for a rectangle)\n" +
        "Ctrl+Alt+X — clear the drawing\n" +
        "Ctrl+Alt+Z — undo: take away the last line, or bring back what you just cleared. The undo button on the toolbar does the same\n" +
        "Esc — clear everything and turn the pointer off\n\n" +
        "In a video call, share your whole screen. To share a single window, bring it to the front, click the share button on " +
        "the toolbar, and then share “TinyHands view” in your call. Otherwise the others won't see the hand.\n\n" +
        "Custom hands: drop a PNG of a hand on a stick (fingertip up, transparent background) " +
        "into the custom hands folder and choose Reload pointers.\n\n" +
        "Automation: Start-Process tinyhands://toggle  (also on, off, clear, style/<id>, sound/on|off|toggle, pen/line|highlighter|toggle)";

    public HelpWindow()
    {
        SuspendLayout();
        Text = "How to use TinyHands";
        Font = SystemFonts.MessageBoxFont ?? Font;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        Padding = new Padding(16, 14, 16, 14);

        var ok = new Button { Name = "OK", Text = "OK", AutoSize = true, Anchor = AnchorStyles.Right, Margin = new Padding(3, 14, 3, 0) };
        ok.Click += (_, _) => Close();
        AcceptButton = CancelButton = ok; // Enter and Esc close the window too

        var rows = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
        rows.Controls.Add(new Label { Text = Instructions, AutoSize = true, MaximumSize = new Size(520, 0), UseMnemonic = false });
        rows.Controls.Add(ok);
        Controls.Add(rows);
        ActiveControl = ok;
        ResumeLayout(performLayout: true);
    }
}
