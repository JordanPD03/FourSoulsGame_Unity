using UnityEngine;

/// <summary>Descarta una carta de Loot, luego lootea 1</summary>
[CreateAssetMenu(fileName = "DiscardThenLootEffect", menuName = "Four Souls/Effects/Discard Loot Then Loot")]
public class DiscardThenLootEffect : CardEffect
{

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.BeginDiscardThenLoot(player);
    }

    public override string GetDescription() => "Descarta una carta de Loot, luego lootea 1";
}
