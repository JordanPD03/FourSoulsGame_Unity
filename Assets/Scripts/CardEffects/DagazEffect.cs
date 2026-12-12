using UnityEngine;

/// <summary>Dagaz: elige uno - destruir una maldición (todavía no existen: opción en gris) o prevenir el próximo daño a un jugador este turno.</summary>
[CreateAssetMenu(fileName = "DagazEffect", menuName = "Four Souls/Effects/Dagaz")]
public class DagazEffect : CardEffect
{
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.BeginDagaz(player);
    }

    public override string GetDescription() => "Elige uno: destruye una maldición / previene el próximo daño a un jugador";
}
