using UnityEngine;

[CreateAssetMenu(fileName = "DamageEachOtherPlayerEffect", menuName = "Four Souls/Effects/Damage Each Other Player")]
public class DamageEachOtherPlayerEffect : CardEffect
{
    public int amount = 1;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.DamageEachOtherPlayer(player, amount);
    }

    public override string GetDescription() => $"Cada otro jugador recibe {amount} de daño";
}
