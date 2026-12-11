using UnityEngine;

/// <summary>Brimstone: causa N de daño a otro jugador (lo elige el dueño si hay varios). Entra en la cadena como un disparador: se puede responder, no cancelar.</summary>
[CreateAssetMenu(fileName = "DamageOtherPlayerEffect", menuName = "Four Souls/Effects/Damage Another Player")]
public class DamageOtherPlayerEffect : CardEffect
{
    public int amount = 1;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.DealDamageToOtherPlayerChoice(player, amount);
    }

    public override string GetDescription() => $"Causa {amount} de daño a otro jugador";
}
