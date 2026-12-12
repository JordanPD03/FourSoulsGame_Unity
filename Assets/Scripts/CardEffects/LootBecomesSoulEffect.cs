using UnityEngine;

/// <summary>Marcador (Lost Soul): al entrar en juego esta carta de Loot se convierte en un alma (GameManager.ResolveLootLink); no es un objeto.</summary>
[CreateAssetMenu(fileName = "LootBecomesSoulEffect", menuName = "Four Souls/Effects/Loot - Becomes A Soul")]
public class LootBecomesSoulEffect : CardEffect
{
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target) { }
    public override string GetDescription() => "Al entrar en juego se convierte en un alma";
}
