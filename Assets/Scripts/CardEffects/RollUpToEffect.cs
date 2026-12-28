using UnityEngine;

/// <summary>Mini Mush (resta hasta 2 de una tirada) / Lucky Foot (añade hasta 2 a una tirada que no sea de ataque): se elige cuánto.</summary>
[CreateAssetMenu(fileName = "RollUpToEffect", menuName = "Four Souls/Effects/Roll Up To N")]
public class RollUpToEffect : RollModifierEffect
{
    [Tooltip("+1 suma, -1 resta")]
    public int sign = 1;
    public int max = 2;
    [Tooltip("Solo tiradas que NO sean de ataque (Lucky Foot)")]
    public bool nonAttackOnly = false;
    [Tooltip("Solo tiradas de ataque (20/20)")]
    public bool attackOnly = false;

    public override bool CanPlayNow(GameManager gameManager) => gameManager != null && gameManager.HasRollToModify(nonAttackOnly, attackOnly);

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null || gameManager.Chain.CurrentLink == null) return;
        gameManager.BeginRollUpTo(player, sign, max, nonAttackOnly, attackOnly);
    }

    protected override void ApplyToRoll(GameManager gameManager) { }

    public override string GetDescription() => attackOnly ? $"Añade hasta {max} a una tirada de ataque" : sign > 0 ? $"Añade hasta {max} a una tirada" : $"Resta hasta {max} de una tirada";
}
