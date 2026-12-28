using UnityEngine;

/// <summary>
/// Holy Card: elige un jugador. La próxima vez que ese jugador fuera a morir este turno, se previene la muerte (queda con 1♥);
/// si es su turno, además se cancela todo lo que no se haya resuelto y el turno termina.
/// </summary>
[CreateAssetMenu(fileName = "HolyCardEffect", menuName = "Four Souls/Effects/Holy Card - Prevent Next Death")]
public class HolyCardEffect : CardEffect
{
    public override bool RequiresTarget => true;
    public override TargetType[] AllowedTargets => new[] { TargetType.Player };

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null || target == null || target.targetPlayer == null) return;
        gameManager.GrantHolyCard(target.targetPlayer);
    }

    public override string GetDescription() => "La próxima vez que el jugador elegido fuera a morir este turno, previene la muerte";
}
