namespace EchoPanel.Core.Pc;

/// <summary>
/// A key combination as people write it, "Win+Shift+S" or "Ctrl+Alt+T", as Windows virtual-key codes
/// (learn.microsoft.com, "Virtual-Key Codes"). Names are matched ignoring case and spaces; at most one
/// key that isn't a modifier, and a modifier alone ("Win") is a key of its own.
/// </summary>
public sealed record KeyCombo
{
    public const ushort Shift = 0x10, Ctrl = 0x11, Alt = 0x12, Win = 0x5B;

    /// <summary>The modifiers, held in this order while <see cref="Key"/> is pressed.</summary>
    public IReadOnlyList<ushort> Modifiers { get; }
    public ushort Key { get; }

    /// <summary>The combination written the usual way, modifiers first: "Win+Shift+S".</summary>
    public string Text { get; }

    KeyCombo(IReadOnlyList<ushort> modifiers, ushort key, string text) => (Modifiers, Key, Text) = (modifiers, key, text);

    static readonly (string Name, ushort Vk)[] ModifierNames =
        [("Win", Win), ("Windows", Win), ("Ctrl", Ctrl), ("Control", Ctrl), ("Alt", Alt), ("Shift", Shift)];
    static readonly ushort[] ModifierOrder = [Win, Ctrl, Alt, Shift];

    static readonly Dictionary<string, (ushort Vk, string Shown)> Keys = Build();

    static Dictionary<string, (ushort, string)> Build()
    {
        var keys = new Dictionary<string, (ushort, string)>(StringComparer.OrdinalIgnoreCase);
        void Add(ushort vk, string shown, params string[] names)
        {
            keys[shown] = (vk, shown);
            foreach (var name in names) keys[name] = (vk, shown);
        }
        for (var c = 'A'; c <= 'Z'; c++) Add((ushort)c, c.ToString());
        for (var d = '0'; d <= '9'; d++) Add((ushort)d, d.ToString());
        for (var n = 0; n <= 9; n++) Add((ushort)(0x60 + n), $"Num{n}", $"Numpad{n}");
        for (var f = 1; f <= 24; f++) Add((ushort)(0x6F + f), $"F{f}");
        Add(0x08, "Backspace");
        Add(0x09, "Tab");
        Add(0x0D, "Enter", "Return");
        Add(0x13, "Pause", "Break");
        Add(0x14, "CapsLock");
        Add(0x1B, "Esc", "Escape");
        Add(0x20, "Space", "Spacebar");
        Add(0x21, "PageUp", "PgUp");
        Add(0x22, "PageDown", "PgDn");
        Add(0x23, "End");
        Add(0x24, "Home");
        Add(0x25, "Left");
        Add(0x26, "Up");
        Add(0x27, "Right");
        Add(0x28, "Down");
        Add(0x2C, "PrintScreen", "PrtSc", "PrtScn");
        Add(0x2D, "Insert", "Ins");
        Add(0x2E, "Delete", "Del");
        Add(0xAD, "Mute", "VolumeMute");
        Add(0xAE, "VolumeDown");
        Add(0xAF, "VolumeUp");
        Add(0xB0, "NextTrack", "MediaNext");
        Add(0xB1, "PreviousTrack", "MediaPrevious", "PrevTrack");
        Add(0xB2, "StopMedia", "MediaStop");
        Add(0xB3, "PlayPause", "MediaPlayPause");
        // The punctuation keys of a US layout, by the character on them; "+" is written Plus, as it joins keys.
        Add(0xBA, ";", "Semicolon");
        Add(0xBB, "Plus", "=", "Equals");
        Add(0xBC, ",", "Comma");
        Add(0xBD, "-", "Minus");
        Add(0xBE, ".", "Period");
        Add(0xBF, "/", "Slash");
        Add(0xC0, "`", "Backtick");
        Add(0xDB, "[");
        Add(0xDC, "\\", "Backslash");
        Add(0xDD, "]");
        Add(0xDE, "'", "Quote");
        return keys;
    }

    /// <summary>
    /// Keys Windows sends with the extended-key flag: the navigation block, the Windows key and the media
    /// keys. Without it SendInput can press the numeric keypad's twin instead.
    /// </summary>
    public static bool IsExtended(ushort vk) => vk is >= 0x21 and <= 0x28 or 0x2C or 0x2D or 0x2E or Win or 0x5C or >= 0xA6 and <= 0xB7;

    public static KeyCombo? Parse(string? text, out string? problem)
    {
        problem = null;
        if (string.IsNullOrWhiteSpace(text)) { problem = "Say which keys to press."; return null; }

        var modifiers = new List<ushort>();
        (ushort Vk, string Shown)? key = null;
        foreach (var raw in text.Split('+'))
        {
            var token = raw.Replace(" ", "");
            if (token.Length == 0) { problem = "A key is missing between the + signs: write + as Plus."; return null; }
            if (ModifierNames.FirstOrDefault(m => m.Name.Equals(token, StringComparison.OrdinalIgnoreCase)) is { Name: not null } modifier)
            {
                if (modifiers.Contains(modifier.Vk)) { problem = $"{Shown(modifier.Vk)} is in it twice."; return null; }
                modifiers.Add(modifier.Vk);
                continue;
            }
            if (!Keys.TryGetValue(token, out var found)) { problem = $"“{raw.Trim()}” isn't a key name this knows."; return null; }
            if (key is not null) { problem = $"Only one key besides Ctrl, Alt, Shift and Win: {key.Value.Shown} and {found.Shown}."; return null; }
            key = found;
        }

        if (key is null)
        {
            // A modifier on its own is pressed as a key: "Win" opens Start.
            if (modifiers.Count != 1) { problem = "Ctrl, Alt, Shift and Win need a key to go with them."; return null; }
            key = (modifiers[0], Shown(modifiers[0]));
            modifiers.Clear();
        }
        var ordered = ModifierOrder.Where(modifiers.Contains).ToList();
        return new KeyCombo(ordered, key.Value.Vk, string.Join("+", ordered.Select(Shown).Append(key.Value.Shown)));
    }

    static string Shown(ushort modifier) => modifier switch { Win => "Win", Ctrl => "Ctrl", Alt => "Alt", _ => "Shift" };
}
