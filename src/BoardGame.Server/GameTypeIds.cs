namespace BoardGame.Server;

public static class GameTypeIds
{
    public const string Uno = "uno";
    public const string Gomoku = "gomoku";
    public const string FightTheLandlord = "fight-the-landlord";
    public const string WhoIsBullKing = "who-is-bull-king";
    public const string JiJiKill = "jiji-kill";

    public static string? GetRoute(string gameTypeId) => gameTypeId switch
    {
        Uno => "/uno",
        Gomoku => "/gomoku",
        FightTheLandlord => "/fight-the-landlord",
        WhoIsBullKing => "/who-is-bull-king",
        JiJiKill => "/jiji-kill",
        _ => null
    };
}
