using UnityEngine;

/// <summary>Mira la mano de un jugador; puedes intercambiar una carta de tu mano con una de la suya</summary>
[CreateAssetMenu(fileName = "IncubusSwapHandEffect", menuName = "Four Souls/Effects/Eternal - Incubus Swap")]
public class IncubusSwapHandEffect : CardEffect
{

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.BeginIncubusSwap(player);
    }

    /// <summary>Solo se puede usar si hay otro jugador vivo con cartas de Loot en la mano.</summary>
    public override bool CanPlayNow(GameManager gameManager, PlayerData owner)
    {
        if (gameManager == null) return true;
        foreach (var p in gameManager.GetAllPlayers())
            if (p != null && p != owner && p.health > 0 && p.hand != null && p.hand.Count > 0) return true;
        return false;
    }

    public override string GetDescription() => "Mira la mano de un jugador; puedes intercambiar una carta de tu mano con una de la suya";
}
