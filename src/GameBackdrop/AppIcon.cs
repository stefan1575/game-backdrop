namespace GameBackdrop;

/// <summary>
/// The app's icon (<c>GameBackdrop.ico</c>, drawn by <c>tools/make-icon.ps1</c>): a game window
/// centred on a black screen. The exe carries it too, for Explorer and the Start menu. Each size is
/// loaded once and kept for the app's life, since the list window can open many times.
/// </summary>
internal static class AppIcon
{
    private static readonly Lazy<Icon> SmallIcon = new(() => Load(SystemInformation.SmallIconSize));
    private static readonly Lazy<Icon> LargeIcon = new(() => Load(SystemInformation.IconSize));
    private static readonly Lazy<Icon> TestCopySmallIcon = new(() => Marked(Small));

    /// <summary>At the small icon size: the tray, a window's title bar.</summary>
    public static Icon Small => SmallIcon.Value;

    /// <summary>
    /// The small icon with an orange corner, for a test copy (one with its own <c>--settings</c>)
    /// in the tray beside the real one. Made once; its icon handle lives as long as the app.
    /// </summary>
    public static Icon TestCopySmall => TestCopySmallIcon.Value;

    /// <summary>At the large icon size: Alt+Tab, the taskbar.</summary>
    public static Icon Large => LargeIcon.Value;

    private static Icon Marked(Icon icon)
    {
        using var bitmap = icon.ToBitmap();
        using (var g = Graphics.FromImage(bitmap))
        using (var orange = new SolidBrush(Color.FromArgb(255, 140, 0)))
        {
            var side = bitmap.Width / 2;
            g.FillRectangle(orange, bitmap.Width - side, bitmap.Height - side, side, side);
        }
        return Icon.FromHandle(bitmap.GetHicon());
    }

    private static Icon Load(Size size)
    {
        using var stream = typeof(AppIcon).Assembly.GetManifestResourceStream("GameBackdrop.GameBackdrop.ico")
            ?? throw new InvalidOperationException("The app icon isn't embedded.");
        return new Icon(stream, size);
    }
}
