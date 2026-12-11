using UnityEngine;

/// <summary>El dueño del efecto gana monedas (sin animación desde la pila de Loot).</summary>
[CreateAssetMenu(fileName = "RoomGainCoinsEffect", menuName = "Four Souls/Effects/Room - Gain Coins")]
public class RoomGainCoinsEffect : CardEffect
{
    public int coinAmount = 1;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.ChangePlayerCoins(player, coinAmount);
    }

    public override string GetDescription() => coinAmount >= 0 ? $"+{coinAmount}¢" : $"{coinAmount}¢";
}
