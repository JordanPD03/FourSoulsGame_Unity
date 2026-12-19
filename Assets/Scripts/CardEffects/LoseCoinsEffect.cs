using UnityEngine;

/// <summary>El dueño del efecto pierde N monedas (Curse of Greed).</summary>
[CreateAssetMenu(fileName = "LoseCoinsEffect", menuName = "Four Souls/Effects/Lose Coins")]
public class LoseCoinsEffect : CardEffect
{
    public int amount = 1;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.ChangePlayerCoins(player, -amount);
    }

    /// <summary>Sin monedas no hay nada que perder: el disparador (Curse of Greed) no entra en la cadena.</summary>
    public override bool CanTrigger(GameManager gameManager, PlayerData owner) => owner != null && owner.coins > 0;

    public override string GetDescription() => $"Pierde {amount}¢";
}
