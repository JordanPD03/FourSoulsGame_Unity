using UnityEngine;

/// <summary>
/// I Can See Forever! (evento): el jugador mira las N cartas de la cima del mazo de Loot, las pone de vuelta en el orden que
/// quiera y luego lootea M. La interacción corre en GameManager (BeginSeeForever); la cadena espera a que termine.
/// </summary>
[CreateAssetMenu(fileName = "RearrangeLootTopThenLootEffect", menuName = "Four Souls/Effects/Rearrange Loot Top Then Loot")]
public class RearrangeLootTopThenLootEffect : CardEffect
{
    public int peekCount = 6;
    public int lootAfter = 1;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.BeginSeeForever(player, card, peekCount, lootAfter);
    }

    public override string GetDescription() => $"Mira las {peekCount} cartas de la cima del mazo de Loot, ponlas de vuelta en cualquier orden y lootea {lootAfter}";
}
