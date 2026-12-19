using UnityEngine;

/// <summary>Eden's Blessing: si su dueño tiene 0¢, gana N¢.</summary>
[CreateAssetMenu(fileName = "GainCoinsIfBrokeEffect", menuName = "Four Souls/Effects/Gain Coins If 0")]
public class GainCoinsIfBrokeEffect : CardEffect
{
    public int coinAmount = 6;

    public override bool CanTrigger(GameManager gameManager, PlayerData owner) => owner != null && owner.coins == 0;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null || player.coins != 0) return;
        gameManager.ChangePlayerCoins(player, coinAmount);
    }

    public override string GetDescription() => $"Si tienes 0¢, gana {coinAmount}¢";
}
