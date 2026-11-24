namespace Jmac.Desktop.Core.Offers;

/// <summary>
/// What the next new offer form starts with (the tray icon's "New offer from the clipboard"). It is taken once: the form
/// after that starts empty again.
/// </summary>
public sealed class NewOfferDraft
{
    private string? _text;

    public void Set(string? text) => Volatile.Write(ref _text, string.IsNullOrWhiteSpace(text) ? null : text);

    public string? Take() => Interlocked.Exchange(ref _text, null);
}
