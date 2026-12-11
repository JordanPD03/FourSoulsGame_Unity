using UnityEngine;

/// <summary>El dueño del efecto gana N tesoros (cima del mazo).</summary>
[CreateAssetMenu(fileName = "RoomGainTreasureEffect", menuName = "Four Souls/Effects/Room - Gain Treasure")]
public class RoomGainTreasureEffect : CardEffect
{
    public int treasureCount = 1;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        for (int i = 0; i < treasureCount; i++) gameManager.GrantTreasureToPlayer(player);
    }

    public override string GetDescription() => $"Gana {treasureCount} tesoro(s)";
}
