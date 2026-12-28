using UnityEngine;

/// <summary>Trinket (The Left Hand): "puedes recargar un objeto": el dueño decide, uno por uno, qué objeto gastado recarga.</summary>
[CreateAssetMenu(fileName = "RechargeItemPromptEffect", menuName = "Four Souls/Effects/Trinket - Recharge An Item")]
public class RechargeItemPromptEffect : CardEffect
{
    [Tooltip("true = \"Recarga uno de los objetos que controles\"; false = \"Recarga un objeto\" (de cualquier jugador)")]
    public bool ownItemsOnly = false;
    [Tooltip("true = la carta solo se puede jugar si hay algo gastado (Lil Battery). false = es un efecto extra y la carta se juega igual (Charged Penny: gana 1¢, luego recarga)")]
    public bool requireRechargeable = true;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.BeginRechargeChoice(player, ownItemsOnly);
    }

    /// <summary>Jugada desde la mano (Lil Battery): solo si hay algún objeto gastado que recargar.</summary>
    public override bool CanPlayNow(GameManager gameManager) => !requireRechargeable || gameManager == null || gameManager.HasRechargeableItem();
    /// <summary>Como disparador (Charged Baby, The Left Hand): no entra en la cadena si no hay nada gastado que recargar.</summary>
    public override bool CanTrigger(GameManager gameManager, PlayerData owner) => gameManager == null || gameManager.HasRechargeableItem();

    public override string GetDescription() => ownItemsOnly ? "Recarga uno de los objetos que controles" : "Recarga un objeto";
}
