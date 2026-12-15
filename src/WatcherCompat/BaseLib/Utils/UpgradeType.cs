namespace BaseLib.Utils;

/// <summary>
/// Matches upstream BaseLib <c>UpgradeType</c> wire values emitted by the decompiled Watcher cards:
/// <list type="bullet">
/// <item><c>None = 0</c> — keyword is always present (base and upgraded).</item>
/// <item><c>Add = 1</c> — keyword is added when the card is upgraded (Innate/Retain on upgrade).</item>
/// <item><c>Remove = 2</c> — keyword is present on the base card and removed on upgrade (Ethereal/Exhaust removed on upgrade).</item>
/// </list>
/// </summary>
public enum UpgradeType
{
	None = 0,
	Add = 1,
	Remove = 2
}
