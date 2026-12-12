using UnityEngine;

/// <summary>Tira un dado y el dueño gana tantas monedas como el resultado (Holy Keeper Head: "Tira- gana X¢").</summary>
[CreateAssetMenu(fileName = "RollGainCoinsEffect", menuName = "Four Souls/Effects/Roll Gain Coins")]
public class RollGainCoinsEffect : CardEffect
{
    public int sides = 6;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.RollDice(sides, result => gameManager.ChangePlayerCoins(player, result), player);
    }

    public override string GetDescription() => "Tira: gana X¢";
}
