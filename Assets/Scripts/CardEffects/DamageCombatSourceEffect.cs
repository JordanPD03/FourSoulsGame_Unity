using UnityEngine;

/// <summary>Pink Eye: causa N de daño al monstruo o jugador que le acaba de causar daño de combate a su dueño (ctx.attackTarget / ctx.roller).</summary>
[CreateAssetMenu(fileName = "DamageCombatSourceEffect", menuName = "Four Souls/Effects/Trinket - Damage Combat Source")]
public class DamageCombatSourceEffect : CardEffect
{
    public int damage = 1;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null) return;
        var ctx = gameManager.CurrentTrigger;
        if (ctx == null) return;
        gameManager.DamageCombatSource(player, ctx.attackTarget, ctx.roller, damage);
    }

    public override string GetDescription() => $"Causa {damage} de daño a quien te causó daño de combate";
}
