using UnityEngine;

/// <summary>The Devil: destruye un objeto que controles; si lo haces, roba un objeto no eterno de un jugador o de la tienda.</summary>
[CreateAssetMenu(fileName = "DevilTarotEffect", menuName = "Four Souls/Effects/Tarot - The Devil")]
public class DevilTarotEffect : CardEffect
{
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null || player == null) return;
        gameManager.BeginDevilTarot(player);
    }

    /// <summary>Sin un objeto propio que se pueda destruir, la carta no se puede jugar.</summary>
    public override bool CanPlayNow(GameManager gameManager, PlayerData owner) => gameManager != null && gameManager.HasDestroyableItem(owner);

    public override string GetDescription() => "Destruye un objeto tuyo y roba uno no eterno de un jugador o de la tienda";
}
