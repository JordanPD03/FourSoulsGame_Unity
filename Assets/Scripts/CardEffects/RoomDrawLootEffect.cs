using UnityEngine;

/// <summary>El dueño del efecto lootea N cartas.</summary>
[CreateAssetMenu(fileName = "RoomDrawLootEffect", menuName = "Four Souls/Effects/Room - Draw Loot")]
public class RoomDrawLootEffect : CardEffect
{
    public int cardCount = 1;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.GiveLootCards(player, cardCount);
    }

    public override string GetDescription() => $"Lootea {cardCount}";
}
