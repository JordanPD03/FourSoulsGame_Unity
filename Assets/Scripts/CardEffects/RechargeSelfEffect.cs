using UnityEngine;

/// <summary>Recarga este objeto</summary>
[CreateAssetMenu(fileName = "RechargeSelfEffect", menuName = "Four Souls/Effects/Recharge Self")]
public class RechargeSelfEffect : CardEffect
{

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.RechargeItemCard(player, card);
    }

    public override string GetDescription() => "Recarga este objeto";
}
