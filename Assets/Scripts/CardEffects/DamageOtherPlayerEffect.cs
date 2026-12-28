using UnityEngine;

/// <summary>Brimstone: causa N de daño a otro jugador (lo elige el dueño si hay varios). Entra en la cadena como un disparador: se puede responder, no cancelar.</summary>
[CreateAssetMenu(fileName = "DamageOtherPlayerEffect", menuName = "Four Souls/Effects/Damage Another Player")]
public class DamageOtherPlayerEffect : CardEffect
{
    public int amount = 1;
    [Tooltip("\"Causa N de daño a un jugador\": también puede elegirse a sí mismo (Pills!)")]
    public bool includeSelf = false;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.DealDamageToOtherPlayerChoice(player, amount, includeSelf);
    }

    /// <summary>Solo se dispara si hay otro jugador vivo que pueda recibir el daño.</summary>
    public override bool CanTrigger(GameManager gameManager, PlayerData owner)
    {
        if (gameManager == null) return true;
        foreach (var p in gameManager.GetAllPlayers()) if (p != null && (includeSelf || p != owner) && p.health > 0) return true;
        return false;
    }

    public override string GetDescription() => includeSelf ? $"Causa {amount} de daño a un jugador" : $"Causa {amount} de daño a otro jugador";
}
