using UnityEngine;

/// <summary>
/// Yum Heart: elige un jugador o monstruo; previene la próxima instancia de daño que fuera a recibir
/// en este turno (el escudo se pierde al final del turno si no se consumió).
/// </summary>
[CreateAssetMenu(fileName = "PreventNextDamageEffect", menuName = "Four Souls/Effects/Prevent Next Damage")]
public class PreventNextDamageEffect : CardEffect
{
    public override bool RequiresTarget => true;

    public override TargetType[] AllowedTargets => new[] { TargetType.Player, TargetType.Monster };

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null || target == null || target.targetType == TargetType.None)
        {
            Debug.LogWarning("[PreventNextDamageEffect] Sin objetivo o GameManager");
            return;
        }
        gameManager.ApplyDamageShield(target);
    }

    public override string GetDescription()
    {
        return "Previene la próxima instancia de daño a un jugador o monstruo este turno";
    }
}
