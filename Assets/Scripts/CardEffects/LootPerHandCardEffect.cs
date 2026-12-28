using UnityEngine;

/// <summary>Jera: lootea X, donde X es el número de cartas de Loot en tu mano (se cuenta al resolverse, sin la propia Jera).</summary>
[CreateAssetMenu(fileName = "LootPerHandCardEffect", menuName = "Four Souls/Effects/Loot X (Loot cards in hand)")]
public class LootPerHandCardEffect : CardEffect
{
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        int x = gameManager.LootCardsInHand(player);
        if (x > 0) gameManager.GiveLootCards(player, x);
    }

    public override string GetDescription() => "Lootea X, donde X es el número de cartas de Loot en tu mano";
}
