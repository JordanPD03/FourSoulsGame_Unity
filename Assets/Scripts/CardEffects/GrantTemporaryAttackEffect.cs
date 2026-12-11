using UnityEngine;

/// <summary>
/// Efecto que da un bonus de ataque temporal (hasta el final del turno actual) a un jugador
/// o monstruo elegido. Usado por objetos activos como Blood Lust.
/// </summary>
[CreateAssetMenu(fileName = "GrantTemporaryAttackEffect", menuName = "Four Souls/Effects/Grant Temporary Attack")]
public class GrantTemporaryAttackEffect : CardEffect
{
    [Header("Grant Temporary Attack Settings")]
    [Tooltip("Cantidad de ataque a otorgar (temporal, hasta el final del turno)")]
    public int attackAmount = 1;

    public override bool RequiresTarget => true;

    public override TargetType[] AllowedTargets => new[] { TargetType.Player, TargetType.Monster };

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null)
        {
            Debug.LogWarning("GrantTemporaryAttackEffect: player o gameManager es null");
            return;
        }

        if (target == null || target.targetType == TargetType.None)
        {
            Debug.LogWarning("[GrantTemporaryAttackEffect] No se proporcionó objetivo");
            return;
        }

        gameManager.ApplyTemporaryAttackBuff(target, attackAmount);
    }

    public override string GetDescription()
    {
        return $"+{attackAmount} de ataque hasta el final del turno";
    }
}
