namespace QuickDock;

// The account flyout is drawn inside the Codex window. Its lifetime is
// inferred from the account-row press and the user's dismissal gesture.
// Keep this separate from Dock.Collapse so a temporary hide never resets
// search results, text, width or the user's choice of compact mode.
internal sealed class ProfileMenu
{
    const int ClosingDelayMs = 160;
    bool pressed, dismissOnRelease;
    long? restoreAt;
    internal bool Hidden { get; private set; }

    internal static bool InAccountRow(int x, int fromBottom, double scale, int sidebarWidth) =>
        x >= 6 * scale && x < (sidebarWidth + 12) * scale &&
        fromBottom >= 4 * scale && fromBottom < 52 * scale;

    internal bool Update(long now, bool active, bool down, bool onAccount, bool escape)
    {
        var before = Hidden;
        if (!active)
        {
            pressed = dismissOnRelease = false;
            Hidden = false;
            restoreAt = null;
        }
        else
        {
            if (down && !pressed)
            {
                if (onAccount && (!Hidden || restoreAt.HasValue))
                {
                    Hidden = true;
                    restoreAt = null;
                }
                else if (Hidden) dismissOnRelease = true;
            }
            if (!down && dismissOnRelease)
            {
                dismissOnRelease = false;
                restoreAt = now + ClosingDelayMs;
            }
            if (Hidden && escape) restoreAt ??= now + ClosingDelayMs;
            if (!down && now >= restoreAt)
            {
                Hidden = false;
                restoreAt = null;
            }
            pressed = down;
        }
        return before != Hidden;
    }

    internal bool NeedsHitTest(bool down) => down && !pressed && (!Hidden || restoreAt.HasValue);
}
