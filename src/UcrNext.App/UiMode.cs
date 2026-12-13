using System.Windows;

namespace UcrNext.App;

/// <summary>
/// Simple or Advanced: which parts of the editor are shown. One shared instance, so any part of the
/// window (including list rows) can bind to it with <c>{Binding AdvancedVisibility, Source={x:Static local:UiMode.Current}}</c>.
/// </summary>
public sealed class UiMode : Observable
{
    public static UiMode Current { get; } = new();

    private bool _advanced;

    /// <summary>True = every option is shown; false = Simple mode.</summary>
    public bool Advanced
    {
        get => _advanced;
        set
        {
            if (!Set(ref _advanced, value)) return;
            Raise(nameof(Simple)); Raise(nameof(AdvancedVisibility)); Raise(nameof(SimpleVisibility));
        }
    }

    public bool Simple => !_advanced;
    public Visibility AdvancedVisibility => _advanced ? Visibility.Visible : Visibility.Collapsed;
    public Visibility SimpleVisibility => _advanced ? Visibility.Collapsed : Visibility.Visible;
}
