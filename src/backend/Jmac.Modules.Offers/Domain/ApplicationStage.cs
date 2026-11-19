namespace Jmac.Modules.Offers.Domain;

/// <summary>Recruitment stages (stable IDs; stored as <c>tinyint</c>).</summary>
public enum StageId : byte
{
    Saved = 1,
    Applied = 2,
    HrContact = 3,
    RecruitmentTask = 4,
    TechnicalInterview = 5,
    FinalStage = 6,
    JobOffer = 7,
    Rejected = 8,
    Withdrawn = 9,
}

/// <summary>
/// Dictionary row describing a stage: labels, icon, colour and ordering. Seeded by migrations; the values
/// come from Offers_administrator plus the new "Saved" stage for offers saved before applying.
/// </summary>
public sealed class ApplicationStage
{
    public static readonly IReadOnlyList<ApplicationStage> All =
    [
        new(StageId.Saved, "saved", "Zapisana", "Saved", "🔖", "#64748b", 20, isActivePipeline: false, isTerminal: false),
        new(StageId.Applied, "applied", "Złożona", "Applied", "📨", "#2563eb", 30, isActivePipeline: false, isTerminal: false),
        new(StageId.HrContact, "hr_contact", "Kontakt HR", "HR contact", "📞", "#0891b2", 40, isActivePipeline: true, isTerminal: false),
        new(StageId.RecruitmentTask, "recruitment_task", "Zadanie rekrutacyjne", "Recruitment task", "💻", "#7c3aed", 50, isActivePipeline: true, isTerminal: false),
        new(StageId.TechnicalInterview, "technical_interview", "Rozmowa techniczna", "Technical interview", "🗣️", "#c026d3", 60, isActivePipeline: true, isTerminal: false),
        new(StageId.FinalStage, "final_stage", "Etap końcowy", "Final stage", "⭐", "#d97706", 70, isActivePipeline: true, isTerminal: false),
        new(StageId.JobOffer, "job_offer", "Oferta pracy", "Job offer", "🎉", "#16a34a", 80, isActivePipeline: true, isTerminal: false),
        new(StageId.Rejected, "rejected", "Odrzucona", "Rejected", "✖", "#dc2626", 0, isActivePipeline: false, isTerminal: true),
        new(StageId.Withdrawn, "withdrawn", "Rezygnacja", "Withdrawn", "↩", "#78716c", 10, isActivePipeline: false, isTerminal: true),
    ];

    private ApplicationStage(
        StageId id, string code, string labelPl, string labelEn, string icon, string color,
        int sortPriority, bool isActivePipeline, bool isTerminal)
    {
        Id = id;
        Code = code;
        LabelPl = labelPl;
        LabelEn = labelEn;
        Icon = icon;
        Color = color;
        SortPriority = sortPriority;
        IsActivePipeline = isActivePipeline;
        IsTerminal = isTerminal;
    }

    public StageId Id { get; private init; }

    public string Code { get; private init; }

    public string LabelPl { get; private init; }

    public string LabelEn { get; private init; }

    public string Icon { get; private init; }

    public string Color { get; private init; }

    public int SortPriority { get; private init; }

    /// <summary>"In progress" filter from Offers_administrator.</summary>
    public bool IsActivePipeline { get; private init; }

    public bool IsTerminal { get; private init; }

    public static ApplicationStage Get(StageId id) => All.Single(stage => stage.Id == id);
}
