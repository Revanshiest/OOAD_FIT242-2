namespace GameServer.Games.Rules;

public static class GameRuleTemplates
{
    public const string CreateEmptyItem = "Item.CreateEmpty";
    public const string AssignItemType = "Item.AssignType";
    public const string SetItemPosition = "Item.SetPosition";
    public const string SetItemVelocity = "Item.SetVelocity";

    public static IReadOnlyList<string> CreateItem { get; } = Array.AsReadOnly(
        new[] { CreateEmptyItem, AssignItemType, SetItemPosition, SetItemVelocity });
}
