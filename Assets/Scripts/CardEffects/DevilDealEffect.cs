using UnityEngine;

/// <summary>Devil Deal (evento): el jugador activo elige uno: descartar la carta / lootear 2 y recibir 1 de daño / recibir 2 de daño y ganar un objeto de Guppy del mazo de Tesoros.</summary>
[CreateAssetMenu(fileName = "DevilDealEffect", menuName = "Four Souls/Effects/Event - Devil Deal")]
public class DevilDealEffect : CardEffect
{
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.BeginDevilDeal(player, card);
    }

    public override string GetDescription() => "Elige uno: descartar / lootea 2 y recibe 1 de daño / recibe 2 de daño y gana un objeto de Guppy";
}
