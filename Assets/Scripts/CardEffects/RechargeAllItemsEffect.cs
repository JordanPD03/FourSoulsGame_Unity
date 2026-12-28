using UnityEngine;

/// <summary>Mega Battery: elige un jugador; recarga cada objeto que controla.</summary>
[CreateAssetMenu(fileName = "RechargeAllItemsEffect", menuName = "Four Souls/Effects/Recharge All Items Of Player")]
public class RechargeAllItemsEffect : CardEffect
{
    [Tooltip("true = \"recarga cada objeto que controles\" (Pills!): sin elegir jugador")]
    public bool selfOnly = false;
    public override bool RequiresTarget => !selfOnly;
    public override TargetType[] AllowedTargets => new[] { TargetType.Player };

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        var owner = selfOnly ? player : target?.targetPlayer;
        if (gameManager == null || owner == null) return;
        foreach (var item in owner.activeItems.ToArray())
            if (item != null && !item.isPassive && !item.isReady && item.cardType != CardType.Soul) gameManager.RechargeItemCard(owner, item);
    }

    public override bool CanPlayNow(GameManager gameManager) => gameManager == null || gameManager.HasRechargeableItem();

    public override string GetDescription() => "Elige un jugador: recarga cada objeto que controle";
}
