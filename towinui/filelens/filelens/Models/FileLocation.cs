namespace filelens.Models;

/// <summary>A shortcut shown in the left navigation pane.</summary>
public sealed record FileLocation(string Name, string Path, string Glyph, string Group);
