namespace DeskOps.Core;

/// <summary>A global key combination in the form that Windows wants.</summary>
public readonly record struct KeyChord(uint Modifiers, uint Key)
{
    public const uint Alt = 1, Ctrl = 2, Shift = 4, Win = 8;
    private static readonly (string Name, uint Flag)[] Names = [("Ctrl", Ctrl), ("Alt", Alt), ("Shift", Shift), ("Win", Win)];
    private static readonly Dictionary<string, uint> Keys = Build();

    private static Dictionary<string, uint> Build()
    {
        var k = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase)
        {
            ["Space"] = 0x20, ["PageUp"] = 0x21, ["PageDown"] = 0x22, ["End"] = 0x23, ["Home"] = 0x24, ["Left"] = 0x25, ["Up"] = 0x26, ["Right"] = 0x27, ["Down"] = 0x28, ["Insert"] = 0x2D, ["Delete"] = 0x2E,
        };
        for (var c = 'A'; c <= 'Z'; c++) k[c.ToString()] = c;
        for (var c = '0'; c <= '9'; c++) k[c.ToString()] = c;
        for (uint i = 1; i <= 24; i++) k[$"F{i}"] = 0x6F + i;
        for (uint i = 0; i <= 9; i++) k[$"Num{i}"] = 0x60 + i;
        return k;
    }

    /// <summary>Needs Ctrl, Alt or Win: a plain key would stop working in every other program.</summary>
    public static KeyChord Parse(string text)
    {
        uint modifiers = 0, key = 0;
        foreach (var part in text.Split('+', StringSplitOptions.TrimEntries))
        {
            var modifier = Names.FirstOrDefault(n => n.Name.Equals(part, StringComparison.OrdinalIgnoreCase)).Flag;
            if (modifier != 0 && (modifiers & modifier) == 0) modifiers |= modifier;
            else if (modifier == 0 && key == 0 && Keys.TryGetValue(part, out var code)) key = code;
            else throw new DeskException("error.keysInvalid", ("value", text));
        }
        if (key == 0 || (modifiers & (Ctrl | Alt | Win)) == 0) throw new DeskException("error.keysInvalid", ("value", text));
        // Windows itself or nearly every program needs these.
        if ((modifiers, key) is (Alt, 0x73) or (Ctrl | Alt, 0x2E) or (Ctrl, 'C') or (Ctrl, 'V') or (Ctrl, 'X') or (Ctrl, 'Z') or (Ctrl, 'A') or (Ctrl, 'S')) throw new DeskException("error.keysReserved", ("value", new KeyChord(modifiers, key).ToString()));
        return new(modifiers, key);
    }

    public override string ToString()
    {
        var (modifiers, key) = this;
        return string.Join("+", Names.Where(n => (modifiers & n.Flag) != 0).Select(n => n.Name).Append(Keys.FirstOrDefault(k => k.Value == key).Key));
    }
}
