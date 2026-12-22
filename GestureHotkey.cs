namespace EasyMoveResize;

internal readonly record struct GestureHotkey(Keys First, Keys Second = Keys.None)
{
    public static GestureHotkey Default => new(Keys.ControlKey);

    public static IReadOnlyList<Keys> Choices { get; } =
    [
        Keys.LWin, Keys.ControlKey, Keys.Menu, Keys.ShiftKey,
        .. Enumerable.Range((int)Keys.F1, 24).Select(key => (Keys)key),
        .. Enumerable.Range((int)Keys.A, 26).Select(key => (Keys)key),
        .. Enumerable.Range((int)Keys.D0, 10).Select(key => (Keys)key),
        Keys.Space, Keys.Tab, Keys.Insert, Keys.Delete, Keys.Home, Keys.End,
        Keys.PageUp, Keys.PageDown, Keys.Up, Keys.Down, Keys.Left, Keys.Right,
        Keys.Scroll
    ];

    public bool IsValid => Choices.Contains(First) && First != Second &&
        (Second == Keys.None || Choices.Contains(Second));

    public Keys ResizeKey => !Contains(Keys.ShiftKey) ? Keys.ShiftKey :
        !Contains(Keys.ControlKey) ? Keys.ControlKey : Keys.Menu;

    public string MoveLabel => Second == Keys.None ? Name(First) : $"{Name(First)} + {Name(Second)}";
    public string ResizeLabel => $"{MoveLabel} + {Name(ResizeKey)}";

    public bool Contains(Keys key) => key == First || key == Second;

    public static string Name(Keys key) => key switch
    {
        Keys.LWin => "Win",
        Keys.ControlKey => "Ctrl",
        Keys.Menu => "Alt",
        Keys.ShiftKey => "Shift",
        >= Keys.D0 and <= Keys.D9 => ((int)key - (int)Keys.D0).ToString(),
        Keys.PageUp => "Page Up",
        Keys.PageDown => "Page Down",
        Keys.Scroll => "Scroll Lock",
        _ => key.ToString()
    };

    public static GestureHotkey Parse(string? setting)
    {
        if (setting?.Split(',') is [var first, var second] &&
            Enum.TryParse(first, out Keys firstKey) && Enum.TryParse(second, out Keys secondKey))
        {
            var shortcut = new GestureHotkey(firstKey, secondKey);
            if (shortcut.IsValid)
                return shortcut;
        }
        return Default;
    }

    public string Serialize() => $"{First},{Second}";
}
