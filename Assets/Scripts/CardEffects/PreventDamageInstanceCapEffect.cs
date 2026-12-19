using UnityEngine;

/// <summary>
/// Guppy's Paw: elige un jugador; previene la próxima instancia de hasta 'cap' de daño que fuera a recibir este turno.
/// </summary>
[CreateAssetMenu(fileName = "PreventDamageInstanceCapEffect", menuName = "Four Souls/Effects/Prevent Damage Instance (up to N)")]
public class PreventDamageInstanceCapEffect : CardEffect
{
    public int cap = 2;
    [Tooltip("The Hierophant: también puede elegir un monstruo")]
    public bool allowMonsters = false;

    public override bool RequiresTarget => true;
    public override TargetType[] AllowedTargets => allowMonsters ? new[] { TargetType.Player, TargetType.Monster } : new[] { TargetType.Player };

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null) return;
        if (target != null && target.targetType == TargetType.Monster && target.targetMonsterCard != null)
        {
            target.targetMonsterCard.damageInstanceCap = Mathf.Max(target.targetMonsterCard.damageInstanceCap, cap);
            return;
        }
        var who = target != null && target.targetPlayer != null ? target.targetPlayer : player;
        gameManager.AddDamageInstanceCap(who, cap);
    }

    public override string GetDescription() => $"Previene la próxima instancia de hasta {cap} de daño este turno";
}
