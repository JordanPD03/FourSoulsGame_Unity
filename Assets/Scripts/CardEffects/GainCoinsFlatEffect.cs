using UnityEngine;

/// <summary>El dueño del efecto gana N monedas directamente (sin esperar a una carta de Loot que vuele al descarte). Para efectos de monstruos/triggers.</summary>
[CreateAssetMenu(fileName = "GainCoinsFlatEffect", menuName = "Four Souls/Effects/Gain Coins (flat)")]
public class GainCoinsFlatEffect : CardEffect
{
    public int amount = 1;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.ChangePlayerCoins(player, amount);
    }

    public override string GetDescription() => $"Gana {amount}¢";
}
