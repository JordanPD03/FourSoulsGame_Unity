using UnityEngine;

/// <summary>Recarga este objeto</summary>
[CreateAssetMenu(fileName = "RechargeSelfEffect", menuName = "Four Souls/Effects/Recharge Self")]
public class RechargeSelfEffect : CardEffect
{

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.RechargeSelf(player, card); // también Spindown Dice (solo su propio efecto lo recarga)
    }

    public override string GetDescription() => "Recarga este objeto";
}
