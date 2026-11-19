namespace Jmac.Modules.Offers.Domain;

public enum WorkMode : byte
{
    Unknown = 0,
    Remote = 1,
    Hybrid = 2,
    OnSite = 3,
}

public enum SalaryPeriod : byte
{
    Month = 1,
    Hour = 2,
    Day = 3,
    Year = 4,
}

/// <summary>Where a change came from (stage history, file uploads).</summary>
public enum ChangeSource : byte
{
    Api = 0,
    Web = 1,
    Desktop = 2,
    Extension = 3,
    Mcp = 4,
    Import = 5,
}

/// <summary>Kind of an offer folder; custom folders are user-defined.</summary>
public enum FolderKind : byte
{
    Custom = 0,
    Cv = 1,
    RecruitmentTask = 2,
    Correspondence = 3,
    Notes = 4,
    Other = 5,
}
