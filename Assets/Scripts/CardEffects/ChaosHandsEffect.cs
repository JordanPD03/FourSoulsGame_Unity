using UnityEngine;

[CreateAssetMenu(fileName = "ChaosHandsEffect", menuName = "Four Souls/Effects/Chaos - Pass Hands Left")]
public class ChaosHandsEffect : CardEffect
{
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null) return;
        gameManager.BeginChaosHands();
    }

    public override string GetDescription() => "Cada jugador le da su mano al jugador de su izquierda";
}
