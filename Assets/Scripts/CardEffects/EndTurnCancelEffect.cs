using UnityEngine;

/// <summary>The Fool: termina el turno y cancela todo lo que no se haya resuelto.</summary>
[CreateAssetMenu(fileName = "EndTurnCancelEffect", menuName = "Four Souls/Effects/End Turn And Cancel Everything")]
public class EndTurnCancelEffect : CardEffect
{
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null) return;
        gameManager.CancelEverythingAndEndTurn(gameManager.GetCurrentPlayer());
    }

    public override string GetDescription() => "Termina el turno; cancela todo lo que no se haya resuelto";
}
