using UnityEngine;

/// <summary>9 Volt: al final de tu turno, puedes recargar hasta N objetos que controles (uno por uno; clic derecho: ninguno más).</summary>
[CreateAssetMenu(fileName = "NineVoltEffect", menuName = "Four Souls/Effects/9 Volt - Recharge Up To N Own Items")]
public class NineVoltEffect : CardEffect
{
    public int count = 2;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.BeginRechargeOwnUpTo(player, Mathf.Max(1, count));
    }

    /// <summary>Sin objetos propios gastados no entra en la cadena.</summary>
    public override bool CanTrigger(GameManager gameManager, PlayerData owner) => gameManager != null && gameManager.HasOwnSpentItem(owner);

    public override string GetDescription() => $"Puedes recargar hasta {count} objetos que controles";
}
