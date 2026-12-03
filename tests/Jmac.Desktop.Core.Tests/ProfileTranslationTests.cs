using Jmac.Desktop.Core.Profile;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Core.ViewModels;

namespace Jmac.Desktop.Core.Tests;

/// <summary>Answers like the API: a translation per text, or none with what it changed.</summary>
internal sealed class FakeTranslator : IProfileTranslator
{
    public List<IReadOnlyList<TextToTranslate>> Asked { get; } = [];

    public Func<TextToTranslate, TextProposal> Answer { get; set; } = text => new TextProposal(text.Key, $"[{text.From}→] {text.Text}", [], []);

    public Exception? Failure { get; set; }

    /// <summary>Runs while the request is on its way (the user types meanwhile).</summary>
    public Action? Meanwhile { get; set; }

    public Task<IReadOnlyList<TextProposal>> TranslateAsync(IReadOnlyList<TextToTranslate> texts, CancellationToken cancellationToken)
    {
        Asked.Add(texts);
        Meanwhile?.Invoke();
        return Failure is { } failure ? Task.FromException<IReadOnlyList<TextProposal>>(failure) : Task.FromResult<IReadOnlyList<TextProposal>>([.. texts.Select(Answer)]);
    }
}

public sealed class ProfileTranslationTests : IDisposable
{
    private readonly UiCulture _culture = new("en-US");
    private readonly FakeTranslator _translator = new();

    public void Dispose() => _culture.Dispose();

    private static ProfileEntry Position(params EntryItem[] bullets) =>
        new(EntryKind.Experiences, Guid.CreateVersion7(), 0, new Dictionary<string, string> { ["role"] = "Developer", ["company"] = "Acme" }, false, bullets);

    private static EntryItem Bullet(string? pl, string? en) => new(Guid.CreateVersion7(), pl, en, ElementKind.Feature);

    [Fact]
    public async Task The_empty_language_of_a_text_is_proposed_into_the_form_and_nothing_else_changes()
    {
        var position = Position(Bullet("Skróciłem budowanie o 50%", null), Bullet("Migracja", "Migration"), Bullet(null, "Wrote the tests"));
        var form = new EntryEditorViewModel(EntryKind.Experiences, position, translator: _translator);

        Assert.Equal([(false, true), (false, false), (true, false)], form.Items.Select(item => (item.CanProposePl, item.CanProposeEn)));
        Assert.Equal((2, true, "Fill in the missing languages (2)"), (form.MissingCount, form.HasManyMissing, form.FillAllText));

        await form.ProposeEnCommand.ExecuteAsync(form.Items[0]);

        Assert.Equal("[pl→] Skróciłem budowanie o 50%", form.Items[0].TextEn);
        Assert.Equal("Proposed by AI from the other language. Check it before you save.", form.Items[0].NoteEn);
        Assert.Equal(new TextToTranslate("i:0:pl", "pl", "Skróciłem budowanie o 50%"), Assert.Single(Assert.Single(_translator.Asked)));
        Assert.Equal("Proposals: 1 of 1. Nothing is saved until you save.", form.TranslateStatus);
        Assert.Equal((false, false), (form.Items[0].CanProposePl, form.Items[0].CanProposeEn));
        Assert.Equal("Wrote the tests", form.Items[2].TextEn);
        Assert.Equal(string.Empty, form.Items[2].TextPl);
        Assert.True(form.IsChanged);
    }

    [Fact]
    public async Task Fill_in_asks_once_for_every_text_and_a_refused_one_says_what_changed()
    {
        var project = new ProfileEntry(
            EntryKind.Projects, Guid.CreateVersion7(), 0, new Dictionary<string, string> { ["name"] = "Budget", ["descriptionEn"] = "Splits bills" }, false,
            [Bullet("Używa Dockera 24", null)]);
        _translator.Answer = text => text.From == "pl"
            ? new TextProposal(text.Key, null, ["24"], ["25"])
            : new TextProposal(text.Key, "Dzieli rachunki", [], []);
        var form = new EntryEditorViewModel(EntryKind.Projects, project, translator: _translator);
        Assert.True(form.Fields.Single(f => f.Spec.Name == "descriptionPl").CanPropose);

        await form.ProposeMissingCommand.ExecuteAsync(null);

        Assert.Equal(2, Assert.Single(_translator.Asked).Count);
        Assert.Equal("Dzieli rachunki", form.Fields.Single(f => f.Spec.Name == "descriptionPl").Text);
        Assert.Equal(string.Empty, form.Items[0].TextEn);
        Assert.Equal("No proposal: the translation changed 24, 25. Write it yourself or try again.", form.Items[0].NoteEn);
        Assert.Equal("Proposals: 1 of 2. Nothing is saved until you save.", form.TranslateStatus);
    }

