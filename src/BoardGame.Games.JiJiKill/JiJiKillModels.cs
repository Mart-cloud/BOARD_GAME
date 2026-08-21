namespace BoardGame.Games.JiJiKill;

public enum SchoolSuit
{
    Hearts,
    Diamonds,
    Clubs,
    Spades
}

public enum SchoolCardCategory
{
    Basic,
    Knowledge,
    DelayedKnowledge,
    Equipment,
    Event
}

public enum EquipmentSlot
{
    Dormitory,
    Book,
    TeachingBuilding,
    Clothing,
    Transport
}

public enum SchoolCardKind
{
    RollCall,
    Attendance,
    Capsule,
    Class,
    Scholarship,
    SurpriseInspection,
    OpenBookExam,
    MidtermExam,
    BroadcastExercise,
    EarlyClass,
    FinalExam,
    FailureWarning,
    Homework,
    OrdinaryDormitory,
    BunkBedDesk,
    ClothesPole,
    StudyDesk,
    FoldingChair,
    Balcony,
    OxfordDictionary,
    ExamWorkbook,
    CheatSheet,
    MistakeNotebook,
    StudentUnionCard,
    AirConditionedClassroom,
    AccessControl,
    MosquitoNet,
    ConvenienceStore,
    SchoolUniform,
    DownJacket,
    BlackStockings,
    Pajamas,
    Bicycle,
    ElectricBike,
    SchoolBus,
    PrivateCar,
    CafeteriaBonus,
    PowerOutage,
    ClubRecruitment,
    PrincipalInspection,
    Combo
}

public enum SchoolRole
{
    Principal,
    Monitor,
    Truant,
    Grinder
}

public enum SchoolPhase
{
    CharacterSelection,
    Preparation,
    Judgment,
    Draw,
    Action,
    Discard,
    Finished
}

public enum SchoolPromptKind
{
    Attendance,
    RollCallAfterAttendance,
    CheatSheetChoice,
    ConfiscateChoice,
    ComboChoice,
    DuelAttendance,
    DyingRescue,
    Discard,
    OpenBookPick,
    HomeworkChoice,
    DrawChoice,
    PaperExchange
}

public sealed record SchoolCard(
    string Id,
    SchoolCardKind Kind,
    string Name,
    SchoolSuit Suit,
    int Rank,
    SchoolCardCategory Category,
    string Description,
    EquipmentSlot? EquipmentSlot = null,
    int AttackRange = 1)
{
    public bool IsRed => Suit is SchoolSuit.Hearts or SchoolSuit.Diamonds;
    public bool IsBlack => !IsRed;
}

public sealed record CharacterDefinition(
    string Id,
    string Name,
    string Gender,
    string Archetype,
    int InitialGpa,
    IReadOnlyList<string> Skills);

public sealed class SchoolPlayer
{
    public required string PlayerId { get; init; }
    public required string Name { get; set; }
    public int SeatIndex { get; set; }
    public SchoolRole Role { get; set; }
    public bool RoleRevealed { get; set; }
    public string? CharacterId { get; set; }
    public List<string> CharacterOptions { get; set; } = [];
    public int Gpa { get; set; }
    public int MaxGpa { get; set; }
    public bool Alive { get; set; } = true;
    public List<SchoolCard> Hand { get; set; } = [];
    public Dictionary<EquipmentSlot, SchoolCard> Equipment { get; set; } = [];
    public List<SchoolCard> DelayedCards { get; set; } = [];
    public List<SchoolCard> SchoolBusCards { get; set; } = [];
    public int HandLimitBonus { get; set; }
    public int RollCallsUsedThisTurn { get; set; }
    public int DamageTakenThisTurn { get; set; }
    public int DamageDealt { get; set; }
    public bool SkipActionPhase { get; set; }
    public bool SkipActionNextTurn { get; set; }
    public bool RollCallImmuneThisTurn { get; set; }
    public HashSet<string> SkillsUsedThisTurn { get; set; } = [];
    public Dictionary<string, int> SkillCounters { get; set; } = [];
    public HashSet<string> AwakenedSkills { get; set; } = [];

    public int HandLimit => Math.Max(0, Gpa + HandLimitBonus);
}

public sealed record SchoolPrompt(
    SchoolPromptKind Kind,
    string PlayerId,
    string Message,
    string? SourcePlayerId = null,
    string? TargetPlayerId = null,
    string? SourceCardId = null,
    int RequiredCount = 1,
    IReadOnlyList<string>? CandidateCardIds = null,
    IReadOnlyList<string>? CandidatePlayerIds = null);

public sealed record SchoolActionResult(
    bool Success,
    string? ErrorCode = null,
    string? Message = null,
    IReadOnlyList<string>? Events = null)
{
    public static SchoolActionResult Fail(string code, string message) =>
        new(false, code, message);

    public static SchoolActionResult Ok(params string[] events) =>
        new(true, Events: events);
}

public sealed record SchoolWinner(
    string Faction,
    IReadOnlyList<string> PlayerIds,
    string Reason);
