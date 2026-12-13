using UnityEngine;

/// <summary>
/// Guppy's Head: elige a un jugador; ese jugador elige una carta de Loot de su mano y te la da.
/// </summary>
[CreateAssetMenu(fileName = "GiveChosenLootEffect", menuName = "Four Souls/Effects/Player Gives You Loot")]
public class GiveChosenLootEffect : CardEffect
{
    // El jugador se elige al resolver, directo en los tableros (solo otros jugadores con cartas en la mano)
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.BeginGuppysHead(player);
    }

    /// <summary>Solo se puede usar si otro jugador vivo tiene cartas de Loot en la mano.</summary>
    public override bool CanPlayNow(GameManager gameManager, PlayerData owner)
    {
        if (gameManager == null) return true;
        foreach (var p in gameManager.GetAllPlayers())
            if (p != null && p != owner && p.health > 0 && p.hand != null && p.hand.Count > 0) return true;
        return false;
    }

    public override string GetDescription() => "Un jugador elegido te da una carta de Loot";
}
