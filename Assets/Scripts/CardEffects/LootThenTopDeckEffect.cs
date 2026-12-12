using UnityEngine;

/// <summary>Lootea 1, luego pon una carta de tu mano sobre la cima del mazo de Loot</summary>
[CreateAssetMenu(fileName = "LootThenTopDeckEffect", menuName = "Four Souls/Effects/Eternal - Incubus Loot Then Top")]
public class LootThenTopDeckEffect : CardEffect
{

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.BeginLootThenTopDeck(player);
    }

    public override string GetDescription() => "Lootea 1, luego pon una carta de tu mano sobre la cima del mazo de Loot";
}
