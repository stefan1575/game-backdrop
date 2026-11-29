namespace GameBackdrop.Core.WindowSystem;

/// <summary>
/// A window's style and extended style bits. The constants are Win32's values, but this is plain
/// data: deciding what "borderless" means is a core decision, applying it is the port's job.
/// </summary>
public readonly record struct WindowStyle(uint Style, uint ExStyle)
{
    /// <summary>WS_CAPTION: a title bar (WS_BORDER | WS_DLGFRAME).</summary>
    public const uint Caption = 0x00C00000;

    /// <summary>WS_THICKFRAME: a sizing border.</summary>
    public const uint ThickFrame = 0x00040000;

    /// <summary>WS_SYSMENU: a window menu on the title bar.</summary>
    public const uint SysMenu = 0x00080000;

    /// <summary>WS_MAXIMIZEBOX: a maximise button.</summary>
    public const uint MaximizeBox = 0x00010000;

    /// <summary>WS_MAXIMIZE: the window is maximised.</summary>
    public const uint Maximize = 0x01000000;

    /// <summary>WS_EX_DLGMODALFRAME: a double border.</summary>
    public const uint ExDlgModalFrame = 0x00000001;

    /// <summary>WS_EX_WINDOWEDGE: a raised border.</summary>
    public const uint ExWindowEdge = 0x00000100;

    /// <summary>WS_EX_CLIENTEDGE: a sunken border.</summary>
    public const uint ExClientEdge = 0x00000200;

    /// <summary>WS_EX_STATICEDGE: a three-dimensional border.</summary>
    public const uint ExStaticEdge = 0x00020000;

    /// <summary>WS_EX_TOOLWINDOW: a tool window, kept out of the taskbar and alt-tab.</summary>
    public const uint ExToolWindow = 0x00000080;

    /// <summary>WS_POPUP: a pop-up window.</summary>
    public const uint Popup = 0x80000000;

    // The bits that make a window's frame. Borderless takes these off, and WS_MAXIMIZE too; but
    // whether the frame is the one a window had goes by these alone, because WS_MAXIMIZE is a state
    // the window is in, not a frame a game sets.
    private const uint FrameBits = Caption | ThickFrame | SysMenu | MaximizeBox;
    private const uint FrameExBits = ExDlgModalFrame | ExWindowEdge | ExClientEdge | ExStaticEdge;

    // What Borderless takes off: every bit the app can owe a window.
    private const uint StrippedBits = FrameBits | Maximize;
    private const uint StrippedExBits = FrameExBits;

    public bool HasCaption => (Style & Caption) == Caption;
    public bool IsToolWindow => (ExStyle & ExToolWindow) != 0;

    /// <summary>No bits set.</summary>
    public bool IsEmpty => Style == 0 && ExStyle == 0;

    /// <summary>
    /// The same window without title bar or border. WS_MINIMIZEBOX is kept so the taskbar can
    /// still minimise the game.
    /// </summary>
    public WindowStyle Borderless() => new(
        Style & ~StrippedBits,
        ExStyle & ~StrippedExBits);

    /// <summary>The bits <see cref="Borderless"/> takes off this: what the app owes once it strips it.</summary>
    public WindowStyle TakenOffByBorderless() => new(
        Style & StrippedBits,
        ExStyle & StrippedExBits);

    /// <summary>These styles with <paramref name="bits"/> set as well.</summary>
    public WindowStyle With(WindowStyle bits) => new(Style | bits.Style, ExStyle | bits.ExStyle);

    /// <summary>
    /// Whether the two have the same frame bits and are both popups or both not. A window whose
    /// frame changed was given a new style as a whole (a game switching mode sets WS_POPUP, or its
    /// title bar); one whose other bits changed (WS_EX_TOPMOST, WS_DISABLED under a modal dialog,
    /// WS_MAXIMIZE) still has the frame it had.
    /// </summary>
    public bool HasSameFrameAs(WindowStyle other) =>
        (Style & (FrameBits | Popup)) == (other.Style & (FrameBits | Popup))
        && (ExStyle & FrameExBits) == (other.ExStyle & FrameExBits);

    /// <summary>
    /// These styles with the frame of <paramref name="other"/>: every bit <see cref="Borderless"/>
    /// takes off, and WS_POPUP, from it; the rest (WS_EX_TOPMOST, WS_DISABLED) from these.
    /// </summary>
    public WindowStyle WithFrameOf(WindowStyle other) => new(
        (Style & ~(StrippedBits | Popup)) | (other.Style & (StrippedBits | Popup)),
        (ExStyle & ~StrippedExBits) | (other.ExStyle & StrippedExBits));

    public override string ToString() => $"style=0x{Style:X8} ex=0x{ExStyle:X8}";
}
