using UnityEngine;

/// <summary>The World: mira la mano de cada jugador, luego lootea N.</summary>
[CreateAssetMenu(fileName = "ViewAllHandsEffect", menuName = "Four Souls/Effects/Tarot - The World")]
public class ViewAllHandsEffect : CardEffect
{
    public int lootAfter = 2;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null || player == null) return;
        int n = lootAfter;
        gameManager.BeginViewAllHands(player, () => gameManager.GiveLootCards(player, n));
    }

    public override string GetDescription() => $"Mira la mano de cada jugador, luego lootea {lootAfter}";
}
