using UnityEngine;

/// <summary>
/// Soul Heart: elige un jugador; previene los próximos N puntos de daño que fuera a recibir este turno
/// (mismo escudo por puntos que Dagaz: se ve en su tablero y se pierde al final del turno).
/// </summary>
[CreateAssetMenu(fileName = "PreventDamagePointsEffect", menuName = "Four Souls/Effects/Prevent Next N Damage (Player)")]
public class PreventDamagePointsEffect : CardEffect
{
    public int amount = 1;

    public override bool RequiresTarget => true;
    public override TargetType[] AllowedTargets => new[] { TargetType.Player };

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null) return;
        var who = target != null && target.targetPlayer != null ? target.targetPlayer : player;
        gameManager.AddDamagePrevention(who, amount);
    }

    public override string GetDescription() => $"Elige un jugador: previene el próximo {amount} de daño que fuera a recibir este turno";
}
