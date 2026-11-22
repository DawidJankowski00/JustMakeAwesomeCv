using Jmac.Desktop.Core.ViewModels;

namespace Jmac.Desktop.Views;

/// <summary>The command palette, opened over the current page; it closes when an entry runs.</summary>
public partial class CommandPalettePage : ContentPage
{
    private readonly CommandPaletteViewModel _model;

    public CommandPalettePage(CommandPaletteViewModel model)
    {
        InitializeComponent();
        BindingContext = _model = model;
        _model.Done += (_, _) => _ = CloseAsync();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _model.Open();
        QueryEntry.Focus();
    }

    private void OnChosen(object? sender, SelectionChangedEventArgs e)
    {
        if (e.CurrentSelection.Count > 0 && e.CurrentSelection[0] is PaletteItem item && _model.RunCommand.CanExecute(item))
        {
            _model.RunCommand.Execute(item);
        }
    }

    private void OnClose(object? sender, EventArgs e) => _ = CloseAsync();

    private Task CloseAsync() => Navigation.ModalStack.Contains(this) ? Navigation.PopModalAsync() : Task.CompletedTask;
}
