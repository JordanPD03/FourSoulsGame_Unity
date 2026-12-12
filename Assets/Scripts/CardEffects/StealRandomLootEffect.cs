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

    /// <summary>Solo se puede usar si hay otro jugador vivo con cartas de Loot en la mano.</summary>
    public override bool CanPlayNow(GameManager gameManager, PlayerData owner)
    {
        if (gameManager == null) return true;
        foreach (var p in gameManager.GetAllPlayers())
            if (p != null && p != owner && p.health > 0 && p.hand != null && p.hand.Count > 0) return true;
        return false;
    }

    public override string GetDescription() => "Roba una carta de Loot al azar de otro jugador";
}
