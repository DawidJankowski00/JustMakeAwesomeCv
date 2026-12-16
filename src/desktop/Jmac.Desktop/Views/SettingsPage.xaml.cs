using Jmac.Desktop.Core.ViewModels;

namespace Jmac.Desktop.Views;

public partial class SettingsPage : ContentPage
{
    private readonly SettingsViewModel _model;
    private readonly PartVersionsViewModel _parts;

    public SettingsPage(SettingsViewModel model, PartVersionsViewModel parts)
    {
        InitializeComponent();
        BindingContext = _model = model;
        PartVersions.BindingContext = _parts = parts;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        _model.LoadCommand.Execute(null);
        _parts.LoadCommand.Execute(null);
    }

    /// <summary>Narrower than this, the list of the sections stands above the section instead of next to it.</summary>
    private const double WideFrom = 640;

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (width <= 0)
        {
            return;
        }

        var wide = width >= WideFrom;
        Grid.SetRowSpan(SectionList, wide ? 2 : 1);
        Grid.SetColumnSpan(SectionList, wide ? 1 : 2);
        Grid.SetRow(SectionScroll, wide ? 1 : 2);
        Grid.SetRowSpan(SectionScroll, wide ? 2 : 1);
        Grid.SetColumn(SectionScroll, wide ? 1 : 0);
        Grid.SetColumnSpan(SectionScroll, wide ? 1 : 2);
    }

    /// <summary>A section starts at its top, wherever the previous one was scrolled to.</summary>
    private async void OnSectionClicked(object? sender, EventArgs e) => await SectionScroll.ScrollToAsync(0, 0, animated: false);

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _model.Dispose();
    }
}
