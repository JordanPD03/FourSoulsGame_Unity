using UnityEngine;

/// <summary>Decoy: intercambia esto con un objeto no eterno que otro jugador controle.</summary>
[CreateAssetMenu(fileName = "DecoyEffect", menuName = "Four Souls/Effects/Decoy - Swap With Other Player Item")]
public class DecoyEffect : CardEffect
{
    public override bool CanPlayNow(GameManager gameManager, PlayerData owner) => gameManager != null && gameManager.HasDecoyTarget(owner);

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.BeginDecoy(player, card);
    }

    public override string GetDescription() => "Intercambia esto con un objeto no eterno de otro jugador";
}
