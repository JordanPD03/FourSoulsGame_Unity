using UnityEngine;

/// <summary>Plan C: destruye esto. Si lo haces, mata a un monstruo. Al final del turno, mata a todos los jugadores.</summary>
[CreateAssetMenu(fileName = "PlanCEffect", menuName = "Four Souls/Effects/Plan C")]
public class PlanCEffect : CardEffect
{
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.BeginPlanC(player, card);
    }

    public override string GetDescription() => "Destruye esto: mata a un monstruo; al final del turno mueren todos los jugadores";
}
