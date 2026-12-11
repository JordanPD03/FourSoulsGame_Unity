using UnityEngine;

/// <summary>Boomerang: elige a otro jugador; el dueño del efecto le roba una carta de Loot al azar.</summary>
[CreateAssetMenu(fileName = "StealRandomLootEffect", menuName = "Four Souls/Effects/Steal Random Loot")]
public class StealRandomLootEffect : CardEffect
{
    public override bool RequiresTarget => true;
    public override TargetType[] AllowedTargets => new[] { TargetType.Player };

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        if (target == null || target.targetPlayer == null) { Debug.LogWarning("[StealRandomLootEffect] Sin objetivo."); return; }
        gameManager.StealRandomLoot(player, target.targetPlayer);
    }

    public override string GetDescription() => "Roba una carta de Loot al azar de otro jugador";
}
