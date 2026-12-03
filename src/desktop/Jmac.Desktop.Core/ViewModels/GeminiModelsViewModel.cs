using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Jmac.Desktop.Core.Ai;
using Jmac.Desktop.Core.Resources;
using Jmac.Desktop.Core.Users;

namespace Jmac.Desktop.Core.ViewModels;

/// <summary>One AI feature with the models it can use; choosing one saves it at once.</summary>
public sealed partial class GeminiModelRow(string feature, string label, Func<GeminiModelRow, string?, Task> choose) : ObservableObject
{
    private bool _showing;

    public string Feature { get; } = feature;

    public string Label { get; } = label;

    /// <summary>The default first ("Default (model)", value null), then the models of the key.</summary>
    public ObservableCollection<Choice<string?>> Choices { get; } = [];

    [ObservableProperty]
    public partial Choice<string?>? Selected { get; set; }

    /// <summary>The save started by the last choice (the picker does not wait for it).</summary>
    internal Task Pending { get; private set; } = Task.CompletedTask;

    /// <summary>The value saved in the API (null: the default).</summary>
    public string? Saved { get; private set; }

    internal void Show(IEnumerable<Choice<string?>> choices, string? saved)
    {
        _showing = true;
        try
        {
            Choices.Clear();
            foreach (var choice in choices)
            {
                Choices.Add(choice);
            }

            Saved = saved;
            Selected = Choices.FirstOrDefault(choice => choice.Value == saved) ?? Choices.FirstOrDefault();
        }
        finally
        {
            _showing = false;
        }
    }

    partial void OnSelectedChanged(Choice<string?>? value)
    {
        if (!_showing && value is not null && value.Value != Saved)
        {
            Pending = choose(this, value.Value);
        }
    }
}

/// <summary>
/// The Gemini model of each AI feature (Settings → AI): the default is chosen until the user picks a model that
/// Gemini lists for the key.
/// </summary>
public sealed partial class GeminiModelsViewModel(IGeminiModelClient client) : ObservableObject
{
    public ObservableCollection<GeminiModelRow> Rows { get; } = [];

    [ObservableProperty]
    public partial string? Status { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    public partial bool IsBusy { get; set; }

    /// <summary>Whether a feature uses a model other than the default (the note about unchecked models).</summary>
    [ObservableProperty]
    public partial bool HasChosenModel { get; set; }

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        IsBusy = true;
        try
        {
            Show(await client.GetModelsAsync(cancellationToken));
        }
        catch (Exception exception) when (exception is ApiUnavailableException or SessionExpiredException or ApiRejectedException)
        {
            Status = Texts.Get("ai.gemini.unavailable");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanRefresh() => !IsBusy;

    internal async Task ChooseAsync(GeminiModelRow row, string? model)
    {
        IsBusy = true;
        try
        {
            Show(await client.ChooseModelAsync(row.Feature, model, CancellationToken.None));
            Status = Texts.Format("ai.models.saved", row.Label, row.Selected?.Label ?? string.Empty);
        }
        catch (ApiRejectedException rejected)
        {
            var refused = Texts.Get(rejected.Code == "unknown_ai_model" ? "ai.models.unknown" : "ai.models.notListed");
            await ReloadAfterFailureAsync();
            Status = refused;
        }
        catch (Exception exception) when (exception is ApiUnavailableException or SessionExpiredException)
        {
            await ReloadAfterFailureAsync();
            Status = Texts.Get("ai.gemini.unavailable");
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Shows what the API has again, so the picker does not show a choice that was not saved.</summary>
    private async Task ReloadAfterFailureAsync()
    {
        try
        {
            Show(await client.GetModelsAsync(CancellationToken.None));
        }
        catch (Exception exception) when (exception is ApiUnavailableException or SessionExpiredException or ApiRejectedException)
        {
            foreach (var row in Rows)
            {
                row.Show([.. row.Choices], row.Saved);
            }
        }
    }

    private void Show(GeminiModelsState state)
    {
        var available = state.Available
            .Select(model => new Choice<string?>(
                model.Id,
                string.Equals(model.DisplayName, model.Id, StringComparison.Ordinal) ? model.Id : $"{model.DisplayName} ({model.Id})"))
            .ToList();
        foreach (var feature in state.Features)
        {
            var row = Rows.FirstOrDefault(existing => existing.Feature == feature.Feature);
            if (row is null)
            {
                row = new GeminiModelRow(feature.Feature, Texts.Get($"ai.models.feature.{feature.Feature}"), ChooseAsync);
                Rows.Add(row);
            }

            List<Choice<string?>> choices = [new(null, Texts.Format("ai.models.default", feature.DefaultModel)), .. available];

            // A chosen model stays visible when the list cannot be read now.
            if (feature.ChosenModel is { } chosen && !choices.Any(choice => choice.Value == chosen))
            {
                choices.Add(new Choice<string?>(chosen, chosen));
            }

            row.Show(choices, feature.ChosenModel);
        }

        HasChosenModel = state.Features.Any(feature => feature.ChosenModel is not null);
        Status = state.Status switch
        {
            GeminiKeyTestState.Ok => null,
            GeminiKeyTestState.NotConfigured => Texts.Get("ai.models.needKey"),
            _ => Texts.Format("ai.models.listFailed", Texts.Get($"ai.gemini.test.{state.Status}")),
        };
    }
}
