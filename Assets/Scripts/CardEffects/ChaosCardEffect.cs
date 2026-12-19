using UnityEngine;

[CreateAssetMenu(fileName = "ChaosCardEffect", menuName = "Four Souls/Effects/Chaos Card")]
public class ChaosCardEffect : CardEffect
{
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.BeginChaosCard(player, card);
    }

    public override string GetDescription() => "Destruye esto. Si lo haces, elige uno: mata a un jugador o monstruo; destruye un objeto o un alma";
}
