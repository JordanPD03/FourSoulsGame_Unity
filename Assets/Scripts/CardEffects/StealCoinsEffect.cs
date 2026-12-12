using UnityEngine;

/// <summary>Roba monedas de otro jugador</summary>
[CreateAssetMenu(fileName = "StealCoinsEffect", menuName = "Four Souls/Effects/Steal Coins From Player")]
public class StealCoinsEffect : CardEffect
{
    public int amount = 1;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.BeginStealCoins(player, amount);
    }

    public override string GetDescription() => "Roba monedas de otro jugador";
}
