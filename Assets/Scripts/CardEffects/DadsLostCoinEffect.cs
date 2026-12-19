using UnityEngine;

/// <summary>Dad's Lost Coin: cuando un jugador fuera a tirar un 1, su dueño puede forzarlo a re-tirarlo.</summary>
[CreateAssetMenu(fileName = "DadsLostCoinEffect", menuName = "Four Souls/Effects/Dad's Lost Coin - Force Reroll")]
public class DadsLostCoinEffect : CardEffect
{
    public override bool CanTriggerWith(GameManager gameManager, PlayerData owner, TriggerContext ctx) => ctx != null && ctx.roller != null;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.BeginDadsLostCoin(player, card);
    }

    public override string GetDescription() => "Puedes forzar a re-tirar el 1";
}