    [Fact]
    public async Task A_text_typed_while_waiting_is_kept_and_without_ai_the_form_says_what_to_set_up()
    {
        var form = new EntryEditorViewModel(EntryKind.Experiences, Position(Bullet("Napisałem testy", null)), translator: _translator);
        _translator.Meanwhile = () => form.Items[0].TextEn = "Wrote the tests myself";

        await form.ProposeEnCommand.ExecuteAsync(form.Items[0]);
        Assert.Equal("Wrote the tests myself", form.Items[0].TextEn);

        form.Items[0].TextEn = string.Empty;
        _translator.Meanwhile = null;
        _translator.Failure = new ApiRejectedException(ProfileTranslation.NotConfigured, "No AI.");
        await form.ProposeEnCommand.ExecuteAsync(form.Items[0]);
        Assert.StartsWith("AI is not set up: save your Gemini API key in Settings → AI", form.TranslateStatus, StringComparison.Ordinal);
        Assert.Equal(string.Empty, form.Items[0].TextEn);
        Assert.True(form.Items[0].CanProposeEn);

        // Without a translator nothing is offered.
        var plain = new EntryEditorViewModel(EntryKind.Experiences, Position(Bullet("Napisałem testy", null)));
        Assert.Equal((false, 0), (plain.Items[0].CanProposeEn, plain.MissingCount));
    }

    [Fact]
    public async Task The_missing_languages_of_the_library_are_proposed_and_only_the_chosen_are_saved_into_empty_texts()
    {
        var server = new FakeProfileServer();
        var position = Position(Bullet("Napisałem testy", null), Bullet("Wdrożyłem", null));
        server.Entries.Add(position);
        var project = server.Add(EntryKind.Projects, ("name", "Budget"), ("descriptionEn", "Splits bills"));
        server.Add(EntryKind.Projects, ("name", "Done"), ("descriptionPl", "Gotowe"), ("descriptionEn", "Done"));
        var editor = new ProfileEditor(server);
        var model = new MissingLanguagesViewModel(editor, _translator);
        var saved = 0;
        model.Saved += (_, _) => saved++;

        model.Show(await editor.GetAsync(CancellationToken.None));
        Assert.Equal((3, true), (model.MissingCount, model.CanStart));
        await model.StartCommand.ExecuteAsync(null);

        Assert.Equal(
            ["Developer — Acme — Bullet 1", "Developer — Acme — Bullet 2", "Budget — Description (English)"],
            model.Rows.Select(row => row.Name));
        Assert.All(model.Rows, row => Assert.True(row.IsChosen));
        Assert.DoesNotContain(server.Calls, call => call.StartsWith("save", StringComparison.Ordinal));

        model.Rows[0].Proposal = "Wrote the tests";
        model.Rows[2].IsChosen = false;
        // Bullet 2 got its English in the web app meanwhile: it stays as it is.
        server.Change(position.Id!.Value, entry => entry with { Items = [entry.Items[0], entry.Items[1] with { TextEn = "Deployed it" }] });
        await model.SaveCommand.ExecuteAsync(null);

        Assert.Equal(["Wrote the tests", "Deployed it"], server.Get(position.Id.Value).Items.Select(item => item.TextEn));
        Assert.Null(server.Get(project.Id!.Value).Field("descriptionPl"));
        Assert.Equal(("Saved in 1 entries.", false, 1), (model.Status, model.IsReviewing, saved));
    }

    [Fact]
    public async Task The_list_says_why_the_ai_could_not_be_asked()
    {
        var server = new FakeProfileServer();
        server.Entries.Add(Position(Bullet("Napisałem testy", null)));
        var model = new MissingLanguagesViewModel(new ProfileEditor(server), _translator);
        _translator.Failure = new ApiUnavailableException("Busy.");

        await model.StartCommand.ExecuteAsync(null);

        Assert.Equal("The AI is busy or the daily limit is reached. Try later.", model.Status);
        Assert.Empty(model.Rows);
    }
}
